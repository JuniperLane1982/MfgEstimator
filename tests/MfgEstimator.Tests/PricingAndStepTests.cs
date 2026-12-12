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

public class PrintModelMatcherTests
{
    private static Feature ModelHole(decimal dia, int count = 1, decimal? depth = null) =>
        new() { Type = "Hole", DiameterIn = dia, Count = count, DepthIn = depth, Source = "Model", ReviewFlag = "from model" };
    private static MfgEstimator.Core.Planning.PrintCallout Callout(string type, decimal? dia = null, int count = 1, decimal? depth = null,
        string? tol = null, string? thread = null, string? gdt = null) => new(type, dia, depth, count, tol, gdt, thread, null);

    [Theory]
    [InlineData("1/4-20 UNC-2B", 0.25, 0.05)]
    [InlineData("#10-32 UNF", 0.19, 0.03125)]
    [InlineData("10-32", 0.19, 0.03125)]
    [InlineData(".250-28 UNF", 0.25, 0.0357)]
    [InlineData("1-8 UNC", 1.0, 0.125)]
    [InlineData("1 1/4-7", 1.25, 0.1429)]
    [InlineData("M6x1.0 6H", 0.2362, 0.0394)]
    [InlineData("M8", 0.315, 0.0492)]
    public void Thread_callouts_parse(string callout, double major, double pitch)
    {
        var t = MfgEstimator.Core.Planning.PrintModelMatcher.ParseThread(callout)!;
        Assert.Equal(major, (double)t.MajorIn, 3);
        Assert.Equal(pitch, (double)t.PitchIn, 3);
    }

    [Fact]
    public void Unreadable_thread_callout_is_not_a_thread_size() =>
        Assert.Null(MfgEstimator.Core.Planning.PrintModelMatcher.ParseThread("SEE NOTE 3"));

    [Fact]
    public void Print_fills_in_model_holes_and_flags_what_does_not_pair_up()
    {
        var features = new List<Feature>
        {
            ModelHole(0.201m, 4),             // tap drill for 1/4-20
            ModelHole(0.5005m, 1, 0.75m),     // reamed bore
            ModelHole(0.375m, 2),             // not on the print
            new() { Type = "Hole", DiameterIn = 0.3m, Source = "Print", Confirmed = false },   // left over from an earlier read
        };
        var summary = MfgEstimator.Core.Planning.PrintModelMatcher.Merge(features,
        [
            Callout("Bore", 0.5m, tol: "+0.001/-0.000", gdt: "position 0.002 A B"),
            Callout("Thread", count: 4, depth: 0.5m, thread: "1/4-20 UNC-2B"),
            Callout("Hole", 0.125m, count: 2),
            Callout("Face", tol: "flatness 0.002"),
        ]);

        Assert.Equal(new MfgEstimator.Core.Planning.MatchSummary(2, 0, 1, 1, 2), summary);
        Assert.Equal(5, features.Count);
        var tapped = features[0];
        Assert.Equal(("Thread", "1/4-20 UNC-2B", "Both", 0.201m, 0.5m), (tapped.Type, tapped.ThreadCallout, tapped.Source, tapped.DiameterIn, tapped.DepthIn));
        var bore = features[1];
        Assert.Equal(("Bore", "+0.001/-0.000", "position 0.002 A B", 0.5005m), (bore.Type, bore.Tolerance, bore.GdtCallout, bore.DiameterIn));
        Assert.StartsWith("Matched", bore.ReviewFlag);
        Assert.Equal(MfgEstimator.Core.Planning.PrintModelMatcher.ModelOnlyFlag, features[2].ReviewFlag);
        Assert.Equal(MfgEstimator.Core.Planning.PrintModelMatcher.PrintOnlyFlag, features.Single(f => f.DiameterIn == 0.125m).ReviewFlag);
        Assert.Equal("Print", features.Single(f => f.Type == "Face").Source);
    }

