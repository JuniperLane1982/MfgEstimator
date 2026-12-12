using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Pricing;
using MfgEstimator.Core.Rates;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Core.Chat;

/// <summary>One turn of the conversation about a component. Kept so the answers can be reviewed later.</summary>
public class PartChatMessage
{
    public const string User = "user", Assistant = "assistant";
    public int Id { get; set; }
    public int ComponentId { get; set; }
    public string Role { get; set; } = User;
    public string Text { get; set; } = "";
    public string? Author { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public record PartChatInput(
    Assembly Job, Component Component, Estimate? Estimate, EstimatePrice? Price,
    ShopRates Shop, IReadOnlyList<Machine> Machines, IReadOnlyList<Tool> Tools, IReadOnlyList<CuttingData> CuttingData,
    IReadOnlyList<string>? SimilarJobs = null);

/// <summary>
/// Answers any question about one component (setup, tools, feeds and speeds, pricing, alternatives) with
/// whichever model the Admin chose for the Chat step. The model sees the same numbers the estimator sees;
/// it explains and suggests, it does not change the estimate.
/// </summary>
public class PartChat(IChatClient chat)
{
    /// <summary>Older turns beyond this are left out of the prompt; they stay in the database.</summary>
    public const int HistoryTurns = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public const string SystemPrompt = """
        You are a senior CNC manufacturing engineer and estimator helping a shop's estimator with one part.
        The user message that starts with PART CONTEXT holds the facts: the part and its features, the current
        routing with per-tool times and costs computed by the shop's software, the shop's machines with hourly
        rates, the tool library and its cutting data for this material. When the shop has quoted or made parts
        like this one, similarEarlierParts lists them with their planned times and, where the job ran, the
        actual times. Use them as evidence, and say which earlier part you are drawing on.

        Rules:
        - Answer any question about this part: machine choice, setups and workholding, tool selection, feeds and
          speeds, cycle time, pricing, tolerances, risks, and ways to make it cheaper, faster or more reliable.
        - Use the numbers in the context. When you quote a time, rate or cost, it must come from the context or
          be simple arithmetic on it, and you must show the arithmetic.
        - When the context does not contain what you need (for example a feature is unconfirmed, there is no
          routing yet, or a dimension is missing), say what is missing instead of guessing.
        - Recommend only machines and tools from the lists, unless you clearly say the shop would have to buy or
          outsource something.
        - General machining knowledge is welcome, but label it as general guidance, not shop data.
        - You cannot change the estimate. Describe the change so the estimator can make it in the routing.
        - Be direct and brief. Plain text, short paragraphs or a short list.
        """;

    public async Task<string> AskAsync(PartChatInput input, IReadOnlyList<PartChatMessage> history, string question,
        float? temperature = null, CancellationToken ct = default)
    {
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, "PART CONTEXT\n" + BuildContext(input)),
            new(ChatRole.Assistant, "Understood. I will answer from this context."),
        };
        foreach (var m in history.OrderBy(m => m.Id).TakeLast(HistoryTurns))
            messages.Add(new ChatMessage(m.Role == PartChatMessage.Assistant ? ChatRole.Assistant : ChatRole.User, m.Text));
        messages.Add(new ChatMessage(ChatRole.User, question));

        var response = await chat.GetResponseAsync(messages, new ChatOptions { Temperature = temperature }, ct);
        var text = response.Text?.Trim();
        return string.IsNullOrEmpty(text) ? throw new FormatException("The model returned an empty answer.") : text;
    }

