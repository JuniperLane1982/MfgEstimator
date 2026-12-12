using System.Text;
using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Ai;
using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Cad;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Planning;
using MfgEstimator.Core.Pricing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Endpoints;

public static class JobEndpoints
{
    private static readonly string[] ModelExtensions = [".step", ".stp"];
    private static readonly Dictionary<string, string> PrintTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf", [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
    };
    private const long MaxUploadBytes = 100 * 1024 * 1024;

    public record ComponentUpdate(int QuantityPerAssembly, Sourcing Sourcing, bool IncludedInQuote, string? ExclusionReason);
    public record PartUpdate(string PartNumber, string? Revision, string? Description, string? Material, decimal StockCostEach);
    public record ToolPassInput(string ToolCode, string OperationType, string FeatureType, string? Strategy,
        decimal? VolumeIn3, decimal? AreaIn2, decimal? HoleDepthIn, int HoleCount, decimal CalibrationFactor = 1m);
    public record OperationInput(int SetupNumber, string MachineCode, string Description, decimal SetupMinutes, List<ToolPassInput> ToolPasses);
    public record EstimateUpdate(List<OperationInput> Operations, bool Approved);

    public static void MapJobs(this WebApplication app)
    {
        var view = app.MapGroup("/api").RequireAuthorization(Policies.Staff);
        var edit = app.MapGroup("/api").RequireAuthorization(Policies.CanEstimate);

        view.MapGet("/jobs", async (AppDbContext db) => await db.Assemblies.AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => new { a.Id, a.Name, a.Customer, a.Quantity, a.ControlledData, a.CreatedAtUtc, components = a.Components.Count })
            .ToListAsync());

        edit.MapPost("/jobs", CreateJob).DisableAntiforgery();

        view.MapGet("/jobs/{id:int}", async (int id, AppDbContext db, IToolLibrarySource toolSource) =>
        {
            var job = await db.Assemblies.AsNoTracking()
                .Include(a => a.Components).ThenInclude(c => c.Part).ThenInclude(p => p.Features)
                .FirstOrDefaultAsync(a => a.Id == id);
            if (job is null) return Results.NotFound();

            var ctx = await PricingContext.LoadAsync(db, toolSource);
            var componentIds = job.Components.Select(c => c.Id).ToList();
            var estimates = await db.Estimates.AsNoTracking()
                .Where(e => componentIds.Contains(e.ComponentId))
                .Include(e => e.Operations).ThenInclude(o => o.ToolPasses)
                .ToListAsync();

            var components = job.Components.OrderBy(c => c.Id).Select(c =>
            {
                var latest = estimates.Where(e => e.ComponentId == c.Id).OrderByDescending(e => e.Version).FirstOrDefault();
                return new { component = c, estimate = latest, price = latest is null ? null : ctx.Price(latest, c.Part) };
            }).ToList();

            // Quote totals: only components that are made here and still included.
            var quoted = components.Where(c => c.component.IncludedInQuote && c.component.Sourcing == Sourcing.Make).ToList();
            var totals = ctx.Total(quoted.Where(c => c.price is { Complete: true }).Select(c => c.price!));
            return Results.Ok(new
            {
                job = new { job.Id, job.Name, job.Customer, job.Quantity, job.ControlledData, job.CreatedAtUtc },
                components,
                quote = new
                {
                    includedComponents = quoted.Count,
                    excludedComponents = components.Count - quoted.Count,
                    unpriced = quoted.Count(c => c.price is not { Complete: true }),
                    // Totals count only fully priced components; 'unpriced' says how many are missing.
                    subtotal = totals.Subtotal,
                    minimumAdjustment = totals.MinimumAdjustment,
                    totalPrice = totals.Total,
                    totalHours = quoted.Where(c => c.price is { Complete: true }).Sum(c => c.price!.TotalHours),
                },
            });
        });

        // Quote files. The format is "pdf" (customer-facing) or "xlsx" (internal breakdown).
        edit.MapGet("/jobs/{id:int}/quote/{format}", async (int id, string format, Quotes.QuoteBuilder builder, IEnumerable<Quotes.IQuoteExporter> exporters) =>
        {
            var exporter = exporters.FirstOrDefault(e => e.Format.Equals(format, StringComparison.OrdinalIgnoreCase));
            if (exporter is null) return Results.BadRequest(new { error = $"Quote format '{format}' is not supported." });
            var (quote, error, notFound) = await builder.BuildAsync(id);
            if (notFound) return Results.NotFound();
            if (quote is null) return Results.BadRequest(new { error });
            return Results.File(exporter.Export(quote), exporter.ContentType, $"{quote.Number}{exporter.FileExtension}");
        });

        edit.MapPut("/components/{id:int}", async (int id, ComponentUpdate input, AppDbContext db) =>
        {
            var c = await db.Components.FindAsync(id);
            if (c is null) return Results.NotFound();
            if (input.QuantityPerAssembly < 1) return Results.BadRequest(new { error = "Quantity per assembly must be at least 1." });
            if (!input.IncludedInQuote && string.IsNullOrWhiteSpace(input.ExclusionReason))
                return Results.BadRequest(new { error = "Give a reason for excluding this component." });
            c.QuantityPerAssembly = input.QuantityPerAssembly;
            c.Sourcing = input.Sourcing;
            c.IncludedInQuote = input.IncludedInQuote;
            c.ExclusionReason = input.IncludedInQuote ? null : input.ExclusionReason!.Trim();
            await db.SaveChangesAsync();
            return Results.Ok(c);
        });

        edit.MapPut("/parts/{id:int}", async (int id, PartUpdate input, AppDbContext db) =>
        {
            var p = await db.Parts.FindAsync(id);
            if (p is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(input.PartNumber)) return Results.BadRequest(new { error = "Part number is required." });
            if (input.StockCostEach < 0) return Results.BadRequest(new { error = "Stock cost cannot be negative." });
            p.PartNumber = input.PartNumber.Trim(); p.Revision = input.Revision; p.Description = input.Description;
            p.Material = string.IsNullOrWhiteSpace(input.Material) ? null : input.Material.Trim();
            p.StockCostEach = input.StockCostEach;
            await db.SaveChangesAsync();
            return Results.Ok(p);
        });

        edit.MapPut("/parts/{id:int}/features", async (int id, List<Feature> features, AppDbContext db) =>
        {
            var part = await db.Parts.Include(p => p.Features).FirstOrDefaultAsync(p => p.Id == id);
            if (part is null) return Results.NotFound();
            if (features.Any(f => string.IsNullOrWhiteSpace(f.Type))) return Results.BadRequest(new { error = "Every feature needs a type." });
            if (features.Any(f => f.Count < 1)) return Results.BadRequest(new { error = "Feature count must be at least 1." });
            db.Features.RemoveRange(part.Features);
            foreach (var f in features) { f.Id = 0; f.PartId = id; }
            part.Features = features;
            await db.SaveChangesAsync();
            return Results.Ok(part.Features);
        });

        edit.MapPost("/parts/{id:int}/read-print", async (int id, AppDbContext db, IFileStore files, IChatClientFactory clients) =>
        {
            var part = await db.Parts.Include(p => p.Features).FirstOrDefaultAsync(p => p.Id == id);
            if (part is null) return Results.NotFound();
            if (part.PrintFile is null) return Results.BadRequest(new { error = "This part has no print uploaded." });
            var (client, error) = await ResolveClient(db, clients, PipelineStep.PrintReader, await IsControlled(db, id));
            if (client is null) return Results.BadRequest(new { error });
            try
            {
                var bytes = await files.ReadAsync(part.PrintFile);
                var result = await new LlmPrintReader(client).ReadAsync(bytes, PrintTypes[Path.GetExtension(part.PrintFile)]);
                part.Material ??= result.Material;
                part.Revision ??= result.Revision;
                var before = part.Features.ToList();
                var match = PrintModelMatcher.Merge(part.Features, result.Callouts);
                db.RemoveRange(before.Except(part.Features));
                await db.SaveChangesAsync();
                return Results.Ok(new { match.Added, match.Matched, match.Conflicts, match.PrintOnly, match.ModelOnly, result.Notes });
            }
            catch (Exception ex) when (ex is not DbUpdateException)
            {
                return Results.Json(new { error = $"The print reader failed: {ex.Message}" }, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        edit.MapPost("/components/{id:int}/estimates/draft", async (int id, AppDbContext db, PlanDrafterFactory drafters, IToolLibrarySource toolSource,
            MfgEstimator.Api.Similarity.SimilarJobSearch similar) =>
        {
            var c = await db.Components.Include(x => x.Part).ThenInclude(p => p.Features).FirstOrDefaultAsync(x => x.Id == id);
            if (c is null) return Results.NotFound();
            var job = await db.Assemblies.AsNoTracking().FirstAsync(a => a.Id == c.AssemblyId);
            var ctx = await PricingContext.LoadAsync(db, toolSource);

            PlanDraft draft;
            try
            {
                var drafter = await drafters.CreateAsync(job.ControlledData);
                draft = await drafter.DraftAsync(new PlanRequest(c.Part, job.Quantity * c.QuantityPerAssembly, ctx.Machines, ctx.Tools,
                    await similar.NotesAsync(id, PipelineStep.PlanDrafter, finishedOnly: true)));
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = $"The plan drafter failed: {ex.Message}" }, statusCode: StatusCodes.Status502BadGateway);
            }

            int version = (await db.Estimates.Where(e => e.ComponentId == id).MaxAsync(e => (int?)e.Version) ?? 0) + 1;
            var estimate = new Estimate
            {
                ComponentId = id, Quantity = job.Quantity * c.QuantityPerAssembly, Version = version,
                DraftedBy = draft.DraftedBy, Model = draft.Model, DraftNotes = draft.Notes,
                Operations = ToOperations(draft.Operations.Select(o => new OperationInput(o.SetupNumber, o.MachineCode, o.Description, o.SetupMinutes,
                    o.ToolPasses.Select(p => new ToolPassInput(p.ToolCode, p.OperationType, p.FeatureType, p.Strategy, p.VolumeIn3, p.AreaIn2, p.HoleDepthIn, p.HoleCount)).ToList())).ToList()),
            };
            // Start from what finished jobs taught us about each tool, material and operation.
            var learned = await LearningEndpoints.LoadModelAsync(db);
            foreach (var p in estimate.Operations.SelectMany(o => o.ToolPasses))
                p.CalibrationFactor = learned.FactorFor(p.ToolCode, c.Part.Material, p.OperationType, p.FeatureType);
            db.Estimates.Add(estimate);
            await db.SaveChangesAsync();
            return Results.Ok(new { estimate, price = ctx.Price(estimate, c.Part) });
        });

        // The routing editor saves the whole routing at once.
        edit.MapPut("/estimates/{id:int}", async (int id, EstimateUpdate input, AppDbContext db, IToolLibrarySource toolSource) =>
        {
            var estimate = await db.Estimates.Include(e => e.Operations).ThenInclude(o => o.ToolPasses).FirstOrDefaultAsync(e => e.Id == id);
            if (estimate is null) return Results.NotFound();
            if (estimate.ActualsRecordedAtUtc != null)
                return Results.BadRequest(new { error = "This estimate has actuals recorded and is locked. Draft a new version to change it." });
            if (input.Operations.Any(o => string.IsNullOrWhiteSpace(o.MachineCode))) return Results.BadRequest(new { error = "Every operation needs a machine." });
            if (input.Operations.Any(o => o.SetupMinutes < 0)) return Results.BadRequest(new { error = "Setup minutes cannot be negative." });
            if (input.Operations.SelectMany(o => o.ToolPasses).Any(p => string.IsNullOrWhiteSpace(p.ToolCode)))
                return Results.BadRequest(new { error = "Every tool pass needs a tool." });

            var component = await db.Components.Include(c => c.Part).FirstAsync(c => c.Id == estimate.ComponentId);
            db.Operations.RemoveRange(estimate.Operations);
            estimate.Operations = ToOperations(input.Operations);
            var ctx = await PricingContext.LoadAsync(db, toolSource);
            var price = ctx.Price(estimate, component.Part);
            if (input.Approved && !price.Complete)
                return Results.BadRequest(new { error = "The estimate cannot be approved while it has warnings: " + string.Join(" ", price.Warnings) });
            estimate.Approved = input.Approved;

            // Store the computed minutes so reports and the feedback loop can compare them with actuals.
            foreach (var (op, priced) in estimate.Operations.Zip(price.Operations))
                foreach (var (pass, pp) in op.ToolPasses.Zip(priced.ToolPasses))
                {
                    pass.EstimatedCutMinutes = pp.CutMinutes;
                    pass.EstimatedNonCutMinutes = pp.NonCutMinutes;
                }
            await db.SaveChangesAsync();
            return Results.Ok(new { estimate, price });
        });
    }

    private static List<Operation> ToOperations(List<OperationInput> input) =>
        input.Select((o, i) => new Operation
        {
            Sequence = (i + 1) * 10, SetupNumber = Math.Max(o.SetupNumber, 1), MachineCode = o.MachineCode.Trim(),
            Description = o.Description ?? "", SetupMinutes = o.SetupMinutes,
            ToolPasses = o.ToolPasses.Select((p, j) => new ToolPass
            {
                Sequence = j + 1, ToolCode = p.ToolCode.Trim(), OperationType = p.OperationType, FeatureType = p.FeatureType,
                Strategy = p.Strategy, VolumeIn3 = p.VolumeIn3, AreaIn2 = p.AreaIn2, HoleDepthIn = p.HoleDepthIn,
                HoleCount = p.HoleCount, CalibrationFactor = p.CalibrationFactor > 0 ? p.CalibrationFactor : 1m,
            }).ToList(),
        }).ToList();

    private static async Task<bool> IsControlled(AppDbContext db, int partId) =>
        await db.Components.Where(c => c.PartId == partId)
            .Join(db.Assemblies, c => c.AssemblyId, a => a.Id, (c, a) => a.ControlledData).AnyAsync(x => x);

    private static async Task<(Microsoft.Extensions.AI.IChatClient? client, string? error)> ResolveClient(
        AppDbContext db, IChatClientFactory clients, string step, bool controlled)
    {
        var s = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Step == step);
        if (s is null || !s.Enabled || s.Provider == AiSetting.HumanOnly || string.IsNullOrWhiteSpace(s.Model))
            return (null, "No model is set for this step. Choose one under AI settings.");
        var provider = clients.Providers.FirstOrDefault(p => p.Key == s.Provider);
        if (provider is null) return (null, $"AI provider '{s.Provider}' is not configured.");
        if (controlled && !provider.ApprovedForControlledData)
            return (null, $"Provider '{provider.Key}' is not approved for controlled (ITAR/CUI) data.");
        return (clients.Create(provider.Key, s.Model), null);
    }

    private static async Task<IResult> CreateJob(HttpRequest request, AppDbContext db, IFileStore files, MfgEstimator.Api.Cad.StepGeometryService geometry)
    {
        if (!request.HasFormContentType) return Results.BadRequest(new { error = "Send the job as a form with files." });
        var form = await request.ReadFormAsync();
        string name = form["name"].ToString().Trim();
        if (name.Length == 0) return Results.BadRequest(new { error = "Job name is required." });
        if (!int.TryParse(form["quantity"], out int quantity) || quantity < 1)
            return Results.BadRequest(new { error = "Quantity must be a whole number of at least 1." });
        var model = form.Files["model"];
        var print = form.Files["print"];
        if (model is null && print is null) return Results.BadRequest(new { error = "Upload a solid model, a print, or both." });
        if (model is not null && !ModelExtensions.Contains(Path.GetExtension(model.FileName), StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest(new { error = "The solid model must be a .step or .stp file." });
        if (print is not null && !PrintTypes.ContainsKey(Path.GetExtension(print.FileName)))
            return Results.BadRequest(new { error = "The print must be a PDF, PNG or JPG." });
        if ((model?.Length ?? 0) > MaxUploadBytes || (print?.Length ?? 0) > MaxUploadBytes)
            return Results.BadRequest(new { error = "Files must be 100 MB or smaller." });

        StepGeometry? step = null;
        if (model is not null)
        {
            // The geometry engine needs a file on disk. The copy is removed as soon as it has been measured.
            string temp = Path.Combine(Path.GetTempPath(), $"mfgest-{Guid.NewGuid():N}.step");
            try
            {
                await using (var target = File.Create(temp))
                await using (var source = model.OpenReadStream())
                    await source.CopyToAsync(target);
                step = await geometry.AnalyzeAsync(temp);
            }
            catch (FormatException ex) { return Results.BadRequest(new { error = $"Could not read the solid model: {ex.Message}" }); }
            finally { File.Delete(temp); }
        }

        string folder = $"jobs/{DateTime.UtcNow:yyyyMMdd}";
        string? modelPath = null, printPath = null;
        if (model is not null) { await using var s = model.OpenReadStream(); modelPath = await files.SaveAsync(folder, model.FileName, s); }
        if (print is not null) { await using var s = print.OpenReadStream(); printPath = await files.SaveAsync(folder, print.FileName, s); }

        var job = new Assembly
        {
            Name = name, Customer = NullIfEmpty(form["customer"]), Quantity = quantity,
            ControlledData = string.Equals(form["controlledData"], "true", StringComparison.OrdinalIgnoreCase),
        };
        string? material = NullIfEmpty(form["material"]);
        var found = step?.Parts ?? [new PartGeometry(name, 1)];
        foreach (var g in found)
        {
            var part = new Part
            {
                PartNumber = string.IsNullOrWhiteSpace(g.Name) ? name : g.Name,
                Material = material, ModelFile = modelPath, PrintFile = printPath,
            };
            if (step is not null)
            {
                GeometryFeatures.ApplyTo(part, g, step.Engine);
                part.Features = GeometryFeatures.ToFeatures(g);
            }
            job.Components.Add(new Component { Part = part, QuantityPerAssembly = Math.Max(g.Instances, 1) });
        }
        db.Assemblies.Add(job);
        await db.SaveChangesAsync();
        return Results.Created($"/api/jobs/{job.Id}", new { job.Id, components = job.Components.Count, engine = step?.Engine, warnings = step?.Warnings ?? [] });
    }

    private static string? NullIfEmpty(Microsoft.Extensions.Primitives.StringValues v) =>
        string.IsNullOrWhiteSpace(v) ? null : v.ToString().Trim();
}

/// <summary>Shop data needed to price an estimate, loaded once per request.</summary>
public class PricingContext(ShopRates shop, List<Machine> machines, IReadOnlyList<Tool> tools, IReadOnlyList<CuttingData> cuttingData)
{
    public List<Machine> Machines => machines;
    public IReadOnlyList<Tool> Tools => tools;
    public ShopRates Shop => shop;
    public IReadOnlyList<CuttingData> CuttingData => cuttingData;
    public QuoteTotal Total(IEnumerable<EstimatePrice> prices) => QuoteTotals.Total(prices, shop);
    public EstimatePrice Price(Estimate e, Part p) => EstimatePricer.Price(e, p, shop, machines, tools, cuttingData);

    public static async Task<PricingContext> LoadAsync(AppDbContext db, IToolLibrarySource toolSource) => new(
        await db.ShopRates.AsNoTracking().FirstAsync(),
        await db.Machines.AsNoTracking().ToListAsync(),
        await toolSource.GetToolsAsync(),
        await toolSource.GetCuttingDataAsync());
}
