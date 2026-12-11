using System.Text.Json;
using Microsoft.Extensions.AI;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Planning;

public record PrintCallout(string Type, decimal? DiameterIn, decimal? DepthIn, int Count,
    string? Tolerance, string? GdtCallout, string? ThreadCallout, string? Finish);

public record PrintReadResult(string? PartNumber, string? Revision, string? Material, List<PrintCallout> Callouts, string? Notes);

/// <summary>Reads a 2D print with a vision model. Everything it returns is unconfirmed until a person checks it.</summary>
public class LlmPrintReader(IChatClient chat)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public const string SystemPrompt = """
        You read CNC part drawings. Extract only what the drawing states; never infer missing values.
        Convert millimeters to inches when the drawing is metric.
        Reply with JSON only, in this shape:
        {"partNumber":null,"revision":null,"material":null,"notes":null,
         "callouts":[{"type":"Hole|Bore|Thread|Pocket floor|Pocket wall|Slot|Face|Outside profile|Chamfer|3D surface",
           "diameterIn":null,"depthIn":null,"count":1,"tolerance":null,"gdtCallout":null,"threadCallout":null,"finish":null}]}
        """;

    public async Task<PrintReadResult> ReadAsync(byte[] file, string mediaType, CancellationToken ct = default)
    {
        var message = new ChatMessage(ChatRole.User,
        [
            new TextContent("Extract the title block and every dimensioned feature, tolerance, GD&T frame and thread callout."),
            new DataContent(file, mediaType),
        ]);
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.System, SystemPrompt), message],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, ct);
        return Parse(response.Text);
    }

    internal static PrintReadResult Parse(string text)
    {
        int start = text.IndexOf('{'), end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new FormatException("The model did not return JSON for the print.");
        var raw = JsonSerializer.Deserialize<Raw>(text[start..(end + 1)], Json)
                  ?? throw new FormatException("The model returned an empty result for the print.");
        return new PrintReadResult(raw.PartNumber, raw.Revision, raw.Material, raw.Callouts ?? [], raw.Notes);
    }

    private record Raw(string? PartNumber, string? Revision, string? Material, List<PrintCallout>? Callouts, string? Notes);

    public static Feature ToFeature(PrintCallout c) => new()
    {
        Type = string.IsNullOrWhiteSpace(c.Type) ? "Hole" : c.Type,
        DiameterIn = c.DiameterIn, DepthIn = c.DepthIn, Count = Math.Max(c.Count, 1),
        Tolerance = c.Tolerance, GdtCallout = c.GdtCallout, ThreadCallout = c.ThreadCallout, Finish = c.Finish,
        Source = "Print", Confirmed = false, ReviewFlag = "Read from print by AI: confirm",
    };
}
