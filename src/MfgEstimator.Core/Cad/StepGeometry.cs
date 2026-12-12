using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Cad;

/// <summary>A group of identical holes. Direction is the side of the part the tool comes in from.</summary>
public record HoleGeometry(decimal DiameterIn, decimal? DepthIn, bool? Through, int Count, decimal[]? Direction);

/// <summary>A flat face a cutter reaches from above, with the part rising beside it: a pocket floor or a step.</summary>
public record FloorGeometry(decimal DepthIn, decimal AreaIn2, int Count, decimal[]? Direction);

public record PartGeometry(
    string Name, int Instances,
    decimal[]? BoundingBoxIn = null, decimal? VolumeIn3 = null, decimal? StockVolumeIn3 = null,
    decimal? RemovedVolumeIn3 = null, decimal? SurfaceAreaIn2 = null, decimal? MinInternalRadiusIn = null,
    List<HoleGeometry>? Holes = null, List<FloorGeometry>? Floors = null, List<decimal[]>? AccessDirections = null);

public record StepGeometry(string Engine, List<PartGeometry> Parts, List<string> Warnings);

/// <summary>
/// Whatever reads a solid model and measures it. Open CASCADE today; a commercial kernel such as
/// CAD Exchanger can replace it by implementing this interface, with no change to the rest of the app.
/// </summary>
public interface IStepGeometryEngine
{
    string Name { get; }
    Task<StepGeometry> AnalyzeAsync(string filePath, CancellationToken ct = default);
}

/// <summary>
/// The fallback with no CAD kernel: reads the STEP text for the assembly tree and cylinder sizes.
/// It cannot tell a hole from a boss, measure depth, or tie a cylinder to a part inside an assembly.
/// </summary>
public class BasicStepEngine : IStepGeometryEngine
{
    public const string EngineName = "Basic STEP reader";
    public string Name => EngineName;

    public async Task<StepGeometry> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        var summary = StepReader.Read(await File.ReadAllTextAsync(filePath, System.Text.Encoding.Latin1, ct));
        var parts = summary.Components.Count > 0
            ? summary.Components.Select(c => new PartGeometry(c.Name, c.Quantity)).ToList()
            : [new PartGeometry("", 1)];
        if (parts.Count == 1)
            parts[0] = parts[0] with { Holes = summary.Cylinders.Select(c => new HoleGeometry(c.DiameterIn, null, null, c.FaceCount, null)).ToList() };
        return new StepGeometry(Name, parts, []);
    }
}

public static class GeometryFeatures
{
    /// <summary>"+Z", "-X", or the vector for a direction that is not along an axis.</summary>
    public static string DirectionName(decimal[]? d)
    {
        if (d is not { Length: 3 }) return "";
        string[] axes = ["X", "Y", "Z"];
        for (int i = 0; i < 3; i++)
            if (Math.Abs(Math.Abs(d[i]) - 1m) < 0.001m) return (d[i] > 0 ? "+" : "-") + axes[i];
        return $"({d[0]:0.##}, {d[1]:0.##}, {d[2]:0.##})";
    }

    public static string SetupDirections(PartGeometry g) =>
        string.Join(", ", (g.AccessDirections ?? []).Select(DirectionName).Where(s => s.Length > 0).Distinct());

    /// <summary>Copies the measured size of the part onto it.</summary>
    public static void ApplyTo(Part part, PartGeometry g, string engine)
    {
        part.GeometryEngine = engine;
        if (g.BoundingBoxIn is { Length: 3 } b) (part.BoundingXIn, part.BoundingYIn, part.BoundingZIn) = (b[0], b[1], b[2]);
        part.VolumeIn3 = g.VolumeIn3;
        part.StockRemovalIn3 = g.RemovedVolumeIn3;
        part.MinInternalRadiusIn = g.MinInternalRadiusIn;
        string setups = SetupDirections(g);
        part.SetupDirections = setups.Length == 0 ? null : setups;
    }

    /// <summary>Features for the estimator to confirm. Nothing measured from a model is confirmed automatically.</summary>
    public static List<Feature> ToFeatures(PartGeometry g)
    {
        var features = new List<Feature>();
        foreach (var h in g.Holes ?? [])
        {
            bool measured = h.Through is not null;
            string from = DirectionName(h.Direction);
            features.Add(new Feature
            {
                Type = "Hole", DiameterIn = h.DiameterIn, DepthIn = h.DepthIn, Count = Math.Max(h.Count, 1),
                Through = h.Through, Direction = from.Length == 0 ? null : from,
                Source = "Model", Confirmed = false,
                ReviewFlag = measured
                    ? $"Measured from the model: {(h.Through == true ? "through hole" : "blind hole")}{(from.Length > 0 ? $" from {from}" : "")}. Confirm"
                    : "Cylindrical face from the model: confirm hole, bore or boss, and the count",
            });
        }
        foreach (var f in g.Floors ?? [])
        {
            string from = DirectionName(f.Direction);
            features.Add(new Feature
            {
                Type = "Pocket floor", DepthIn = f.DepthIn, AreaIn2 = f.AreaIn2, Count = 1,
                // Area times depth is the material standing over the floor: exact for a pocket, a fair guess for a step.
                VolumeIn3 = Math.Round(f.AreaIn2 * f.DepthIn, 4),
                Direction = from.Length == 0 ? null : from,
                Source = "Model", Confirmed = false,
                ReviewFlag = $"Measured from the model: floor {f.DepthIn:0.###} in below the top{(from.Length > 0 ? $", reached from {from}" : "")}" +
                             $"{(f.Count > 1 ? $", {f.Count} faces" : "")}. Volume is area times depth. Confirm",
            });
        }
        return features;
    }
}
