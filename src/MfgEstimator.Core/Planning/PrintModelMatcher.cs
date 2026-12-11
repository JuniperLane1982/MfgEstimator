using System.Globalization;
using System.Text.RegularExpressions;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Planning;

public record ThreadSize(decimal MajorIn, decimal PitchIn)
{
    /// <summary>Approximate tap drill for a 75 percent thread.</summary>
    public decimal TapDrillIn => MajorIn - PitchIn;
}

public record MatchSummary(int Matched, int Conflicts, int PrintOnly, int ModelOnly, int Added);

/// <summary>
/// Merges what the print says into the features found in the solid model. Geometry stays with the model;
/// the print supplies tolerances, GD&amp;T, threads, finishes and counts. Anything that disagrees or cannot be
/// paired is flagged for a person, never silently resolved.
/// </summary>
public static partial class PrintModelMatcher
{
    /// <summary>How far a print diameter may be from a model diameter and still be the same feature.</summary>
    public const decimal DiameterWindowIn = 0.005m;
    private const decimal DiameterConflictIn = 0.0011m;
    private const decimal DepthConflictIn = 0.010m;

    public const string ModelOnlyFlag = "In the model but not called out on the print: confirm";
    public const string PrintOnlyFlag = "On the print but not found in the model: confirm";

    private static readonly string[] RoundTypes = ["Hole", "Bore", "Thread"];

    public static MatchSummary Merge(List<Feature> features, IReadOnlyList<PrintCallout> callouts)
    {
        // A second read replaces what the last read added, unless a person has confirmed it.
        features.RemoveAll(f => f.Source == "Print" && !f.Confirmed);

        var model = features.Where(f => f.Source is "Model" or "Both" && f.DiameterIn is > 0).ToList();
        bool hasModel = model.Count > 0;
        var used = new HashSet<Feature>();
        int matched = 0, conflicts = 0, printOnly = 0, added = 0;

        // Threads first: they are the most specific, so they get first pick of the model holes.
        foreach (var c in callouts.OrderBy(c => string.IsNullOrWhiteSpace(c.ThreadCallout) ? 1 : 0))
        {
            bool round = IsRound(c);
            var target = round && hasModel ? FindModelFeature(c, model, used) : null;
            if (target is null)
            {
                var f = LlmPrintReader.ToFeature(c);
                if (round && hasModel) { f.ReviewFlag = PrintOnlyFlag; printOnly++; }
                features.Add(f);
                added++;
                continue;
            }

            used.Add(target);
            matched++;
            if (Apply(target, c)) conflicts++;
        }

        int modelOnly = 0;
        if (callouts.Any(IsRound))
        {
            foreach (var f in model.Where(f => !used.Contains(f) && !f.Confirmed && f.Source == "Model"))
            {
                f.ReviewFlag = ModelOnlyFlag;
                modelOnly++;
            }
        }
        return new MatchSummary(matched, conflicts, printOnly, modelOnly, added);
    }

    private static bool IsRound(PrintCallout c) =>
        !string.IsNullOrWhiteSpace(c.ThreadCallout) && ParseThread(c.ThreadCallout) is not null
        || c.DiameterIn is > 0 && RoundTypes.Contains(c.Type, StringComparer.OrdinalIgnoreCase);

    private static Feature? FindModelFeature(PrintCallout c, List<Feature> model, HashSet<Feature> used)
    {
        var free = model.Where(f => !used.Contains(f));
        var thread = string.IsNullOrWhiteSpace(c.ThreadCallout) ? null : ParseThread(c.ThreadCallout);
        if (thread is not null)
        {
            // CAD models show a tapped hole at the tap drill, the minor diameter, or the nominal size.
            decimal low = thread.MajorIn - 1.3m * thread.PitchIn - DiameterWindowIn, high = thread.MajorIn + DiameterWindowIn;
            return free.Where(f => f.DiameterIn >= low && f.DiameterIn <= high)
                .OrderBy(f => f.Count == Math.Max(c.Count, 1) ? 0 : 1)
                .ThenBy(f => Math.Abs(f.DiameterIn!.Value - thread.TapDrillIn))
                .FirstOrDefault();
        }
        return free.Where(f => Math.Abs(f.DiameterIn!.Value - c.DiameterIn!.Value) <= DiameterWindowIn)
            .OrderBy(f => Math.Abs(f.DiameterIn!.Value - c.DiameterIn!.Value))
            .ThenBy(f => f.Count == Math.Max(c.Count, 1) ? 0 : 1)
            .FirstOrDefault();
    }

