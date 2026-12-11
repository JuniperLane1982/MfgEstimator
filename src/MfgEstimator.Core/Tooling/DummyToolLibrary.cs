using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Tooling;

/// <summary>
/// Placeholder tool library so the app works before the real one is connected.
/// Values are NOT cutting recommendations. Matches the Tools and Cutting Data sheets
/// of the shop data workbook.
/// </summary>
public static class DummyToolLibrary
{
    public static IReadOnlyList<Tool> Tools { get; } =
    [
        T("T-EM-500-3", "1/2 in 3FL carbide end mill", "End mill", 0.5m, 3, 0m, "Carbide", "ZrN"),
        T("T-EM-375-4", "3/8 in 4FL carbide end mill", "End mill", 0.375m, 4, 0.015m, "Carbide", "AlTiN"),
        T("T-EM-250-3", "1/4 in 3FL carbide end mill", "End mill", 0.25m, 3, 0m, "Carbide", "ZrN"),
        T("T-BM-250-2", "1/4 in 2FL ball mill", "Ball mill", 0.25m, 2, 0.125m, "Carbide", "AlTiN"),
        T("T-FM-200", "2 in face mill, 5 inserts", "Face mill", 2.0m, 5, 0.031m, "Carbide", "TiAlN"),
        T("T-SD-500", "1/2 in 90 deg spot drill", "Spot drill", 0.5m, 2, 0m, "Carbide", "TiAlN"),
        T("T-DR-201", "#7 (0.201 in) carbide drill", "Drill", 0.201m, 2, 0m, "Carbide", "TiAlN"),
        T("T-RM-250", "0.2500 in carbide reamer", "Reamer", 0.25m, 6, 0m, "Carbide", null),
        T("T-TP-25020", "1/4-20 UNC spiral point tap", "Tap", 0.25m, 3, 0m, "Cobalt", "TiN"),
        T("T-CH-500", "1/2 in 90 deg chamfer mill", "Chamfer mill", 0.5m, 4, 0m, "Carbide", "AlTiN"),
    ];

    private const string Al = "Aluminum 6061-T6", Ss = "Stainless 304", St = "Steel 4140", Ti = "Titanium 6Al-4V";

    public static IReadOnlyList<CuttingData> CuttingData { get; } =
    [
        C("T-EM-500-3", Al, "Roughing", "Any", "Adaptive", 900, 0.004m, 1.0m, 0.05m),
        C("T-EM-500-3", Al, "Finishing", "Pocket wall", "Contour", 1000, 0.002m, 1.0m, 0.01m),
        C("T-EM-500-3", Al, "Finishing", "Pocket floor", "Pocket", 1000, 0.003m, 0.01m, 0.3m),
        C("T-EM-500-3", Al, "Finishing", "Outside profile", "Contour", 1000, 0.0025m, 1.0m, 0.015m),
        C("T-EM-500-3", Ss, "Roughing", "Any", "Adaptive", 350, 0.0025m, 0.75m, 0.04m),
        C("T-EM-500-3", Ss, "Finishing", "Any", "Contour", 400, 0.0015m, 0.75m, 0.008m),
        C("T-EM-375-4", St, "Roughing", "Any", "Adaptive", 400, 0.002m, 0.6m, 0.03m),
        C("T-EM-375-4", St, "Finishing", "Pocket wall", "Contour", 450, 0.0012m, 0.6m, 0.006m),
        C("T-EM-375-4", St, "Finishing", "Pocket floor", "Pocket", 450, 0.0015m, 0.008m, 0.2m),
        C("T-EM-375-4", Ti, "Roughing", "Any", "Adaptive", 200, 0.0015m, 0.5m, 0.025m),
        C("T-EM-250-3", Al, "Roughing", "Slot", "Conventional", 800, 0.0015m, 0.125m, 0.25m),
        C("T-EM-250-3", Al, "Finishing", "Any", "Contour", 900, 0.0012m, 0.5m, 0.008m),
        C("T-BM-250-2", Al, "Finishing", "3D surface", "Contour", 800, 0.0015m, 0.01m, 0.01m),
        C("T-FM-200", Al, "Roughing", "Face", "Face", 1500, 0.005m, 0.08m, 1.5m),
        C("T-FM-200", Al, "Finishing", "Face", "Face", 1800, 0.003m, 0.01m, 1.5m),
        C("T-FM-200", St, "Roughing", "Face", "Face", 600, 0.004m, 0.06m, 1.5m),
        C("T-SD-500", Al, "Spot drilling", "Hole", "Peck", 300, 0.003m, 0.1m, null),
        C("T-DR-201", Al, "Drilling", "Hole", "Peck", 350, 0.004m, 0.4m, null),
        C("T-DR-201", Ss, "Drilling", "Hole", "Peck", 150, 0.002m, 0.2m, null),
        C("T-RM-250", Al, "Reaming", "Hole", "Bore", 200, 0.006m, null, null),
        C("T-TP-25020", Al, "Tapping", "Thread", "Rigid tap", 60, 0.05m, null, null),
        C("T-CH-500", Al, "Chamfering", "Chamfer", "Contour", 800, 0.002m, 0.03m, null),
    ];

    private static Tool T(string code, string desc, string type, decimal dia, int flutes, decimal cr, string mat, string? coat) =>
        new() { Code = code, Description = desc, Type = type, DiameterIn = dia, Flutes = flutes, CornerRadiusIn = cr, ToolMaterial = mat, Coating = coat, Vendor = "Dummy" };

    private static CuttingData C(string tool, string mat, string op, string feat, string strat, decimal sfm, decimal chip, decimal? doc, decimal? woc) =>
        new() { ToolCode = tool, Material = mat, Operation = op, FeatureType = feat, Strategy = strat, Sfm = sfm, ChipLoadIn = chip, AxialDocIn = doc, RadialWocIn = woc };
}