    [Fact]
    public void Disagreements_are_flagged_not_resolved_silently()
    {
        var features = new List<Feature> { ModelHole(0.253m, 2, 1.0m) };
        var summary = MfgEstimator.Core.Planning.PrintModelMatcher.Merge(features, [Callout("Hole", 0.25m, count: 4, depth: 0.5m)]);
        Assert.Equal(1, summary.Conflicts);
        var f = Assert.Single(features);
        Assert.Equal((0.253m, 1.0m, 4), (f.DiameterIn, f.DepthIn, f.Count));   // geometry stays with the model, count from the print
        Assert.Contains("diameter is 0.25 on the print and 0.253 in the model", f.ReviewFlag);
        Assert.Contains("depth is 0.50 on the print", f.ReviewFlag!.Replace("0.5 ", "0.50 "));
        Assert.Contains("calls out 4", f.ReviewFlag);
    }

    [Fact]
    public void Print_only_part_keeps_the_plain_print_flag_and_rereading_does_not_duplicate()
    {
        var features = new List<Feature>();
        var callouts = new[] { Callout("Hole", 0.25m, count: 2) };
        MfgEstimator.Core.Planning.PrintModelMatcher.Merge(features, callouts);
        MfgEstimator.Core.Planning.PrintModelMatcher.Merge(features, callouts);
        Assert.Equal("Read from print by AI: confirm", Assert.Single(features).ReviewFlag);
    }
}

public class PartChatTests
{
    private sealed class FakeChat(string reply) : Microsoft.Extensions.AI.IChatClient
    {
        public List<Microsoft.Extensions.AI.ChatMessage> Seen = [];
        public Task<Microsoft.Extensions.AI.ChatResponse> GetResponseAsync(IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Seen = messages.ToList();
            return Task.FromResult(new Microsoft.Extensions.AI.ChatResponse(new Microsoft.Extensions.AI.ChatMessage(Microsoft.Extensions.AI.ChatRole.Assistant, reply)));
        }
        public IAsyncEnumerable<Microsoft.Extensions.AI.ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages,
            Microsoft.Extensions.AI.ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private static MfgEstimator.Core.Chat.PartChatInput Input(bool withRouting)
    {
        var tools = DummyToolLibrary.Tools; var cutting = DummyToolLibrary.CuttingData;
        var shop = new ShopRates();
        var machines = new List<Machine> { new() { Code = "VMC-01", Name = "Mill", MaxSpindleRpm = 12000, OverrideRatePerHour = 95m }, new() { Code = "OLD-01", Active = false } };
        var part = new Part { PartNumber = "BRKT-7", Material = cutting[0].Material, StockCostEach = 8m,
            Features = [new Feature { Type = "Thread", DiameterIn = 0.201m, Count = 4, ThreadCallout = "1/4-20 UNC-2B", Source = "Both" }] };
        var component = new Component { Part = part, QuantityPerAssembly = 2 };
        var job = new Assembly { Name = "Fixture", Customer = "Acme", Quantity = 5 };
        Estimate? e = null; EstimatePrice? price = null;
        if (withRouting)
        {
            var c = cutting.First(x => x.Material == part.Material && x.Operation == "Roughing");
            e = new Estimate { Quantity = 10, Operations = [new Operation { Sequence = 1, MachineCode = "VMC-01", Description = "Op 10", SetupMinutes = 30,
                ToolPasses = [new ToolPass { Sequence = 1, ToolCode = c.ToolCode, OperationType = "Roughing", FeatureType = c.FeatureType, VolumeIn3 = 2m }] }] };
            price = EstimatePricer.Price(e, part, shop, machines, tools, cutting);
        }
        return new(job, component, e, price, shop, machines, tools, cutting);
    }

