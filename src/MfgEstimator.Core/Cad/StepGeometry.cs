using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Cad;

/// <summary>A group of identical holes. Direction is the side of the part the tool comes in from.</summary>
public record HoleGeometry(decimal DiameterIn, decimal? DepthIn, bool? Through, int Count, decimal[]? Direction);

/// <summary>A flat face a cutter reaches from above, with the part rising beside it: a pocket floor or a step.</summary>
public record FloorGeometry(decimal DepthIn, decimal AreaIn2, int Count, decimal[]? Direction);

/// <summary>A countersink, or a chamfer on the mouth of a hole.</summary>
public record CountersinkGeometry(decimal DiameterIn, decimal AngleDeg, decimal HoleDiameterIn, int Count, decimal[]? Direction);

/// <summary>Edge chamfers of one size. LegIn is set for 45 degree chamfers.</summary>
public record ChamferGeometry(decimal? LegIn, decimal FaceWidthIn, decimal AngleDeg, decimal LengthIn, int Count);

public record TurnedStep(decimal DiameterIn, decimal LengthIn);
public record TurnedGeometry(decimal[]? Axis, decimal MaxDiameterIn, decimal? LengthIn, List<TurnedStep>? Diameters);

public record PartGeometry(
    string Name, int Instances,
    decimal[]? BoundingBoxIn = null, decimal? VolumeIn3 = null, decimal? StockVolumeIn3 = null,
    decimal? RemovedVolumeIn3 = null, decimal? SurfaceAreaIn2 = null, decimal? MinInternalRadiusIn = null,
    List<HoleGeometry>? Holes = null, List<FloorGeometry>? Floors = null, List<decimal[]>? AccessDirections = null,
    string? Shape = null, TurnedGeometry? Turned = null,
    List<CountersinkGeometry>? Countersinks = null, List<ChamferGeometry>? Chamfers = null);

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
        part.ShapeClass = g.Turned is { } t
            ? $"{g.Shape}: {t.MaxDiameterIn:0.###} dia x {t.LengthIn:0.###} long, about {DirectionName(t.Axis).TrimStart('+', '-')}"
            : g.Shape;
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
            var taps = ThreadHints.ForTapDrill(h.DiameterIn);
            features.Add(new Feature
            {
                Type = "Hole", DiameterIn = h.DiameterIn, DepthIn = h.DepthIn, Count = Math.Max(h.Count, 1),
                Through = h.Through, Direction = from.Length == 0 ? null : from,
                Source = "Model", Confirmed = false,
                ReviewFlag = measured
                    ? $"Measured from the model: {(h.Through == true ? "through hole" : "blind hole")}{(from.Length > 0 ? $" from {from}" : "")}." +
                      (taps.Count > 0 ? $" The diameter is the tap drill for {string.Join(" or ", taps)}: check the print for a thread." : "") + " Confirm"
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
        foreach (var c in g.Countersinks ?? [])
        {
            string from = DirectionName(c.Direction);
            features.Add(new Feature
            {
                Type = "Chamfer", DiameterIn = c.DiameterIn, Count = Math.Max(c.Count, 1),
                Direction = from.Length == 0 ? null : from, Source = "Model", Confirmed = false,
                ReviewFlag = $"Measured from the model: {c.AngleDeg:0.#} degree countersink to {c.DiameterIn:0.###} dia on the {c.HoleDiameterIn:0.###} holes. Confirm",
            });
        }
        foreach (var c in g.Chamfers ?? [])
            features.Add(new Feature
            {
                Type = "Chamfer", DepthIn = c.LegIn ?? c.FaceWidthIn, Count = Math.Max(c.Count, 1),
                AreaIn2 = Math.Round(c.FaceWidthIn * c.LengthIn, 4), Source = "Model", Confirmed = false,
                ReviewFlag = $"Measured from the model: edge chamfer, " +
                             (c.LegIn is { } leg ? $"{leg:0.###} x 45 degrees" : $"{c.FaceWidthIn:0.###} wide at {c.AngleDeg:0.#} degrees") +
                             $", {c.LengthIn:0.##} in of edge in total. Confirm",
            });
        foreach (var d in g.Turned?.Diameters ?? [])
            features.Add(new Feature
            {
                Type = "Outside diameter", DiameterIn = d.DiameterIn, DepthIn = d.LengthIn, Count = 1,
                AreaIn2 = Math.Round((decimal)Math.PI * d.DiameterIn * d.LengthIn, 4), Source = "Model", Confirmed = false,
                ReviewFlag = $"Measured from the model: turned diameter {d.DiameterIn:0.###} for {d.LengthIn:0.###} in. Confirm",
            });
        return features;
    }
}

/// <summary>Threads are rarely modelled in STEP, but a hole at a tap drill size is a strong hint of one.</summary>
public static class ThreadHints
{
    public const decimal ToleranceIn = 0.0015m;

    // Standard tap drills for about 75 percent thread.
    private static readonly (string Thread, decimal DrillIn)[] TapDrills =
    [
        ("#4-40 UNC", 0.0890m), ("#6-32 UNC", 0.1065m), ("#8-32 UNC", 0.1360m), ("#10-24 UNC", 0.1495m), ("#10-32 UNF", 0.1590m),
        ("1/4-20 UNC", 0.2010m), ("1/4-28 UNF", 0.2130m), ("5/16-18 UNC", 0.2570m), ("5/16-24 UNF", 0.2720m),
        ("3/8-16 UNC", 0.3125m), ("3/8-24 UNF", 0.3320m), ("7/16-14 UNC", 0.3680m), ("1/2-13 UNC", 0.4219m), ("1/2-20 UNF", 0.4531m),
        ("M3x0.5", 2.5m / 25.4m), ("M4x0.7", 3.3m / 25.4m), ("M5x0.8", 4.2m / 25.4m), ("M6x1.0", 5.0m / 25.4m),
        ("M8x1.25", 6.8m / 25.4m), ("M10x1.5", 8.5m / 25.4m), ("M12x1.75", 10.2m / 25.4m),
    ];

    public static List<string> ForTapDrill(decimal diameterIn) =>
        TapDrills.Where(t => Math.Abs(t.DrillIn - diameterIn) <= ToleranceIn).Select(t => t.Thread).ToList();
}
