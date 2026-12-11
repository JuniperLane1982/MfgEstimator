using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Ai;
using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Api.Import;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Rates;
using MfgEstimator.Core.Timing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Endpoints;

public static class ApiEndpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/me", (ClaimsPrincipal user) => new
        {
            name = user.Identity?.Name,
            roles = Roles.All.Where(user.IsInRole),
        });

        MapShopData(api);
        MapToolLibrary(api);
        MapAdmin(api);
    }

    private static void MapShopData(RouteGroupBuilder api)
    {
        var staff = api.MapGroup("").RequireAuthorization(Policies.Staff);
        var admin = api.MapGroup("").RequireAuthorization(Policies.Admin);

        staff.MapGet("/shop-rates", async (AppDbContext db) => await db.ShopRates.AsNoTracking().FirstAsync());
        admin.MapPut("/shop-rates", async (ShopRates input, AppDbContext db) =>
        {
            if (input.ShiftHoursPerYear <= 0) return Results.BadRequest(new { error = "Shift hours per year must be above zero." });
            if (input.OverheadFraction < 0 || input.DefaultMarkupFraction < 0)
                return Results.BadRequest(new { error = "Overhead and markup cannot be negative." });
            input.Id = 1;
            db.ShopRates.Update(input);
            await db.SaveChangesAsync();
            return Results.Ok(input);
        });

        staff.MapGet("/machines", async (AppDbContext db) =>
        {
            var rates = await db.ShopRates.AsNoTracking().FirstAsync();
            var machines = await db.Machines.AsNoTracking().OrderBy(m => m.Code).ToListAsync();
            return machines.Select(m => new { machine = m, rate = MachineRateCalculator.Calculate(m, rates) });
        });
        admin.MapPost("/machines", async (Machine input, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(input.Code)) return Results.BadRequest(new { error = "Machine ID is required." });
            input.Id = 0;
            input.Code = input.Code.Trim();
            if (await db.Machines.AnyAsync(m => m.Code == input.Code))
                return Results.Conflict(new { error = $"Machine '{input.Code}' already exists." });
            db.Machines.Add(input);
            await db.SaveChangesAsync();
            return Results.Created($"/api/machines/{input.Id}", input);
        });
        admin.MapPut("/machines/{id:int}", async (int id, Machine input, AppDbContext db) =>
        {
            if (!await db.Machines.AnyAsync(m => m.Id == id)) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(input.Code)) return Results.BadRequest(new { error = "Machine ID is required." });
            input.Id = id;
            input.Code = input.Code.Trim();
            if (await db.Machines.AnyAsync(m => m.Code == input.Code && m.Id != id))
                return Results.Conflict(new { error = $"Machine '{input.Code}' already exists." });
            db.Machines.Update(input);
            await db.SaveChangesAsync();
            return Results.Ok(input);
        });
        admin.MapDelete("/machines/{id:int}", async (int id, AppDbContext db) =>
        {
            var m = await db.Machines.FindAsync(id);
            if (m is null) return Results.NotFound();
            db.Machines.Remove(m);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        admin.MapPost("/shop-data/import", async (HttpRequest request, AppDbContext db, ShopDataImporter importer) =>
        {
            if (!request.HasFormContentType) return Results.BadRequest(new { error = "Send the workbook as form field 'file'." });
            var form = await request.ReadFormAsync();
            var file = form.Files["file"];
            if (file is null || file.Length == 0) return Results.BadRequest(new { error = "No file uploaded." });
            if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { error = "Upload the .xlsx shop data workbook." });
            bool includeTools = string.Equals(form["includeToolLibrary"], "true", StringComparison.OrdinalIgnoreCase);
            try
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await importer.ImportAsync(stream, includeTools));
            }
            catch (Exception ex) when (ex is not DbUpdateException)
            {
                return Results.BadRequest(new { error = $"Could not read the workbook: {ex.Message}" });
            }
        }).DisableAntiforgery();
    }

    private static void MapToolLibrary(RouteGroupBuilder api)
    {
        var staff = api.MapGroup("").RequireAuthorization(Policies.Staff);

        staff.MapGet("/tools", async (IToolLibrarySource source) => new
        {
            source = source.Name,
            tools = await source.GetToolsAsync(),
        });

        // Cutting data with the calculated RPM, feed and MRR, optionally capped for one machine.
        staff.MapGet("/cutting-data", async (string? machineCode, IToolLibrarySource source, AppDbContext db) =>
        {
            var tools = (await source.GetToolsAsync()).ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);
            var machine = machineCode is null ? null
                : await db.Machines.AsNoTracking().FirstOrDefaultAsync(m => m.Code == machineCode);
            if (machineCode is not null && machine is null) return Results.NotFound(new { error = $"Machine '{machineCode}' not found." });
            var rows = (await source.GetCuttingDataAsync()).Select(c =>
            {
                CutParameters? p = tools.TryGetValue(c.ToolCode, out var t) && t.DiameterIn > 0
                    ? ToolPassTimeCalculator.Parameters(t, c, machine) : null;
                return new { data = c, toolDescription = t?.Description, calculated = p };
            });
            return Results.Ok(rows);
        });
    }

    private static void MapAdmin(RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization(Policies.Admin);

        admin.MapGet("/ai-settings", async (AppDbContext db, IChatClientFactory clients) => new
        {
            settings = await db.AiSettings.AsNoTracking().OrderBy(s => s.Id).ToListAsync(),
            providers = clients.Providers.Select(p => new { p.Key, p.Type, p.ApprovedForControlledData, p.Models }),
            humanOnly = AiSetting.HumanOnly,
        });

        admin.MapPut("/ai-settings/{step}", async (string step, AiSetting input, AppDbContext db,
            IChatClientFactory clients, ClaimsPrincipal user) =>
        {
            var setting = await db.AiSettings.FirstOrDefaultAsync(s => s.Step == step);
            if (setting is null) return Results.NotFound(new { error = $"Unknown pipeline step '{step}'." });

            bool human = input.Provider == AiSetting.HumanOnly;
            if (!human)
            {
                if (clients.Providers.All(p => p.Key != input.Provider))
                    return Results.BadRequest(new { error = $"Provider '{input.Provider}' is not configured." });
                if (string.IsNullOrWhiteSpace(input.Model))
                    return Results.BadRequest(new { error = "Choose a model for this provider." });
            }
            if (input.Temperature is < 0 or > 2) return Results.BadRequest(new { error = "Temperature must be between 0 and 2." });

            setting.Provider = input.Provider;
            setting.Model = human ? null : input.Model!.Trim();
            setting.PromptVersion = input.PromptVersion;
            setting.Temperature = input.Temperature;
            setting.Enabled = input.Enabled;
            setting.ChangedBy = user.Identity?.Name;
            setting.ChangedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(setting);
        });

        admin.MapGet("/app-settings", async (AppDbContext db) =>
            await db.AppSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value));

        admin.MapPut("/app-settings/{key}", async (string key, SettingValue body, AppDbContext db) =>
        {
            var setting = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == key);
            if (setting is null) return Results.NotFound(new { error = $"Unknown setting '{key}'." });
            if (key is AppSetting.CustomerAccessEnabled or AppSetting.CompareMode && body.Value is not ("true" or "false"))
                return Results.BadRequest(new { error = "Value must be true or false." });
            if (key == AppSetting.ToolLibrarySource && body.Value != "BuiltIn")
                return Results.BadRequest(new { error = "Only the built-in tool library is available. The external library connection is not set up yet." });
            setting.Value = body.Value;
            await db.SaveChangesAsync();
            return Results.Ok(setting);
        });
    }

    public record SettingValue(string Value);
}
