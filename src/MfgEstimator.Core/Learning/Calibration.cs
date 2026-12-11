namespace MfgEstimator.Core.Learning;

/// <summary>One finished tool pass: what the software computed before any correction, and what the shop measured.</summary>
public record Observation(string ToolCode, string Material, string OperationType, string FeatureType,
    decimal EstimatedMinutes, decimal ActualMinutes);

/// <summary>A learned correction. Null fields mean "any".</summary>
public record LearnedFactor(string Scope, string? ToolCode, string? Material, string OperationType, string? FeatureType,
    decimal Factor, int Samples, decimal LowestRatio, decimal HighestRatio);

/// <summary>
/// Learns how far computed times are from measured times and turns that into correction factors.
/// A factor is the median of actual / estimated for a group of similar tool passes, so one bad run
/// does not swing it. The most specific group with enough samples wins.
/// </summary>
public class CalibrationModel
{
    public const int DefaultMinSamples = 3;
    /// <summary>A factor outside this range points to a data problem, not a correction, so it is capped.</summary>
    public const decimal MinFactor = 0.5m, MaxFactor = 3m;

    public const string ToolMaterialFeature = "Tool, material, operation and feature type";
    public const string ToolMaterial = "Tool, material and operation";
    public const string MaterialOperation = "Material and operation";
    public const string OperationOnly = "Operation";

    private readonly Dictionary<string, LearnedFactor> _byKey = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<LearnedFactor> Factors { get; }
    public int MinSamples { get; }

    private CalibrationModel(List<LearnedFactor> factors, int minSamples)
    {
        Factors = factors; MinSamples = minSamples;
        foreach (var f in factors) _byKey[Key(f.Scope, f.ToolCode, f.Material, f.OperationType, f.FeatureType)] = f;
    }

    public static CalibrationModel Learn(IEnumerable<Observation> observations, int minSamples = DefaultMinSamples)
    {
        var valid = observations.Where(o => o.EstimatedMinutes > 0 && o.ActualMinutes > 0).ToList();
        var factors = new List<LearnedFactor>();
        void Level(string scope, Func<Observation, (string? Tool, string? Material, string Op, string? Feature)> by)
        {
            foreach (var g in valid.GroupBy(o => { var k = by(o); return Key(scope, k.Tool, k.Material, k.Op, k.Feature); }, StringComparer.OrdinalIgnoreCase))
            {
                var ratios = g.Select(o => o.ActualMinutes / o.EstimatedMinutes).OrderBy(r => r).ToList();
                var k = by(g.First());
                decimal factor = Math.Clamp(Median(ratios), MinFactor, MaxFactor);
                factors.Add(new LearnedFactor(scope, k.Tool, k.Material, k.Op, k.Feature,
                    Math.Round(factor, 3), ratios.Count, Math.Round(ratios[0], 3), Math.Round(ratios[^1], 3)));
            }
        }
        Level(ToolMaterialFeature, o => (o.ToolCode, o.Material, o.OperationType, o.FeatureType));
        Level(ToolMaterial, o => (o.ToolCode, o.Material, o.OperationType, null));
        Level(MaterialOperation, o => (null, o.Material, o.OperationType, null));
        Level(OperationOnly, o => (null, null, o.OperationType, null));
        return new CalibrationModel(factors, Math.Max(minSamples, 1));
    }

    /// <summary>The learned factor to use for a tool pass, or null when there is not enough history yet.</summary>
    public LearnedFactor? Find(string toolCode, string? material, string operationType, string featureType)
    {
        material ??= "";
        foreach (var key in new[]
        {
            Key(ToolMaterialFeature, toolCode, material, operationType, featureType),
            Key(ToolMaterial, toolCode, material, operationType, null),
            Key(MaterialOperation, null, material, operationType, null),
            Key(OperationOnly, null, null, operationType, null),
        })
            if (_byKey.TryGetValue(key, out var f) && f.Samples >= MinSamples) return f;
        return null;
    }

    public decimal FactorFor(string toolCode, string? material, string operationType, string featureType) =>
        Find(toolCode, material, operationType, featureType)?.Factor ?? 1m;

    private static string Key(string scope, string? tool, string? material, string op, string? feature) =>
        $"{scope}|{tool}|{material}|{op}|{feature}";

    private static decimal Median(List<decimal> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2m;
}

public record AccuracySummary(int Estimates, decimal EstimatedMinutes, decimal ActualMinutes,
    decimal? MeanAbsoluteErrorPercent, decimal? BiasPercent);

public static class Accuracy
{
    /// <summary>Each pair is one finished estimate: quoted run minutes per part, and measured.</summary>
    public static AccuracySummary Summarize(IEnumerable<(decimal Estimated, decimal Actual)> runs)
    {
        var list = runs.Where(r => r.Estimated > 0 && r.Actual > 0).ToList();
        if (list.Count == 0) return new AccuracySummary(0, 0, 0, null, null);
        decimal est = list.Sum(r => r.Estimated), act = list.Sum(r => r.Actual);
        decimal mape = list.Average(r => Math.Abs(r.Actual - r.Estimated) / r.Actual) * 100m;
        return new AccuracySummary(list.Count, Math.Round(est, 2), Math.Round(act, 2),
            Math.Round(mape, 1), Math.Round((est - act) / act * 100m, 1));
    }
}
