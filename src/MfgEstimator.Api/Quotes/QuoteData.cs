using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Data;
using MfgEstimator.Api.Endpoints;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Pricing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Quotes;

public record QuoteLine(Component Component, Estimate? Estimate, EstimatePrice? Price)
{
    public bool Quoted => Component.IncludedInQuote && Component.Sourcing == Sourcing.Make;
    public string NotQuotedReason => !Component.IncludedInQuote
        ? Component.ExclusionReason ?? "Excluded"
        : Component.Sourcing == Sourcing.Buy ? "Purchased item" : "Customer supplied";
}

public record Quote(
    string Number, Assembly Job, DateTime IssuedUtc, int ValidDays, string? CompanyName, string? Terms,
    List<QuoteLine> Lines, QuoteTotal Totals, decimal TotalHours, bool AllApproved)
{
    public IEnumerable<QuoteLine> QuotedLines => Lines.Where(l => l.Quoted);
    public IEnumerable<QuoteLine> NotQuotedLines => Lines.Where(l => !l.Quoted);
}

/// <summary>Turns a quote into a file. PDF and Excel now; a SyteLine push is another implementation.</summary>
public interface IQuoteExporter
{
    string Format { get; }
    string ContentType { get; }
    string FileExtension { get; }
    byte[] Export(Quote quote);
}

public class QuoteBuilder(AppDbContext db, IToolLibrarySource toolSource, IConfiguration config)
{
    /// <summary>Returns the quote, or an error when a quoted component is not fully priced.</summary>
    public async Task<(Quote? quote, string? error, bool notFound)> BuildAsync(int jobId, CancellationToken ct = default)
    {
        var job = await db.Assemblies.AsNoTracking()
            .Include(a => a.Components).ThenInclude(c => c.Part)
            .FirstOrDefaultAsync(a => a.Id == jobId, ct);
        if (job is null) return (null, null, true);

        var ctx = await PricingContext.LoadAsync(db, toolSource);
        var ids = job.Components.Select(c => c.Id).ToList();
        var estimates = await db.Estimates.AsNoTracking().Where(e => ids.Contains(e.ComponentId))
            .Include(e => e.Operations).ThenInclude(o => o.ToolPasses).ToListAsync(ct);

        var lines = job.Components.OrderBy(c => c.Id).Select(c =>
        {
            var latest = estimates.Where(e => e.ComponentId == c.Id).OrderByDescending(e => e.Version).FirstOrDefault();
            return new QuoteLine(c, latest, latest is null ? null : ctx.Price(latest, c.Part));
        }).ToList();

        var quoted = lines.Where(l => l.Quoted).ToList();
        if (quoted.Count == 0) return (null, "No components are included in the quote.", false);
        var unpriced = quoted.Where(l => l.Price is not { Complete: true }).Select(l => l.Component.Part.PartNumber).ToList();
        if (unpriced.Count > 0)
            return (null, $"These components are not fully priced yet: {string.Join(", ", unpriced)}. Finish their routing or exclude them.", false);

        int validDays = config.GetValue<int?>("Quote:ValidDays") ?? 30;
        return (new Quote(
            $"Q-{job.Id:D5}", job, DateTime.UtcNow, validDays,
            NullIfEmpty(config["Quote:CompanyName"]), NullIfEmpty(config["Quote:Terms"]),
            lines, ctx.Total(quoted.Select(l => l.Price!)), quoted.Sum(l => l.Price!.TotalHours),
            quoted.All(l => l.Estimate!.Approved)), null, false);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
