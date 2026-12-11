using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Rates;
using MfgEstimator.Core.Timing;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Core.Pricing;

public record PricedToolPass(
    int Sequence, string ToolCode, string? ToolDescription, string OperationType, string FeatureType,
    decimal CutMinutes, decimal NonCutMinutes, decimal CalibrationFactor, decimal Minutes,
    decimal? Rpm, decimal? FeedIpm, bool SpeedCapped, string? Warning);

public record PricedOperation(
    int Sequence, int SetupNumber, string MachineCode, string Description,
    decimal RatePerHour, decimal SetupRatePerHour, decimal SetupMinutes, decimal SetupCost,
    decimal RunMinutesPerPart, decimal RunCostPerPart, List<PricedToolPass> ToolPasses);

public record EstimatePrice(
    int Quantity,
    List<PricedOperation> Operations,
    decimal RunMinutesPerPart,
    decimal SetupMinutes,
    decimal TotalHours,
    decimal RunCostPerPart,
    decimal SetupCost,
    decimal StockCostEach,
    decimal TotalCost,
    decimal MarkupFraction,
    decimal Price,
    decimal UnitPrice,
    bool Complete,
    List<string> Warnings);

public record QuoteTotal(decimal Subtotal, decimal MinimumAdjustment, decimal Total);

/// <summary>The minimum order charge applies once to the whole quote, not to each component.</summary>
public static class QuoteTotals
{
    public static QuoteTotal Total(IEnumerable<EstimatePrice> quotedPrices, ShopRates shop)
    {
        var prices = quotedPrices.ToList();
        decimal subtotal = prices.Sum(p => p.Price);
        decimal adjustment = prices.Count > 0 && subtotal < shop.MinimumOrderCharge ? shop.MinimumOrderCharge - subtotal : 0m;
        return new QuoteTotal(subtotal, adjustment, subtotal + adjustment);
    }
}

/// <summary>
/// Turns a routing into time and money. Every number comes from shop rates, machine rates and
/// the tool library; nothing here asks a model.
/// </summary>
public static class EstimatePricer
{
    public static EstimatePrice Price(
        Estimate estimate, Part part, ShopRates shop,
        IReadOnlyCollection<Machine> machines, IReadOnlyCollection<Tool> tools, IReadOnlyCollection<CuttingData> cuttingData)
    {
        var warnings = new List<string>();
        int qty = Math.Max(estimate.Quantity, 1);
        var machineByCode = machines.ToDictionary(m => m.Code, StringComparer.OrdinalIgnoreCase);
        var toolByCode = tools.ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);
        string material = part.Material ?? "";
        if (material.Length == 0 && estimate.Operations.Any(o => o.ToolPasses.Count > 0))
            warnings.Add("The part has no material, so no cutting data can be matched.");

        var ops = new List<PricedOperation>();
        foreach (var op in estimate.Operations.OrderBy(o => o.Sequence))
        {
            machineByCode.TryGetValue(op.MachineCode, out var machine);
            decimal rate = 0m, setupRate = 0m;
            if (machine is null)
            {
                warnings.Add($"Op {op.Sequence}: machine '{op.MachineCode}' is not in the machine list.");
            }
            else
            {
                var r = MachineRateCalculator.Calculate(machine, shop);
                rate = r.RateUsed;
                // Setup: the machine sits idle with a setup machinist on it instead of an operator.
                setupRate = r.Override ?? Round((r.Ownership + r.FloorAndPower + shop.SetupRatePerHour) * (1 + shop.OverheadFraction));
            }

            var passes = new List<PricedToolPass>();
            foreach (var pass in op.ToolPasses.OrderBy(p => p.Sequence))
                passes.Add(PricePass(op, pass, machine, material, toolByCode, cuttingData, warnings));

            decimal runMinutes = passes.Sum(p => p.Minutes);
            ops.Add(new PricedOperation(
                op.Sequence, op.SetupNumber, op.MachineCode, op.Description, rate, setupRate,
                op.SetupMinutes, Round(op.SetupMinutes / 60m * setupRate),
                Round(runMinutes), Round(runMinutes / 60m * rate), passes));
        }

        if (ops.Count == 0) warnings.Add("The routing has no operations yet.");

        decimal runMin = ops.Sum(o => o.RunMinutesPerPart);
        decimal setupMin = ops.Sum(o => o.SetupMinutes);
        decimal runCostEach = ops.Sum(o => o.RunCostPerPart);
        decimal setupCost = ops.Sum(o => o.SetupCost);
        decimal total = Round(runCostEach * qty + setupCost + part.StockCostEach * qty);
        decimal price = Round(total * (1 + shop.DefaultMarkupFraction));

        return new EstimatePrice(
            qty, ops, Round(runMin), Round(setupMin), Round((runMin * qty + setupMin) / 60m),
            Round(runCostEach), Round(setupCost), part.StockCostEach, total,
            shop.DefaultMarkupFraction, price, Round(price / qty),
            Complete: warnings.Count == 0, warnings);
    }

    private static PricedToolPass PricePass(
        Operation op, ToolPass pass, Machine? machine, string material,
        Dictionary<string, Tool> toolByCode, IReadOnlyCollection<CuttingData> cuttingData, List<string> warnings)
    {
        string where = $"Op {op.Sequence}, tool {pass.ToolCode}";
        PricedToolPass Unpriced(string warning, Tool? t = null)
        {
            warnings.Add($"{where}: {warning}");
            return new PricedToolPass(pass.Sequence, pass.ToolCode, t?.Description, pass.OperationType, pass.FeatureType,
                0m, 0m, pass.CalibrationFactor, 0m, null, null, false, warning);
        }

        if (!toolByCode.TryGetValue(pass.ToolCode, out var tool)) return Unpriced("tool is not in the tool library.");
        var data = CuttingDataSelector.Select(cuttingData, pass.ToolCode, material, pass.OperationType, pass.FeatureType);
        if (data is null)
            return Unpriced($"no cutting data for {pass.OperationType} of '{pass.FeatureType}' in {(material.Length == 0 ? "an unset material" : material)}.", tool);

        try
        {
            var t = ToolPassTimeCalculator.Calculate(pass, tool, data, machine);
            decimal factor = pass.CalibrationFactor > 0 ? pass.CalibrationFactor : 1m;
            return new PricedToolPass(pass.Sequence, pass.ToolCode, tool.Description, pass.OperationType, pass.FeatureType,
                t.CutMinutes, t.NonCutMinutes, factor, Round(t.TotalMinutes * factor),
                Math.Round(t.Parameters.Rpm), Math.Round(t.Parameters.FeedIpm, 1),
                t.Parameters.RpmCapped || t.Parameters.FeedCapped, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return Unpriced(ex.Message, tool);
        }
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