    [Fact]
    public void Context_carries_the_part_routing_rates_and_only_this_materials_cutting_data()
    {
        var input = Input(withRouting: true);
        using var doc = System.Text.Json.JsonDocument.Parse(MfgEstimator.Core.Chat.PartChat.BuildContext(input));
        var root = doc.RootElement;
        Assert.Equal(10, root.GetProperty("component").GetProperty("orderQuantity").GetInt32());
        Assert.Equal("1/4-20 UNC-2B", root.GetProperty("features")[0].GetProperty("threadCallout").GetString());
        var op = root.GetProperty("routing").GetProperty("operations")[0];
        Assert.Equal(95m, op.GetProperty("machineRatePerHour").GetDecimal());
        Assert.True(op.GetProperty("toolPasses")[0].GetProperty("minutesPerPart").GetDecimal() > 0);
        Assert.Equal(input.Price!.Price, root.GetProperty("routing").GetProperty("totals").GetProperty("price").GetDecimal());
        Assert.Equal("VMC-01", Assert.Single(root.GetProperty("machines").EnumerateArray()).GetProperty("code").GetString());   // inactive machine left out
        Assert.True(root.GetProperty("cuttingDataForThisMaterial").GetArrayLength() > 0);
        Assert.All(input.CuttingData.Where(c => c.Material != input.Component.Part.Material).Select(c => c.Material).Distinct(),
            m => Assert.DoesNotContain(m, root.GetRawText()));
    }

    [Fact]
    public void Context_says_when_there_is_no_routing()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(MfgEstimator.Core.Chat.PartChat.BuildContext(Input(withRouting: false)));
        Assert.False(doc.RootElement.TryGetProperty("routing", out _));
        Assert.StartsWith("No routing", doc.RootElement.GetProperty("routingStatus").GetString());
    }

    [Fact]
    public async Task Ask_sends_rules_context_recent_history_then_the_question()
    {
        var fake = new FakeChat("  Use the 1/2 in end mill.  ");
        var history = Enumerable.Range(1, 30).Select(n => new MfgEstimator.Core.Chat.PartChatMessage
            { Id = n, Role = n % 2 == 1 ? "user" : "assistant", Text = $"turn {n}" }).ToList();
        var answer = await new MfgEstimator.Core.Chat.PartChat(fake).AskAsync(Input(true), history, "Which tool for the pocket?");

        Assert.Equal("Use the 1/2 in end mill.", answer);
        Assert.Equal(Microsoft.Extensions.AI.ChatRole.System, fake.Seen[0].Role);
        Assert.StartsWith("PART CONTEXT", fake.Seen[1].Text);
        Assert.Equal(3 + MfgEstimator.Core.Chat.PartChat.HistoryTurns + 1, fake.Seen.Count);
        Assert.Equal("turn 11", fake.Seen[3].Text);
        Assert.Equal(Microsoft.Extensions.AI.ChatRole.Assistant, fake.Seen[^2].Role);
        Assert.Equal("Which tool for the pocket?", fake.Seen[^1].Text);
    }

    [Fact]
    public async Task Empty_answer_is_an_error() =>
        await Assert.ThrowsAsync<FormatException>(() => new MfgEstimator.Core.Chat.PartChat(new FakeChat(" ")).AskAsync(Input(false), [], "Hi"));
}

public class CalibrationTests
{
    private static MfgEstimator.Core.Learning.Observation Obs(string tool, string op, decimal est, decimal act, string material = "Al", string feature = "Any") =>
        new(tool, material, op, feature, est, act);

    [Fact]
    public void Factor_is_the_median_ratio_of_the_most_specific_group_with_enough_samples()
    {
        var model = MfgEstimator.Core.Learning.CalibrationModel.Learn(
        [
            Obs("EM-500", "Roughing", 10m, 12m), Obs("EM-500", "Roughing", 10m, 13m), Obs("EM-500", "Roughing", 10m, 30m),   // one bad run
            Obs("EM-250", "Roughing", 4m, 4m),
            Obs("DR-201", "Drilling", 1m, 0.9m), Obs("DR-201", "Drilling", 1m, 0.8m),
        ]);
        Assert.Equal(1.3m, model.FactorFor("EM-500", "Al", "Roughing", "Any"));                       // median, not the 1.83 mean
        var fallback = model.Find("EM-250", "Al", "Roughing", "Pocket floor")!;                        // only 1 sample for this tool
        Assert.Equal((MfgEstimator.Core.Learning.CalibrationModel.MaterialOperation, 4, 1.25m), (fallback.Scope, fallback.Samples, fallback.Factor));
        Assert.Equal(1m, model.FactorFor("DR-201", "Al", "Drilling", "Any"));                          // 2 samples: not enough yet
        Assert.Equal(1.25m, model.FactorFor("EM-999", "Steel", "Roughing", "Any"));                    // falls back to the operation
        Assert.Equal(1m, model.FactorFor("EM-500", "Al", "Finishing", "Any"));                         // nothing known
    }

