namespace MfgEstimator.Core.Domain;

/// <summary>Shop-wide rates and assumptions. One row; edited in Admin, Shop data.</summary>
public class ShopRates
{
    public int Id { get; set; } = 1;
    public decimal OperatorRatePerHour { get; set; } = 45m;
    public decimal SetupRatePerHour { get; set; } = 55m;
    public decimal ProgrammingRatePerHour { get; set; } = 75m;
    public decimal InspectionRatePerHour { get; set; } = 60m;
    /// <summary>Fraction, e.g. 0.25 = 25%.</summary>
    public decimal OverheadFraction { get; set; } = 0.25m;
    public decimal DefaultMarkupFraction { get; set; } = 0.20m;
    public decimal ElectricityCostPerKwh { get; set; } = 0.14m;
    public decimal FloorSpaceCostPerSqFtYear { get; set; } = 18m;
    public decimal ShiftHoursPerYear { get; set; } = 2000m;
    public decimal MinimumOrderCharge { get; set; } = 150m;
    public decimal DefaultToleranceIn { get; set; } = 0.005m;
}

public class Machine
{
    public int Id { get; set; }
    /// <summary>Short unique code such as VMC-01.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string Type { get; set; } = "3-axis VMC";
    public int Axes { get; set; } = 3;
    public string? Control { get; set; }
    public decimal? XTravelIn { get; set; }
    public decimal? YTravelIn { get; set; }
    public decimal? ZTravelIn { get; set; }
    public decimal? MaxPartWeightLb { get; set; }
    public decimal? MaxSwingDiaIn { get; set; }
    public decimal? MaxBarDiaIn { get; set; }
    public int? MaxSpindleRpm { get; set; }
    public decimal? SpindlePowerHp { get; set; }
    public string? SpindleTaper { get; set; }
    public decimal? MaxCuttingFeedIpm { get; set; }
    public decimal? RapidIpm { get; set; }
    public int? ToolCapacity { get; set; }
    public decimal? ToolChangeSeconds { get; set; }
    public int Pallets { get; set; }
    public bool Probing { get; set; }
    public bool ThroughSpindleCoolant { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal? DepreciationYears { get; set; }
    public decimal? AnnualMaintenance { get; set; }
    public decimal? FloorSpaceSqFt { get; set; }
    public decimal? PowerDrawKw { get; set; }
    public decimal OperatorsPerMachine { get; set; } = 1m;
    public bool UnattendedCapable { get; set; }
    /// <summary>When set, used instead of the calculated rate.</summary>
    public decimal? OverrideRatePerHour { get; set; }
    public bool Active { get; set; } = true;
    public string? Notes { get; set; }
}

public class Tool
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "End mill";
    public decimal DiameterIn { get; set; }
    public int Flutes { get; set; }
    public decimal CornerRadiusIn { get; set; }
    public decimal? FluteLengthIn { get; set; }
    public decimal? StickoutIn { get; set; }
    public string? ToolMaterial { get; set; }
    public string? Coating { get; set; }
    public string? Holder { get; set; }
    public string? Vendor { get; set; }
    public string? VendorPartNumber { get; set; }
    public decimal? Cost { get; set; }
    public decimal? ExpectedLifeMinutes { get; set; }
}

/// <summary>
/// Cutting parameters for one tool in one material, for one operation (roughing, finishing...)
/// on one feature type. The same tool has many rows. FeatureType "Any" is the fallback.
/// </summary>
public class CuttingData
{
    public const string AnyFeature = "Any";
    public int Id { get; set; }
    public string ToolCode { get; set; } = "";
    public string Material { get; set; } = "";
    public string Operation { get; set; } = "Roughing";
    public string FeatureType { get; set; } = AnyFeature;
    public string? Strategy { get; set; }
    /// <summary>Surface speed, ft/min.</summary>
    public decimal Sfm { get; set; }
    /// <summary>in/tooth for mills; in/rev for drills, reamers and taps.</summary>
    public decimal ChipLoadIn { get; set; }
    public decimal? AxialDocIn { get; set; }
    public decimal? RadialWocIn { get; set; }
    public string? Notes { get; set; }

    public static bool IsHoleOperation(string operation) => operation is
        "Drilling" or "Spot drilling" or "Reaming" or "Tapping";
}