    /// <summary>Everything the model may use, as JSON. Only tools and cutting data relevant to this part are sent.</summary>
    public static string BuildContext(PartChatInput i)
    {
        var part = i.Component.Part;
        var usedTools = i.Estimate?.Operations.SelectMany(o => o.ToolPasses).Select(t => t.ToolCode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var cutting = i.CuttingData
            .Where(c => string.Equals(c.Material, part.Material, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return JsonSerializer.Serialize(new
        {
            job = new { i.Job.Name, i.Job.Customer, assemblyQuantity = i.Job.Quantity },
            component = new
            {
                part.PartNumber, part.Revision, part.Description, part.Material, part.StockCostEach,
                i.Component.QuantityPerAssembly,
                orderQuantity = i.Job.Quantity * i.Component.QuantityPerAssembly,
                sourcing = i.Component.Sourcing,
                i.Component.IncludedInQuote, i.Component.ExclusionReason,
                hasSolidModel = part.ModelFile is not null, hasPrint = part.PrintFile is not null,
                measuredBy = part.GeometryEngine,
                sizeIn = part.BoundingXIn is null ? null : new[] { part.BoundingXIn, part.BoundingYIn, part.BoundingZIn },
                part.VolumeIn3, materialToRemoveFromABlockIn3 = part.StockRemovalIn3,
                smallestInsideCornerRadiusIn = part.MinInternalRadiusIn, sidesTheToolMustReach = part.SetupDirections,
                shape = part.ShapeClass,
            },
            features = part.Features.Select(f => new
            {
                f.Type, f.DiameterIn, f.DepthIn, f.VolumeIn3, f.AreaIn2, f.Count, f.Tolerance, f.GdtCallout,
                f.ThreadCallout, f.Finish, f.Through, toolComesFrom = f.Direction, f.Source, f.Confirmed, f.ReviewFlag,
            }),
            routing = i.Estimate is null || i.Price is null ? null : new
            {
                i.Estimate.Version, i.Estimate.Approved, i.Estimate.DraftedBy, i.Estimate.DraftNotes,
                operations = i.Price.Operations.Select(o => new
                {
                    o.Sequence, o.SetupNumber, o.MachineCode, o.Description, o.SetupMinutes, o.SetupCost,
                    machineRatePerHour = o.RatePerHour, o.RunMinutesPerPart, o.RunCostPerPart,
                    toolPasses = o.ToolPasses.Select(t => new
                    {
                        t.Sequence, t.ToolCode, t.ToolDescription, t.OperationType, t.FeatureType,
                        t.CutMinutes, t.NonCutMinutes, t.CalibrationFactor, minutesPerPart = t.Minutes,
                        t.Rpm, t.FeedIpm, limitedByMachineSpindleOrFeed = t.SpeedCapped, t.Warning,
                    }),
                }),
                totals = new
                {
                    i.Price.Quantity, i.Price.RunMinutesPerPart, i.Price.SetupMinutes, i.Price.TotalHours,
                    i.Price.RunCostPerPart, i.Price.SetupCost, i.Price.StockCostEach, i.Price.TotalCost,
                    i.Price.MarkupFraction, i.Price.Price, i.Price.UnitPrice,
                    fullyPriced = i.Price.Complete, i.Price.Warnings,
                },
            },
            similarEarlierParts = i.SimilarJobs is { Count: > 0 } ? i.SimilarJobs : null,
            routingStatus = i.Estimate is null ? "No routing has been made for this component yet." : null,
            shop = new
            {
                i.Shop.SetupRatePerHour, i.Shop.OperatorRatePerHour, i.Shop.OverheadFraction,
                i.Shop.DefaultMarkupFraction, i.Shop.MinimumOrderCharge, i.Shop.DefaultToleranceIn,
                minimumOrderChargeNote = "Applies once to the whole quote, not to each component.",
            },
            machines = i.Machines.Where(m => m.Active).Select(m => new
            {
                m.Code, m.Name, m.Type, m.Axes, m.XTravelIn, m.YTravelIn, m.ZTravelIn, m.MaxSpindleRpm,
                m.MaxCuttingFeedIpm, m.SpindlePowerHp, m.ToolChangeSeconds, m.Pallets, m.Probing,
                m.ThroughSpindleCoolant, m.UnattendedCapable,
                ratePerHour = MachineRateCalculator.Calculate(m, i.Shop).RateUsed,
            }),
            tools = i.Tools
                .Where(t => usedTools.Contains(t.Code) || cutting.Any(c => string.Equals(c.ToolCode, t.Code, StringComparison.OrdinalIgnoreCase)))
                .Select(t => new { t.Code, t.Description, t.Type, t.DiameterIn, t.Flutes, t.CornerRadiusIn, t.FluteLengthIn, t.StickoutIn, t.ToolMaterial, t.Coating }),
            cuttingDataForThisMaterial = cutting.Select(c => new
            {
                c.ToolCode, c.Operation, c.FeatureType, c.Strategy, c.Sfm, c.ChipLoadIn, c.AxialDocIn, c.RadialWocIn, c.Notes,
            }),
        }, Json);
    }
}
