using MfgEstimator.Core.Cad;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Pricing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Tests;

public class EstimatePricerTests
{
    private const string Al = "Aluminum 6061-T6";
    private static readonly Machine Vmc = new()
    {
        Code = "VMC-01", PurchasePrice = 165000, DepreciationYears = 10, AnnualMaintenance = 3500,
        FloorSpaceSqFt = 120, PowerDrawKw = 12, OperatorsPerMachine = 1, MaxSpindleRpm = 5000, ToolChangeSeconds = 6,
    };

    private static Estimate Routing(int qty = 10) => new()
    {
        Quantity = qty,
        Operations =
        [
            new Operation
            {
                Sequence = 10, MachineCode = "VMC-01", Description = "Mill and drill", SetupMinutes = 30,
                ToolPasses =
                [
                    new ToolPass { Sequence = 1, ToolCode = "T-EM-500-3", OperationType = "Roughing", FeatureType = "Pocket floor", VolumeIn3 = 6m },
                    new ToolPass { Sequence = 2, ToolCode = "T-DR-201", OperationType = "Drilling", FeatureType = "Hole", HoleDepthIn = 0.5m, HoleCount = 4 },
                ],
            },
        ],
    };

    private static EstimatePrice Price(Estimate e, Part p) =>
        EstimatePricer.Price(e, p, new ShopRates(), [Vmc], DummyToolLibrary.Tools, DummyToolLibrary.CuttingData);

    [Fact]
    public void Prices_a_routing_per_tool_and_rolls_it_up()
    {
        var price = Price(Routing(), new Part { Material = Al, StockCostEach = 8m });
        Assert.True(price.Complete);
        var op = Assert.Single(price.Operations);
        Assert.Equal(72.20m, op.RatePerHour);
        Assert.Equal(84.70m, op.SetupRatePerHour);            // (10 + 2.76 + 55) * 1.25
        Assert.Equal(42.35m, op.SetupCost);                   // 0.5 h
        // Roughing: 6 in3 / 3 in3/min = 2.00 cut + 15% + 0.1 tool change = 2.40 min
        Assert.Equal(2.40m, op.ToolPasses[0].Minutes);
        Assert.True(op.ToolPasses[0].SpeedCapped);
        // Drilling at 5000 rpm cap: feed 20 ipm, 0.6 in * 4 = 0.12 cut + 0.02 + 0.1 = 0.24 min
        Assert.Equal(0.24m, op.ToolPasses[1].Minutes);
        Assert.Equal(2.64m, price.RunMinutesPerPart);
        Assert.Equal(3.18m, price.RunCostPerPart);            // 2.64/60 * 72.20
        Assert.Equal(154.15m, price.TotalCost);               // 3.18*10 + 42.35 + 8*10
        Assert.Equal(184.98m, price.Price);                   // 20% markup
        Assert.Equal(18.50m, price.UnitPrice);
    }

    [Fact]
    public void Minimum_order_charge_applies_once_to_the_quote_total()
    {
        var one = Price(Routing(qty: 1), new Part { Material = Al });
        Assert.Equal(54.64m, one.Price);                      // (3.18 + 42.35) * 1.2, no minimum per component
        var small = QuoteTotals.Total([one, one], new ShopRates());
        Assert.Equal(new QuoteTotal(109.28m, 40.72m, 150m), small);
        var large = QuoteTotals.Total([Price(Routing(), new Part { Material = Al, StockCostEach = 8m })], new ShopRates());
        Assert.Equal(new QuoteTotal(184.98m, 0m, 184.98m), large);
        Assert.Equal(0m, QuoteTotals.Total([], new ShopRates()).Total);
    }

    [Fact]
    public void Calibration_factor_scales_a_tool_pass()
    {
        var e = Routing();
        e.Operations[0].ToolPasses[0].CalibrationFactor = 1.5m;
        var price = Price(e, new Part { Material = Al });
        Assert.Equal(3.60m, price.Operations[0].ToolPasses[0].Minutes);
    }

    [Fact]
    public void Missing_data_is_reported_not_guessed()
    {
        var e = Routing();
        e.Operations[0].MachineCode = "NOPE";
        e.Operations[0].ToolPasses[1].ToolCode = "T-MISSING";
        var price = Price(e, new Part { Material = "Unobtainium" });
        Assert.False(price.Complete);
        Assert.Contains(price.Warnings, w => w.Contains("machine 'NOPE'"));
        Assert.Contains(price.Warnings, w => w.Contains("no cutting data"));
        Assert.Contains(price.Warnings, w => w.Contains("not in the tool library"));
        Assert.All(price.Operations[0].ToolPasses, p => Assert.Equal(0m, p.Minutes));
    }

    [Fact]
    public void Empty_routing_is_incomplete_and_free()
    {
        var price = Price(new Estimate { Quantity = 5 }, new Part { Material = Al });
        Assert.False(price.Complete);
        Assert.Equal(0m, price.Price);
    }
}

public class StepReaderTests
{
    private const string Header = "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION((''),'2;1');\nENDSEC;\nDATA;\n";

    private static string Product(int n, string name) =>
        $"#{n}=PRODUCT('{name}','{name}','',(#1));\n#{n + 1}=PRODUCT_DEFINITION_FORMATION('','',#{n});\n#{n + 2}=PRODUCT_DEFINITION('design','',#{n + 1},#2);\n";

