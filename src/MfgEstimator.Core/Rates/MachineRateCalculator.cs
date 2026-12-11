using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Rates;

public record MachineRate(
    string MachineCode,
    decimal Ownership,
    decimal FloorAndPower,
    decimal Labor,
    decimal Overhead,
    decimal Calculated,
    decimal? Override,
    decimal RateUsed,
    decimal? UnattendedRate);

/// <summary>
/// Builds a machine's hourly rate from ownership, floor space, power, labor and overhead.
/// Mirrors the "Machine Rates" sheet of the shop data workbook.
/// </summary>
public static class MachineRateCalculator
{
    public static MachineRate Calculate(Machine m, ShopRates s)
    {
        decimal hours = s.ShiftHoursPerYear > 0 ? s.ShiftHoursPerYear : 0m;
        decimal PerHour(decimal? annual) => hours > 0 && annual is > 0 ? annual.Value / hours : 0m;

        decimal depreciation = m.PurchasePrice is > 0 && m.DepreciationYears is > 0
            ? PerHour(m.PurchasePrice.Value / m.DepreciationYears.Value)
            : 0m;
        decimal ownership = depreciation + PerHour(m.AnnualMaintenance);
        decimal floorAndPower = PerHour((m.FloorSpaceSqFt ?? 0m) * s.FloorSpaceCostPerSqFtYear)
                                + (m.PowerDrawKw ?? 0m) * s.ElectricityCostPerKwh;
        decimal labor = s.OperatorRatePerHour * m.OperatorsPerMachine;
        decimal overhead = (ownership + floorAndPower + labor) * s.OverheadFraction;
        decimal calculated = ownership + floorAndPower + labor + overhead;
        decimal? unattended = m.UnattendedCapable
            ? Round((ownership + floorAndPower) * (1 + s.OverheadFraction))
            : null;

        return new MachineRate(
            m.Code, Round(ownership), Round(floorAndPower), Round(labor), Round(overhead),
            Round(calculated), m.OverrideRatePerHour,
            m.OverrideRatePerHour ?? Round(calculated), unattended);
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}