    [Fact]
    public void Wild_ratios_are_capped_and_bad_rows_ignored()
    {
        var model = MfgEstimator.Core.Learning.CalibrationModel.Learn(
            [Obs("T", "Reaming", 1m, 9m), Obs("T", "Reaming", 1m, 9m), Obs("T", "Reaming", 1m, 9m), Obs("T", "Reaming", 0m, 5m), Obs("T", "Reaming", 1m, 0m)]);
        var f = model.Find("T", "Al", "Reaming", "Any")!;
        Assert.Equal((MfgEstimator.Core.Learning.CalibrationModel.MaxFactor, 3), (f.Factor, f.Samples));
    }

    [Fact]
    public void Accuracy_reports_error_and_bias()
    {
        var s = MfgEstimator.Core.Learning.Accuracy.Summarize([(8m, 10m), (12m, 10m), (0m, 5m)]);
        Assert.Equal(new MfgEstimator.Core.Learning.AccuracySummary(2, 20m, 20m, 20m, 0m), s);
        Assert.Null(MfgEstimator.Core.Learning.Accuracy.Summarize([]).MeanAbsoluteErrorPercent);
    }
}

public class GeometryFeatureTests
{
    private static MfgEstimator.Core.Cad.PartGeometry Plate() => new("Base Plate", 1,
        BoundingBoxIn: [4m, 3m, 1m], VolumeIn3: 11.2168m, StockVolumeIn3: 12m, RemovedVolumeIn3: 0.7832m, MinInternalRadiusIn: 0.125m,
        Holes: [new(0.5m, 0.75m, false, 1, [0m, 0m, 1m]), new(0.201m, 1m, true, 4, [0m, 0m, 1m]), new(0.25m, 0.5m, false, 1, [-1m, 0m, 0m])],
        Floors: [new(0.4m, 1.1866m, 1, [0m, 0m, 1m])],
        AccessDirections: [[0m, 0m, 1m], [-1m, 0m, 0m]]);

    [Fact]
    public void Measured_geometry_becomes_unconfirmed_features_and_part_size()
    {
        var part = new Part();
        MfgEstimator.Core.Cad.GeometryFeatures.ApplyTo(part, Plate(), "Open CASCADE");
        Assert.Equal((4m, 3m, 1m, 0.7832m, 0.125m, "+Z, -X", "Open CASCADE"),
            (part.BoundingXIn, part.BoundingYIn, part.BoundingZIn, part.StockRemovalIn3, part.MinInternalRadiusIn, part.SetupDirections, part.GeometryEngine));

        var features = MfgEstimator.Core.Cad.GeometryFeatures.ToFeatures(Plate());
        Assert.Equal(4, features.Count);
        Assert.All(features, f => Assert.False(f.Confirmed));
        var through = features.Single(f => f.DiameterIn == 0.201m);
        Assert.Equal((4, 1m, true, "+Z"), (through.Count, through.DepthIn, through.Through, through.Direction));
        Assert.Contains("through hole from +Z", through.ReviewFlag);
        Assert.Contains("blind hole from -X", features.Single(f => f.DiameterIn == 0.25m).ReviewFlag);
        var floor = features.Single(f => f.Type == "Pocket floor");
        Assert.Equal((0.4m, 1.1866m, 0.4746m), (floor.DepthIn, floor.AreaIn2, floor.VolumeIn3));
    }

    [Fact]
    public void Direction_names_cover_axes_and_angles()
    {
        Assert.Equal("-Y", MfgEstimator.Core.Cad.GeometryFeatures.DirectionName([0m, -1m, 0m]));
        Assert.Equal("(0.71, 0, 0.71)", MfgEstimator.Core.Cad.GeometryFeatures.DirectionName([0.707m, 0m, 0.707m]));
        Assert.Equal("", MfgEstimator.Core.Cad.GeometryFeatures.DirectionName(null));
    }

