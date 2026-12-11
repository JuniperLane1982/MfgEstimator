using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Tooling;

/// <summary>
/// Where tools and cutting data come from. The built-in source reads the app database
/// (seeded with dummy data). A later implementation connects the shop's real tool library.
/// </summary>
public interface IToolLibrarySource
{
    string Name { get; }
    Task<IReadOnlyList<Tool>> GetToolsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CuttingData>> GetCuttingDataAsync(CancellationToken ct = default);
}

public static class CuttingDataSelector
{
    /// <summary>
    /// Picks the most specific row for tool + material + operation + feature type,
    /// falling back to the "Any" feature row. Returns null when nothing matches.
    /// </summary>
    public static CuttingData? Select(
        IEnumerable<CuttingData> rows, string toolCode, string material, string operation, string featureType)
    {
        var candidates = rows.Where(r =>
            Eq(r.ToolCode, toolCode) && Eq(r.Material, material) && Eq(r.Operation, operation)).ToList();
        return candidates.FirstOrDefault(r => Eq(r.FeatureType, featureType))
               ?? candidates.FirstOrDefault(r => Eq(r.FeatureType, CuttingData.AnyFeature));
    }

    private static bool Eq(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}