    /// <summary>Copies the print data onto the model feature. Returns true when the two disagree.</summary>
    private static bool Apply(Feature f, PrintCallout c)
    {
        var issues = new List<string>();
        bool threaded = !string.IsNullOrWhiteSpace(c.ThreadCallout);
        int printCount = Math.Max(c.Count, 1);

        if (!threaded && c.DiameterIn is { } d && Math.Abs(d - f.DiameterIn!.Value) > DiameterConflictIn)
            issues.Add($"diameter is {Fmt(d)} on the print and {Fmt(f.DiameterIn.Value)} in the model");
        if (c.DepthIn is { } depth)
        {
            if (f.DepthIn is { } modelDepth && Math.Abs(depth - modelDepth) > DepthConflictIn)
                issues.Add($"depth is {Fmt(depth)} on the print and {Fmt(modelDepth)} in the model");
            else f.DepthIn ??= depth;
        }
        if (printCount != f.Count)
        {
            issues.Add($"the print calls out {printCount} and the model shows {f.Count} cylindrical faces; using the print count");
            f.Count = printCount;
        }

        if (threaded) { f.Type = "Thread"; f.ThreadCallout = c.ThreadCallout; }
        else if (c.Type.Equals("Bore", StringComparison.OrdinalIgnoreCase)) f.Type = "Bore";
        f.Tolerance = c.Tolerance ?? f.Tolerance;
        f.GdtCallout = c.GdtCallout ?? f.GdtCallout;
        f.Finish = c.Finish ?? f.Finish;
        f.Source = "Both";
        f.Confirmed = false;
        f.ReviewFlag = issues.Count > 0
            ? "Print and model disagree: " + string.Join("; ", issues)
            : "Matched from print to model by AI: confirm";
        return issues.Count > 0;
    }

    private static string Fmt(decimal v) => v.ToString("0.0###", CultureInfo.InvariantCulture);

    /// <summary>Reads unified (1/4-20, #10-32, .250-20) and metric (M6x1.0, M6) thread callouts.</summary>
    public static ThreadSize? ParseThread(string callout)
    {
        var m = Metric().Match(callout);
        if (m.Success)
        {
            decimal major = Dec(m.Groups[1].Value);
            decimal pitch = m.Groups[2].Success ? Dec(m.Groups[2].Value) : CoarsePitchMm(major);
            return pitch <= 0 || major <= 0 ? null : new ThreadSize(major / 25.4m, pitch / 25.4m);
        }
        m = Unified().Match(callout);
        if (!m.Success) return null;
        decimal tpi = Dec(m.Groups["tpi"].Value);
        if (tpi <= 0) return null;
        decimal size;
        if (m.Groups["num"].Success && m.Groups["den"].Success)
            size = Dec(m.Groups["whole"].Success ? m.Groups["whole"].Value : "0") + Dec(m.Groups["num"].Value) / Dec(m.Groups["den"].Value);
        else if (m.Groups["dec"].Success) size = Dec(m.Groups["dec"].Value);
        else
        {
            decimal n = Dec(m.Groups["gauge"].Value);
            // A bare "10-32" is a number size; a bare "1-8" is one inch.
            size = m.Groups["hash"].Success || n is >= 2 and <= 12 || n == 0 || (n == 1 && tpi >= 60)
                ? 0.060m + 0.013m * n : n;
        }
        return size is > 0 and < 12 ? new ThreadSize(size, 1 / tpi) : null;
    }

    private static decimal Dec(string s) => decimal.Parse(s, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static decimal CoarsePitchMm(decimal d) => d switch
    {
        <= 1.6m => 0.35m, <= 2m => 0.4m, <= 2.5m => 0.45m, <= 3m => 0.5m, <= 3.5m => 0.6m, <= 4m => 0.7m,
        <= 5m => 0.8m, <= 7m => 1m, <= 9m => 1.25m, <= 11m => 1.5m, <= 12m => 1.75m, <= 16m => 2m,
        <= 22m => 2.5m, <= 27m => 3m, <= 33m => 3.5m, <= 39m => 4m, _ => 0m,
    };

    [GeneratedRegex(@"\bM\s?(\d+(?:\.\d+)?)(?:\s?[xX×]\s?(\d+(?:\.\d+)?))?")]
    private static partial Regex Metric();

    [GeneratedRegex(@"(?:(?:(?<whole>\d+)[\s-])?(?<num>\d+)/(?<den>\d+)|(?<dec>\d*\.\d+)|(?<hash>[#])?(?<gauge>\d+))\s?-\s?(?<tpi>\d+(?:\.\d+)?)")]
    private static partial Regex Unified();
}
