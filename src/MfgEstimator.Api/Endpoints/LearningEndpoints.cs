using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Learning;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Endpoints;

/// <summary>The feedback loop: record what the job really took, learn from it, and use it on the next estimate.</summary>
public static class LearningEndpoints
{
    public record ToolPassActual(int ToolPassId, decimal? ActualMinutes);
    public record OperationActual(int OperationId, decimal? ActualSetupMinutes, List<ToolPassActual> ToolPasses);
    public record ActualsInput(int? Quantity, string? Note, List<OperationActual> Operations);

    private record Finished(Estimate Estimate, string PartNumber, string Material, string JobName);

    /// <summary>Every estimate that has actuals, with its part. Small enough to load whole for now.</summary>
    private static async Task<List<Finished>> FinishedAsync(AppDbContext db, CancellationToken ct = default)
    {
        var estimates = await db.Estimates.AsNoTracking().Where(e => e.ActualsRecordedAtUtc != null)
            .Include(e => e.Operations).ThenInclude(o => o.ToolPasses).ToListAsync(ct);
        var ids = estimates.Select(e => e.ComponentId).Distinct().ToList();
        var parts = await db.Components.AsNoTracking().Where(c => ids.Contains(c.Id))
            .Join(db.Assemblies, c => c.AssemblyId, a => a.Id, (c, a) => new { c.Id, c.Part.PartNumber, c.Part.Material, a.Name })
            .ToDictionaryAsync(x => x.Id, ct);
        return estimates.Where(e => parts.ContainsKey(e.ComponentId))
            .Select(e => new Finished(e, parts[e.ComponentId].PartNumber, parts[e.ComponentId].Material ?? "", parts[e.ComponentId].Name))
            .ToList();
    }

    private static IEnumerable<Observation> Observations(IEnumerable<Finished> finished) =>
        from f in finished
        from op in f.Estimate.Operations
        from p in op.ToolPasses
        where p.ActualMinutes is > 0
        select new Observation(p.ToolCode, f.Material, p.OperationType, p.FeatureType,
            p.EstimatedCutMinutes + p.EstimatedNonCutMinutes, p.ActualMinutes!.Value);

    public static async Task<CalibrationModel> LoadModelAsync(AppDbContext db, CancellationToken ct = default) =>
        CalibrationModel.Learn(Observations(await FinishedAsync(db, ct)));

    /// <summary>Short notes on finished jobs in the same material, for the plan drafter to learn from.</summary>
    public static async Task<List<string>> SimilarJobNotesAsync(AppDbContext db, string? material, int max = 5, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(material)) return [];
        return (await FinishedAsync(db, ct))
            .Where(f => string.Equals(f.Material, material, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Estimate.ActualsRecordedAtUtc).Take(max)
            .Select(f => $"{f.PartNumber} in {f.Material}, quantity {f.Estimate.ActualQuantity ?? f.Estimate.Quantity}: " +
                string.Join("; ", f.Estimate.Operations.OrderBy(o => o.Sequence).Select(o =>
                    $"op {o.Sequence} on {o.MachineCode} ({o.Description}), setup planned {o.SetupMinutes:0.#} min" +
                    (o.ActualSetupMinutes is { } s ? $" actual {s:0.#} min" : "") + ", tools " +
                    string.Join(", ", o.ToolPasses.OrderBy(p => p.Sequence).Select(p =>
                        $"{p.ToolCode} {p.OperationType} {p.FeatureType} planned {Planned(p):0.##} min" +
                        (p.ActualMinutes is { } a ? $" actual {a:0.##} min" : ""))))) +
                (string.IsNullOrWhiteSpace(f.Estimate.ActualsNote) ? "" : $". Shop note: {f.Estimate.ActualsNote}"))
            .ToList();
    }

    private static decimal Planned(ToolPass p) =>
        (p.EstimatedCutMinutes + p.EstimatedNonCutMinutes) * (p.CalibrationFactor > 0 ? p.CalibrationFactor : 1m);