    [Fact]
    public void Reads_the_assembly_tree_with_instance_counts()
    {
        var step = Header
            + Product(10, "Fixture Assy") + Product(20, "Base Plate") + Product(30, "Bracket") + Product(40, "Sub Assy") + Product(50, "Pin; dowel")
            + "#100=NEXT_ASSEMBLY_USAGE_OCCURRENCE('1','','',#12,#22,$);\n"
            + "#101=NEXT_ASSEMBLY_USAGE_OCCURRENCE('2','','',#12,#32,$);\n"
            + "#102=NEXT_ASSEMBLY_USAGE_OCCURRENCE('3','','',#12,#32,$);\n"
            + "#103=NEXT_ASSEMBLY_USAGE_OCCURRENCE('4','','',#12,#42,$);\n"
            + "#104=NEXT_ASSEMBLY_USAGE_OCCURRENCE('5','','',#12,#42,$);\n"
            + "#105=NEXT_ASSEMBLY_USAGE_OCCURRENCE('6','','',#42,\n   #52,$);\n"
            + "#106=NEXT_ASSEMBLY_USAGE_OCCURRENCE('7','','',#42,#52,$);\n"
            + "ENDSEC;\nEND-ISO-10303-21;\n";
        var s = StepReader.Read(step);
        Assert.Equal(
            [new StepComponent("Base Plate", 1), new StepComponent("Bracket", 2), new StepComponent("Pin; dowel", 4)],
            s.Components);
    }

    [Fact]
    public void Single_part_lists_cylinder_diameters_in_inches()
    {
        var step = Header + Product(10, "Block")
            + "#60=CYLINDRICAL_SURFACE('',#61,3.175);\n#62=CYLINDRICAL_SURFACE('',#63,3.175);\n#64=CYLINDRICAL_SURFACE('',#65,12.7);\n"
            + "#70=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.));\nENDSEC;\nEND-ISO-10303-21;\n";
        var s = StepReader.Read(step);
        Assert.Equal([new StepComponent("Block", 1)], s.Components);
        Assert.Equal([new StepCylinder(0.25m, 2), new StepCylinder(1.0m, 1)], s.Cylinders);
        Assert.Equal("mm", s.LengthUnit);
    }

    [Fact]
    public void Rejects_files_that_are_not_step()
    {
        Assert.Throws<FormatException>(() => StepReader.Read("solid ascii stl"));
    }
}

public class PrintReaderTests
{
    [Fact]
    public void Parses_callouts_and_marks_them_unconfirmed()
    {
        var r = MfgEstimator.Core.Planning.LlmPrintReader.Parse(
            "{\"partNumber\":\"A-100\",\"material\":\"6061-T6\",\"callouts\":[{\"type\":\"Thread\",\"diameterIn\":0.25,\"count\":4,\"threadCallout\":\"1/4-20 UNC-2B\"}]}");
        Assert.Equal("A-100", r.PartNumber);
        var f = MfgEstimator.Core.Planning.LlmPrintReader.ToFeature(Assert.Single(r.Callouts));
        Assert.Equal("Print", f.Source);
        Assert.False(f.Confirmed);
        Assert.Equal(4, f.Count);
    }
}

public class LlmPlanDrafterTests
{
    private sealed class StubChat(string reply) : Microsoft.Extensions.AI.IChatClient
    {
        public string? LastUserMessage;
        public Task<Microsoft.Extensions.AI.ChatResponse> GetResponseAsync(IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastUserMessage = messages.Last().Text;
            return Task.FromResult(new Microsoft.Extensions.AI.ChatResponse(
                new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.Assistant, reply)));
        }
        public IAsyncEnumerable<Microsoft.Extensions.AI.ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task Any_chat_client_can_draft_and_the_draft_prices_in_code()
    {
        var chat = new StubChat("{\"operations\":[{\"setupNumber\":1,\"machineCode\":\"VMC-01\",\"description\":\"Drill\",\"setupMinutes\":20,"
            + "\"toolPasses\":[{\"toolCode\":\"T-DR-201\",\"operationType\":\"Drilling\",\"featureType\":\"Hole\",\"holeDepthIn\":0.5,\"holeCount\":4}]}],\"notes\":\"n\"}");
        var part = new Part { PartNumber = "P1", Material = "Aluminum 6061-T6", Features = [new Feature { Type = "Hole", DiameterIn = 0.201m, Count = 4 }] };
        var machine = new Machine { Code = "VMC-01" };
        var draft = await new MfgEstimator.Core.Planning.LlmPlanDrafter(chat, "Stub", "stub-1")
            .DraftAsync(new MfgEstimator.Core.Planning.PlanRequest(part, 5, [machine], DummyToolLibrary.Tools, []));

        Assert.Equal("Stub", draft.DraftedBy);
        Assert.Contains("\"partNumber\":\"P1\"", chat.LastUserMessage);
        Assert.Contains("T-DR-201", chat.LastUserMessage);
        var pass = Assert.Single(Assert.Single(draft.Operations).ToolPasses);
        Assert.Equal(4, pass.HoleCount);
    }
}
