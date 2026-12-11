using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Timing;

public record CutParameters(decimal Rpm, decimal FeedIpm, decimal? MrrIn3PerMin, bool RpmCapped, bool FeedCapped);

public record ToolPassTime(decimal CutMinutes, decimal NonCutMinutes, CutParameters Parameters)
{
    public decimal TotalMinutes => CutMinutes + NonCutMinutes;
}

/// <summary>
/// Formula-based time for one tool pass. Deterministic: the LLM chooses tools and strategy,
/// this code computes the minutes.
/// </summary>
public static class ToolPassTimeCalculator
{
    /// <summary>Share of cut time added for rapids, lead-ins and air cutting.</summary>
    public const decimal NonCutFactor = 0.15m;
    /// <summary>Approach + breakthrough allowance per hole, inches.</summary>
    public const decimal HoleApproachIn = 0.1m;

    public static CutParameters Parameters(Tool tool, CuttingData data, Machine? machine)
    {
        if (tool.DiameterIn <= 0) throw new ArgumentException($"Tool {tool.Code} has no diameter.");
        decimal rpm = data.Sfm * 12m / ((decimal)Math.PI * tool.DiameterIn);
        bool rpmCapped = false, feedCapped = false;
        if (machine?.MaxSpindleRpm is > 0 && rpm > machine.MaxSpindleRpm.Value)
        {
            rpm = machine.MaxSpindleRpm.Value;
            rpmCapped = true;
        }
        bool hole = CuttingData.IsHoleOperation(data.Operation);
        decimal feed = hole ? rpm * data.ChipLoadIn : rpm * data.ChipLoadIn * tool.Flutes;
        if (machine?.MaxCuttingFeedIpm is > 0 && feed > machine.MaxCuttingFeedIpm.Value)
        {
            feed = machine.MaxCuttingFeedIpm.Value;
            feedCapped = true;
        }
        decimal? mrr = !hole && data.AxialDocIn is > 0 && data.RadialWocIn is > 0
            ? data.AxialDocIn.Value * data.RadialWocIn.Value * feed
            : null;
        return new CutParameters(rpm, feed, mrr, rpmCapped, feedCapped);
    }

    public static ToolPassTime Calculate(ToolPass pass, Tool tool, CuttingData data, Machine? machine)
    {
        var p = Parameters(tool, data, machine);
        if (p.FeedIpm <= 0) throw new InvalidOperationException($"Feed is zero for tool {tool.Code}.");

        decimal cut;
        if (CuttingData.IsHoleOperation(data.Operation))
        {
            if (pass.HoleDepthIn is not > 0)
                throw new InvalidOperationException($"Tool pass for {tool.Code} needs a hole depth.");
            decimal depth = pass.HoleDepthIn.Value + HoleApproachIn;
            decimal perHole = depth / p.FeedIpm;
            if (data.Operation == "Tapping") perHole *= 2m; // feed in, reverse out
            cut = perHole * Math.Max(pass.HoleCount, 1);
        }
        else if (pass.OperationType == "Roughing" && pass.VolumeIn3 is > 0 && p.MrrIn3PerMin is > 0)
        {
            cut = pass.VolumeIn3.Value / p.MrrIn3PerMin.Value;
        }
        else if (pass.AreaIn2 is > 0)
        {
            // Finishing: path length = area / stepover, where the stepover is the smaller of
            // axial and radial engagement (walls step down, floors step over).
            decimal step = Smallest(data.AxialDocIn, data.RadialWocIn)
                           ?? throw new InvalidOperationException($"No depth or width of cut for tool {tool.Code}.");
            cut = pass.AreaIn2.Value / step / p.FeedIpm;
        }
        else
        {
            throw new InvalidOperationException(
                $"Tool pass for {tool.Code} needs a volume (roughing), an area (finishing) or a hole depth.");
        }

        decimal toolChange = (machine?.ToolChangeSeconds ?? 0m) / 60m;
        decimal nonCut = cut * NonCutFactor + toolChange;
        return new ToolPassTime(Round(cut), Round(nonCut), p);
    }

    private static decimal? Smallest(decimal? a, decimal? b) => (a, b) switch
    {
        ( > 0, > 0) => Math.Min(a.Value, b.Value),
        ( > 0, _) => a,
        (_, > 0) => b,
        _ => null,
    };

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
