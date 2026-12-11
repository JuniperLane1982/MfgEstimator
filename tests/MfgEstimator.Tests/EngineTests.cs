using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Planning;
using MfgEstimator.Core.Rates;
using MfgEstimator.Core.Timing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Tests;

public class MachineRateTests
{
    private static Machine ExampleMachine() => new()
    {
        Code = "VMC-01", PurchasePrice = 165000, DepreciationYears = 10, AnnualMaintenance = 3500,
        FloorSpaceSqFt = 120, PowerDrawKw = 12, OperatorsPerMachine = 1,
    };

    [Fact]
    public void Matches_the_workbook_example_row()
    {
        var r = MachineRateCalculator.Calculate(ExampleMachine(), new ShopRates());
        Assert.Equal(10.00m, r.Ownership);       // 165000/10/2000 + 3500/2000
        Assert.Equal(2.76m, r.FloorAndPower);    // 120*18/2000 + 12*0.14
        Assert.Equal(45.00m, r.Labor);
        Assert.Equal(14.44m, r.Overhead);
        Assert.Equal(72.20m, r.Calculated);
        Assert.Equal(72.20m, r.RateUsed);
        Assert.Null(r.UnattendedRate);
    }

    [Fact]
    public void Override_wins_and_unattended_rate_excludes_labor()
    {
        var m = ExampleMachine();
        m.OverrideRatePerHour = 95m;
        m.UnattendedCapable = true;
        var r = MachineRateCalculator.Calculate(m, new ShopRates());
        Assert.Equal(95m, r.RateUsed);
        Assert.Equal(15.95m, r.UnattendedRate);  // (10 + 2.76) * 1.25
    }

    [Fact]
    public void Blank_machine_costs_only_labor_and_overhead()
    {
        var r = MachineRateCalculator.Calculate(new Machine { Code = "X" }, new ShopRates());
        Assert.Equal(56.25m, r.Calculated);
    }
}

public class CuttingDataTests
{
    private const string Al = "Aluminum 6061-T6";

    [Fact]
    public void Same_tool_gets_different_rows_for_roughing_wall_and_floor()
    {
        var rows = DummyToolLibrary.CuttingData;
        var rough = CuttingDataSelector.Select(rows, "T-EM-500-3", Al, "Roughing", "Pocket wall");
        var wall = CuttingDataSelector.Select(rows, "T-EM-500-3", Al, "Finishing", "Pocket wall");
        var floor = CuttingDataSelector.Select(rows, "T-EM-500-3", Al, "Finishing", "Pocket floor");
        Assert.Equal("Any", rough!.FeatureType);          // falls back to Any
        Assert.Equal(0.01m, wall!.RadialWocIn);
        Assert.Equal(0.3m, floor!.RadialWocIn);
        Assert.Null(CuttingDataSelector.Select(rows, "T-EM-500-3", Al, "Finishing", "Thread"));
    }

    [Fact]
    public void Every_dummy_cutting_row_points_at_a_dummy_tool()
    {
        var codes = DummyToolLibrary.Tools.Select(t => t.Code).ToHashSet();
        Assert.All(DummyToolLibrary.CuttingData, r => Assert.Contains(r.ToolCode, codes));
    }
}

public class ToolPassTimeTests
{
    private const string Al = "Aluminum 6061-T6";
    private static Tool Tool(string code) => DummyToolLibrary.Tools.Single(t => t.Code == code);
    private static CuttingData Data(string code, string op, string feature) =>
        CuttingDataSelector.Select(DummyToolLibrary.CuttingData, code, Al, op, feature)!;

    [Fact]
    public void Roughing_time_is_volume_over_mrr()
    {
        var p = ToolPassTimeCalculator.Parameters(Tool("T-EM-500-3"), Data("T-EM-500-3", "Roughing", "Any"), null);
        Assert.Equal(6875.49m, Math.Round(p.Rpm, 2));      // 900*12/(pi*0.5)
        Assert.Equal(82.51m, Math.Round(p.FeedIpm, 2));    // rpm*0.004*3
        Assert.Equal(4.125m, Math.Round(p.MrrIn3PerMin!.Value, 3));

        var pass = new ToolPass { OperationType = "Roughing", VolumeIn3 = 8.25m };
        var t = ToolPassTimeCalculator.Calculate(pass, Tool("T-EM-500-3"), Data("T-EM-500-3", "Roughing", "Any"), null);
        Assert.Equal(2.00m, t.CutMinutes);
        Assert.Equal(0.30m, t.NonCutMinutes);
    }

