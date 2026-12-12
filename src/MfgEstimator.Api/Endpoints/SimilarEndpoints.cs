using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Api.Similarity;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Endpoints;

/// <summary>Earlier parts that resemble a component, for the estimator to compare against.</summary>
public static class SimilarEndpoints
{
    public static void MapSimilar(this WebApplication app)
    {
        var view = app.MapGroup("/api").RequireAuthorization(Policies.Staff);

        view.MapGet("/components/{id:int}/similar", async (int id, int? max, SimilarJobSearch search, AppDbContext db,
            IToolLibrarySource toolSource, CancellationToken ct) =>
        {
            var result = await search.FindAsync(id, Math.Clamp(max ?? 5, 1, 25), ct: ct);
            if (result is null) return Results.NotFound();
            var ctx = await PricingContext.LoadAsync(db, toolSource);
            return Results.Ok(new
            {
                result.Method, result.Warning, result.Compared,
                jobs = result.Jobs.Select(s =>
                {
                    var part = s.Component.Part;
                    var price = ctx.Price(s.Estimate, part);
                    var measured = s.Estimate.Operations.SelectMany(o => o.ToolPasses).Where(p => p.ActualMinutes is > 0).ToList();
                    decimal planned = measured.Sum(SimilarJobSearch.Planned);
                    return new
                    {
                        componentId = s.Component.Id, jobId = s.Job.Id, job = s.Job.Name, part.PartNumber, part.Material,
                        shape = part.ShapeClass,
                        sizeIn = part.BoundingXIn is null ? null : new[] { part.BoundingXIn, part.BoundingYIn, part.BoundingZIn },
                        s.Score, s.MeasuredScore, s.TextScore, s.Reasons, s.HasActuals,
                        estimateId = s.Estimate.Id, version = s.Estimate.Version,
                        quantity = s.Estimate.ActualQuantity ?? s.Estimate.Quantity,
                        price.RunMinutesPerPart, price.SetupMinutes, price.UnitPrice, fullyPriced = price.Complete,
                        // Actual time over planned time, on the tools that were timed. Above 1 means it ran long.
                        actualOverPlanned = planned > 0 ? Math.Round(measured.Sum(p => p.ActualMinutes!.Value) / planned, 2) : (decimal?)null,
                        note = s.Estimate.ActualsNote,
                    };
                }),
            });
        });
    }
}