    [Fact]
    public async Task Basic_engine_reports_cylinders_without_depth()
    {
        string path = Path.Combine(Path.GetTempPath(), $"basic-{Guid.NewGuid():N}.step");
        await File.WriteAllTextAsync(path, """
            ISO-10303-21;
            DATA;
            #60=CYLINDRICAL_SURFACE('',#61,2.5527);
            #62=CYLINDRICAL_SURFACE('',#63,2.5527);
            #70=(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.));
            ENDSEC;
            END-ISO-10303-21;
            """);
        try
        {
            var g = await new MfgEstimator.Core.Cad.BasicStepEngine().AnalyzeAsync(path);
            var hole = Assert.Single(Assert.Single(g.Parts).Holes!);
            Assert.Equal((0.201m, 2, (bool?)null, (decimal?)null), (hole.DiameterIn, hole.Count, hole.Through, hole.DepthIn));
            Assert.StartsWith("Cylindrical face", Assert.Single(MfgEstimator.Core.Cad.GeometryFeatures.ToFeatures(g.Parts[0])).ReviewFlag);
        }
        finally { File.Delete(path); }
    }
}

public class MoreGeometryTests
{
    [Theory]
    [InlineData(0.201, "1/4-20 UNC")]
    [InlineData(0.1969, "M6x1.0")]
    [InlineData(0.159, "#10-32 UNF")]
    public void Tap_drill_sizes_hint_at_threads(double dia, string thread) =>
        Assert.Contains(thread, MfgEstimator.Core.Cad.ThreadHints.ForTapDrill((decimal)dia));

    [Fact]
    public void Ordinary_hole_sizes_give_no_thread_hint() =>
        Assert.Empty(MfgEstimator.Core.Cad.ThreadHints.ForTapDrill(0.5m));

    [Fact]
    public void Countersinks_chamfers_and_tap_drill_holes_become_features()
    {
        var g = new MfgEstimator.Core.Cad.PartGeometry("Cover", 1, Shape: "Milled",
            Holes: [new(0.201m, 0.4m, true, 2, [0m, 0m, 1m])],
            Countersinks: [new(0.4m, 90m, 0.201m, 2, [0m, 0m, 1m])],
            Chamfers: [new(0.0296m, 0.0418m, 45m, 10m, 4)]);
        var f = MfgEstimator.Core.Cad.GeometryFeatures.ToFeatures(g);
        Assert.Contains("tap drill for 1/4-20 UNC", f[0].ReviewFlag);
        Assert.Equal("Hole", f[0].Type);                                  // a hint only; the type is not changed
        Assert.Equal(("Chamfer", 0.4m, 2, "+Z"), (f[1].Type, f[1].DiameterIn, f[1].Count, f[1].Direction));
        Assert.Contains("90 degree countersink to 0.4 dia on the 0.201 holes", f[1].ReviewFlag);
        Assert.Contains("0.03 x 45 degrees, 10 in of edge", f[2].ReviewFlag);
    }

    [Fact]
    public void Turned_part_gets_a_shape_and_its_diameters()
    {
        var g = new MfgEstimator.Core.Cad.PartGeometry("Shaft", 1, Shape: "Turned",
            Turned: new([0m, 0m, 1m], 1m, 3.5m, [new(1m, 2m), new(0.75m, 1m)]));
        var part = new Part();
        MfgEstimator.Core.Cad.GeometryFeatures.ApplyTo(part, g, "Open CASCADE");
        Assert.Equal("Turned: 1 dia x 3.5 long, about Z", part.ShapeClass);
        var f = MfgEstimator.Core.Cad.GeometryFeatures.ToFeatures(g);
        Assert.Equal([("Outside diameter", 1m, 2m), ("Outside diameter", 0.75m, 1m)], f.Select(x => (x.Type, x.DiameterIn!.Value, x.DepthIn!.Value)));
    }
}