    [Fact]
    public void Machine_limits_cap_rpm_and_add_tool_change()
    {
        var machine = new Machine { MaxSpindleRpm = 5000, ToolChangeSeconds = 6 };
        var data = Data("T-EM-500-3", "Roughing", "Any");
        var p = ToolPassTimeCalculator.Parameters(Tool("T-EM-500-3"), data, machine);
        Assert.True(p.RpmCapped);
        Assert.Equal(60m, p.FeedIpm);                      // 5000*0.004*3
        var t = ToolPassTimeCalculator.Calculate(
            new ToolPass { OperationType = "Roughing", VolumeIn3 = 6m }, Tool("T-EM-500-3"), data, machine);
        Assert.Equal(2.00m, t.CutMinutes);                 // 6 / (1.0*0.05*60)
        Assert.Equal(0.40m, t.NonCutMinutes);              // 15% + 0.1 min tool change
    }

    [Fact]
    public void Drilling_uses_feed_per_rev_and_hole_count()
    {
        var data = Data("T-DR-201", "Drilling", "Hole");
        var pass = new ToolPass { OperationType = "Drilling", HoleDepthIn = 0.5m, HoleCount = 4 };
        var t = ToolPassTimeCalculator.Calculate(pass, Tool("T-DR-201"), data, null);
        // rpm = 350*12/(pi*0.201) = 6651.3; feed = 26.61 ipm; (0.5+0.1)/26.61*4 = 0.09 min
        Assert.Equal(0.09m, t.CutMinutes);
    }

    [Fact]
    public void Finishing_floor_and_wall_take_different_times_with_the_same_tool()
    {
        var tool = Tool("T-EM-500-3");
        var floor = ToolPassTimeCalculator.Calculate(new ToolPass { OperationType = "Finishing", AreaIn2 = 10m },
            tool, Data("T-EM-500-3", "Finishing", "Pocket floor"), null);
        var wall = ToolPassTimeCalculator.Calculate(new ToolPass { OperationType = "Finishing", AreaIn2 = 10m },
            tool, Data("T-EM-500-3", "Finishing", "Pocket wall"), null);
        Assert.True(floor.CutMinutes > 0 && wall.CutMinutes > 0);
        Assert.NotEqual(floor.CutMinutes, wall.CutMinutes);
    }

    [Fact]
    public void Pass_without_geometry_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => ToolPassTimeCalculator.Calculate(
            new ToolPass { OperationType = "Tapping", HoleCount = 4 }, Tool("T-TP-25020"), Data("T-TP-25020", "Tapping", "Thread"), null));
        Assert.Throws<InvalidOperationException>(() => ToolPassTimeCalculator.Calculate(
            new ToolPass { OperationType = "Roughing" }, Tool("T-EM-500-3"), Data("T-EM-500-3", "Roughing", "Any"), null));
    }
}

public class PlanDrafterTests
{
    [Fact]
    public async Task Human_only_returns_an_empty_draft()
    {
        var draft = await new ManualPlanDrafter().DraftAsync(new PlanRequest(new Part(), 1, [], [], []));
        Assert.Equal(AiSetting.HumanOnly, draft.DraftedBy);
        Assert.Empty(draft.Operations);
    }

    [Fact]
    public void Parses_a_fenced_json_plan()
    {
        var text = "```json\n{\"operations\":[{\"setupNumber\":1,\"machineCode\":\"VMC-01\",\"description\":\"Op 10\",\"setupMinutes\":30,"
                   + "\"toolPasses\":[{\"toolCode\":\"T-DR-201\",\"operationType\":\"Drilling\",\"featureType\":\"Hole\",\"strategy\":\"Peck\","
                   + "\"volumeIn3\":null,\"areaIn2\":null,\"holeDepthIn\":0.5,\"holeCount\":4}]}],\"notes\":\"ok\"}\n```";
        var p = LlmPlanDrafter.Parse(text);
        Assert.Single(p.Operations!);
        Assert.Equal(4, p.Operations![0].ToolPasses[0].HoleCount);
        Assert.Throws<FormatException>(() => LlmPlanDrafter.Parse("no plan here"));
    }
}
