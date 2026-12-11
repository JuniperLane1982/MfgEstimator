namespace MfgEstimator.Core.Domain;

/// <summary>Pipeline steps whose drafter is chosen in Admin, AI settings.</summary>
public static class PipelineStep
{
    public const string PlanDrafter = "PlanDrafter";
    public const string PrintReader = "PrintReader";
    public const string Chat = "Chat";
    public const string Embedding = "Embedding";
    public const string FallbackDrafter = "FallbackDrafter";
    public static readonly string[] All = [PlanDrafter, PrintReader, Chat, Embedding, FallbackDrafter];
}

/// <summary>Which provider and model handles one pipeline step.</summary>
public class AiSetting
{
    public const string HumanOnly = "HumanOnly";
    public int Id { get; set; }
    public string Step { get; set; } = PipelineStep.PlanDrafter;
    /// <summary>A configured provider key (e.g. "Bedrock", "Ollama") or "HumanOnly".</summary>
    public string Provider { get; set; } = HumanOnly;
    public string? Model { get; set; }
    public string? PromptVersion { get; set; }
    public decimal Temperature { get; set; } = 0.2m;
    public bool Enabled { get; set; } = true;
    public string? ChangedBy { get; set; }
    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Site-wide switches stored in the database.</summary>
public class AppSetting
{
    public const string CustomerAccessEnabled = "CustomerAccessEnabled";
    public const string CompareMode = "CompareMode";
    public const string ToolLibrarySource = "ToolLibrarySource";
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Estimator = "Estimator";
    public const string Engineer = "Engineer";
    public const string ShopFloor = "ShopFloor";
    public const string Viewer = "Viewer";
    public const string Customer = "Customer";
    public static readonly string[] All = [Admin, Estimator, Engineer, ShopFloor, Viewer, Customer];
}