    public static void MapLearning(this WebApplication app)
    {
        var view = app.MapGroup("/api").RequireAuthorization(Policies.Staff);
        var edit = app.MapGroup("/api").RequireAuthorization(Policies.CanEstimate);

        edit.MapPut("/estimates/{id:int}/actuals", async (int id, ActualsInput input, AppDbContext db, ClaimsPrincipal user) =>
        {
            var estimate = await db.Estimates.Include(e => e.Operations).ThenInclude(o => o.ToolPasses).FirstOrDefaultAsync(e => e.Id == id);
            if (estimate is null) return Results.NotFound();
            if (!estimate.Approved)
                return Results.BadRequest(new { error = "Approve the estimate before recording actuals against it." });
            if (input.Quantity is < 1) return Results.BadRequest(new { error = "Quantity made must be at least 1." });

            var ops = estimate.Operations.ToDictionary(o => o.Id);
            var passes = estimate.Operations.SelectMany(o => o.ToolPasses).ToDictionary(p => p.Id);
            var opInputs = input.Operations ?? [];
            if (opInputs.Any(o => !ops.ContainsKey(o.OperationId)) ||
                opInputs.SelectMany(o => o.ToolPasses ?? []).Any(p => !passes.ContainsKey(p.ToolPassId)))
                return Results.BadRequest(new { error = "The actuals do not match this estimate's routing. Reload the page and try again." });
            if (opInputs.Any(o => o.ActualSetupMinutes is < 0) || opInputs.SelectMany(o => o.ToolPasses ?? []).Any(p => p.ActualMinutes is < 0))
                return Results.BadRequest(new { error = "Actual minutes cannot be negative." });

            foreach (var o in opInputs)
            {
                ops[o.OperationId].ActualSetupMinutes = o.ActualSetupMinutes;
                foreach (var p in o.ToolPasses ?? []) passes[p.ToolPassId].ActualMinutes = p.ActualMinutes is > 0 ? p.ActualMinutes : null;
            }
            bool any = ops.Values.Any(o => o.ActualSetupMinutes != null) || passes.Values.Any(p => p.ActualMinutes != null);
            if (!any) return Results.BadRequest(new { error = "Enter at least one actual time." });

            estimate.ActualQuantity = input.Quantity;
            estimate.ActualsNote = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
            estimate.ActualsRecordedAtUtc = DateTime.UtcNow;
            estimate.ActualsRecordedBy = user.Identity?.Name;
            await db.SaveChangesAsync();
            return Results.Ok(estimate);
        });

        // Sets each tool pass's correction factor from what finished jobs have taught us. Saved routings only.
        edit.MapPost("/estimates/{id:int}/apply-learning", async (int id, AppDbContext db, IToolLibrarySource toolSource) =>
        {
            var estimate = await db.Estimates.Include(e => e.Operations).ThenInclude(o => o.ToolPasses).FirstOrDefaultAsync(e => e.Id == id);
            if (estimate is null) return Results.NotFound();
            if (estimate.ActualsRecordedAtUtc != null)
                return Results.BadRequest(new { error = "This estimate has actuals recorded and is locked. Draft a new version to change it." });
            var component = await db.Components.Include(c => c.Part).FirstAsync(c => c.Id == estimate.ComponentId);
            var model = await LoadModelAsync(db);
            int changed = 0, learned = 0;
            foreach (var p in estimate.Operations.SelectMany(o => o.ToolPasses))
            {
                var f = model.Find(p.ToolCode, component.Part.Material, p.OperationType, p.FeatureType);
                if (f is null) continue;
                learned++;
                if (p.CalibrationFactor != f.Factor) { p.CalibrationFactor = f.Factor; changed++; }
            }
            if (changed > 0) estimate.Approved = false;   // the price moved, so it needs a fresh approval
            await db.SaveChangesAsync();
            var ctx = await PricingContext.LoadAsync(db, toolSource);
            return Results.Ok(new { changed, learned, total = estimate.Operations.Sum(o => o.ToolPasses.Count), price = ctx.Price(estimate, component.Part) });
        });

        view.MapGet("/learning", async (AppDbContext db) =>
        {
            var finished = await FinishedAsync(db);
            var model = CalibrationModel.Learn(Observations(finished));
            var jobs = finished.OrderByDescending(f => f.Estimate.ActualsRecordedAtUtc).Select(f =>
            {
                var measured = f.Estimate.Operations.SelectMany(o => o.ToolPasses).Where(p => p.ActualMinutes is > 0).ToList();
                var setups = f.Estimate.Operations.Where(o => o.ActualSetupMinutes != null).ToList();
                return new
                {
                    estimateId = f.Estimate.Id, f.Estimate.ComponentId, job = f.JobName, f.PartNumber, f.Material,
                    f.Estimate.Version, quantity = f.Estimate.ActualQuantity ?? f.Estimate.Quantity,
                    recordedAtUtc = f.Estimate.ActualsRecordedAtUtc, recordedBy = f.Estimate.ActualsRecordedBy, note = f.Estimate.ActualsNote,
                    toolPassesMeasured = measured.Count,
                    estimatedRunMinutes = Math.Round(measured.Sum(Planned), 2),
                    actualRunMinutes = Math.Round(measured.Sum(p => p.ActualMinutes!.Value), 2),
                    estimatedSetupMinutes = setups.Sum(o => o.SetupMinutes),
                    actualSetupMinutes = setups.Sum(o => o.ActualSetupMinutes!.Value),
                };
            }).ToList();
            return Results.Ok(new
            {
                minSamples = model.MinSamples, minFactor = CalibrationModel.MinFactor, maxFactor = CalibrationModel.MaxFactor,
                run = Accuracy.Summarize(jobs.Select(j => (j.estimatedRunMinutes, j.actualRunMinutes))),
                setup = Accuracy.Summarize(jobs.Select(j => (j.estimatedSetupMinutes, j.actualSetupMinutes))),
                factors = model.Factors.OrderBy(f => Array.IndexOf(Scopes, f.Scope)).ThenBy(f => f.Material).ThenBy(f => f.OperationType).ThenBy(f => f.ToolCode)
                    .Select(f => new { f.Scope, f.ToolCode, f.Material, f.OperationType, f.FeatureType, f.Factor, f.Samples, f.LowestRatio, f.HighestRatio, inUse = f.Samples >= model.MinSamples }),
                jobs,
            });
        });
    }

    private static readonly string[] Scopes =
        [CalibrationModel.ToolMaterialFeature, CalibrationModel.ToolMaterial, CalibrationModel.MaterialOperation, CalibrationModel.OperationOnly];
}
