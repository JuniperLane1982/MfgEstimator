namespace MfgEstimator.Core.Domain;

public class Assembly
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Customer { get; set; }
    public int Quantity { get; set; } = 1;
    public decimal AssemblyLaborHours { get; set; }
    public bool ControlledData { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public List<Component> Components { get; set; } = [];
}

public enum Sourcing { Make, Buy, CustomerSupplied }

/// <summary>One line of an assembly. A single-part upload is an assembly with one component.</summary>
public class Component
{
    public int Id { get; set; }
    public int AssemblyId { get; set; }
    public int PartId { get; set; }
    public Part Part { get; set; } = null!;
    public int QuantityPerAssembly { get; set; } = 1;
    public Sourcing Sourcing { get; set; } = Sourcing.Make;
    public bool IncludedInQuote { get; set; } = true;
    public string? ExclusionReason { get; set; }
}

public class Part
{
    public int Id { get; set; }
    public string PartNumber { get; set; } = "";
    public string? Revision { get; set; }
    public string? Description { get; set; }
    public string? Material { get; set; }
    /// <summary>Raw stock cost for one part, dollars.</summary>
    public decimal StockCostEach { get; set; }
    public string? ModelFile { get; set; }
    public string? PrintFile { get; set; }
    /// <summary>Which engine measured the solid model, when one did.</summary>
    public string? GeometryEngine { get; set; }
    /// <summary>Smallest box around the part, inches.</summary>
    public decimal? BoundingXIn { get; set; }
    public decimal? BoundingYIn { get; set; }
    public decimal? BoundingZIn { get; set; }
    public decimal? VolumeIn3 { get; set; }
    /// <summary>Bounding box volume minus part volume: the most a block of stock that size would lose.</summary>
    public decimal? StockRemovalIn3 { get; set; }
    /// <summary>Smallest inside corner radius. It limits the cutter diameter.</summary>
    public decimal? MinInternalRadiusIn { get; set; }
    /// <summary>Sides the tool has to reach, for example "+Z, -X". A guide to the number of setups.</summary>
    public string? SetupDirections { get; set; }
    /// <summary>"Milled", "Turned" or "Turned with milled features", with the turned size when there is one.</summary>
    public string? ShapeClass { get; set; }
    public List<Feature> Features { get; set; } = [];
}

public class Feature
{
    public int Id { get; set; }
    public int PartId { get; set; }
    /// <summary>Hole, Pocket floor, Pocket wall, Thread, Bore, Slot, Face, 3D surface...</summary>
    public string Type { get; set; } = "";
    public decimal? DiameterIn { get; set; }
    public decimal? DepthIn { get; set; }
    /// <summary>Material removed when roughing this feature, cubic inches.</summary>
    public decimal? VolumeIn3 { get; set; }
    /// <summary>Finished surface area, square inches.</summary>
    public decimal? AreaIn2 { get; set; }
    public int Count { get; set; } = 1;
    public string? Tolerance { get; set; }
    public string? GdtCallout { get; set; }
    public string? ThreadCallout { get; set; }
    public string? Finish { get; set; }
    /// <summary>True for a through hole, false for a blind one, null when not measured.</summary>
    public bool? Through { get; set; }
    /// <summary>Side the tool comes in from, for example "+Z".</summary>
    public string? Direction { get; set; }
    /// <summary>Model, Print, or Both.</summary>
    public string Source { get; set; } = "Model";
    public bool Confirmed { get; set; }
    public string? ReviewFlag { get; set; }
}

public class Estimate
{
    public int Id { get; set; }
    public int ComponentId { get; set; }
    public int Quantity { get; set; }
    public string DraftedBy { get; set; } = AiSetting.HumanOnly;
    public string? Model { get; set; }
    public string? PromptVersion { get; set; }
    public int Version { get; set; } = 1;
    public bool Approved { get; set; }
    public string? DraftNotes { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    /// <summary>Set when shop-floor actuals are recorded. The routing is locked from then on.</summary>
    public DateTime? ActualsRecordedAtUtc { get; set; }
    public string? ActualsRecordedBy { get; set; }
    public int? ActualQuantity { get; set; }
    public string? ActualsNote { get; set; }
    public List<Operation> Operations { get; set; } = [];
}

public class Operation
{
    public int Id { get; set; }
    public int EstimateId { get; set; }
    public int Sequence { get; set; }
    public int SetupNumber { get; set; } = 1;
    public string MachineCode { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal SetupMinutes { get; set; }
    public decimal? ActualSetupMinutes { get; set; }
    public List<ToolPass> ToolPasses { get; set; } = [];
}

/// <summary>One tool doing one kind of cut on a set of features. The unit of time estimation.</summary>
public class ToolPass
{
    public int Id { get; set; }
    public int OperationId { get; set; }
    public int Sequence { get; set; }
    public string ToolCode { get; set; } = "";
    public string OperationType { get; set; } = "Roughing";
    public string FeatureType { get; set; } = CuttingData.AnyFeature;
    public string? Strategy { get; set; }
    /// <summary>Roughing: volume to remove (in3). Finishing: area to finish (in2). Hole ops: unused.</summary>
    public decimal? VolumeIn3 { get; set; }
    public decimal? AreaIn2 { get; set; }
    public decimal? HoleDepthIn { get; set; }
    public int HoleCount { get; set; }
    public decimal EstimatedCutMinutes { get; set; }
    public decimal EstimatedNonCutMinutes { get; set; }
    public decimal CalibrationFactor { get; set; } = 1m;
    public decimal? CamMinutes { get; set; }
    /// <summary>Measured minutes per part for this tool, entered after the job ran.</summary>
    public decimal? ActualMinutes { get; set; }
}
