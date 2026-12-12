using System.Text.Json;
using Microsoft.Extensions.AI;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Planning;

public record PlanRequest(
    Part Part,
    int Quantity,
    IReadOnlyList<Machine> Machines,
    IReadOnlyList<Tool> Tools,
    IReadOnlyList<string> SimilarJobNotes);

public record DraftToolPass(string ToolCode, string OperationType, string FeatureType, string? Strategy,
    decimal? VolumeIn3, decimal? AreaIn2, decimal? HoleDepthIn, int HoleCount);

public record DraftOperation(int SetupNumber, string MachineCode, string Description, decimal SetupMinutes,
    List<DraftToolPass> ToolPasses);

public record PlanDraft(string DraftedBy, string? Model, List<DraftOperation> Operations, string? Notes);

/// <summary>Whoever drafts the routing: an LLM behind IChatClient, or a human starting from a blank plan.</summary>
public interface IPlanDrafter
{
    Task<PlanDraft> DraftAsync(PlanRequest request, CancellationToken ct = default);
}

/// <summary>"Human only": no AI draft; the estimator builds the routing.</summary>
public class ManualPlanDrafter : IPlanDrafter
{
    public Task<PlanDraft> DraftAsync(PlanRequest request, CancellationToken ct = default) =>
        Task.FromResult(new PlanDraft(AiSetting.HumanOnly, null, [], "No AI draft: human-only drafting is selected."));
}

/// <summary>
/// Drafts a routing with any model exposed as IChatClient (Bedrock, OpenAI, Ollama...).
/// The model returns operations and quantities only; time and cost are computed in code.
/// </summary>
public class LlmPlanDrafter(IChatClient chat, string providerName, string? modelName) : IPlanDrafter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public const string SystemPrompt = """
        You are a CNC process planner. Given a part's features, the shop's machines and its tool library,
        draft a routing. Use only machine codes and tool codes from the lists provided.
        Do not estimate time or cost; the shop's software computes those.
        Put a part whose shape is Turned on a lathe when the shop has one.
        Plan one setup for each side the tool must reach unless a machine with more axes covers several.
        Keep cutters for pockets no larger than twice the smallest inside corner radius.
        similarJobs lists the most similar parts this shop has already made, with planned and measured times; prefer what worked there.
        Reply with JSON only, in this shape:
        {"operations":[{"setupNumber":1,"machineCode":"","description":"","setupMinutes":0,
          "toolPasses":[{"toolCode":"","operationType":"Roughing|Finishing|Drilling|Reaming|Tapping|Chamfering|Spot drilling",
            "featureType":"","strategy":"","volumeIn3":null,"areaIn2":null,"holeDepthIn":null,"holeCount":0}]}],
         "notes":""}
        """;

    public async Task<PlanDraft> DraftAsync(PlanRequest request, CancellationToken ct = default)
    {
        var user = JsonSerializer.Serialize(new
        {
            part = new
            {
                request.Part.PartNumber, request.Part.Material,
                sizeIn = request.Part.BoundingXIn is null ? null : new[] { request.Part.BoundingXIn, request.Part.BoundingYIn, request.Part.BoundingZIn },
                request.Part.VolumeIn3, materialToRemoveFromABlockIn3 = request.Part.StockRemovalIn3,
                smallestInsideCornerRadiusIn = request.Part.MinInternalRadiusIn,
                sidesTheToolMustReach = request.Part.SetupDirections,
                shape = request.Part.ShapeClass,
                request.Part.Features,
            },
            request.Quantity,
            machines = request.Machines.Where(m => m.Active).Select(m => new
            {
                m.Code, m.Type, m.Axes, m.XTravelIn, m.YTravelIn, m.ZTravelIn, m.MaxSpindleRpm, m.Probing,
            }),
            tools = request.Tools.Select(t => new { t.Code, t.Type, t.DiameterIn, t.Flutes, t.FluteLengthIn }),
            similarJobs = request.SimilarJobNotes,
        }, Json);

        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, user)],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
            ct);

        var parsed = Parse(response.Text);
        return new PlanDraft(providerName, modelName, parsed.Operations ?? [], parsed.Notes);
    }

    internal record Payload(List<DraftOperation>? Operations, string? Notes);

    internal static Payload Parse(string text)
    {
        // Tolerate a fenced or prefixed reply by taking the outermost JSON object.
        int start = text.IndexOf('{'), end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new FormatException("The model did not return a JSON plan.");
        return JsonSerializer.Deserialize<Payload>(text[start..(end + 1)], Json)
               ?? throw new FormatException("The model returned an empty plan.");
    }
}
