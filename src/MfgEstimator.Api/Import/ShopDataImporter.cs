using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Api.Import;

public record ImportResult(bool ShopRatesUpdated, int MachinesAdded, int MachinesUpdated,
    int ToolsAdded, int ToolsUpdated, int CuttingRowsAdded, int CuttingRowsUpdated, List<string> Warnings);

/// <summary>
/// Reads shop-data-template.xlsx (sheets: Shop Rates, Machines, Machine Rates, Tools, Cutting Data)
/// and upserts by machine code, tool code, and tool + material + operation + feature type.
/// Columns are read by position, matching the template.
/// </summary>
public class ShopDataImporter(AppDbContext db)
{
    public async Task<ImportResult> ImportAsync(Stream xlsx, bool includeToolLibrary, CancellationToken ct = default)
    {
        using var wb = new XLWorkbook(xlsx);
        var warnings = new List<string>();
        bool rates = await ImportShopRates(wb, warnings, ct);
        var (ma, mu) = await ImportMachines(wb, warnings, ct);
        int ta = 0, tu = 0, ca = 0, cu = 0;
        if (includeToolLibrary)
        {
            (ta, tu) = await ImportTools(wb, warnings, ct);
            (ca, cu) = await ImportCuttingData(wb, warnings, ct);
        }
        await db.SaveChangesAsync(ct);
        return new ImportResult(rates, ma, mu, ta, tu, ca, cu, warnings);
    }

    private async Task<bool> ImportShopRates(XLWorkbook wb, List<string> warnings, CancellationToken ct)
    {
        if (!wb.TryGetWorksheet("Shop Rates", out var ws)) { warnings.Add("Sheet 'Shop Rates' not found."); return false; }
        var s = await db.ShopRates.FirstOrDefaultAsync(ct);
        if (s is null) { s = new ShopRates(); db.ShopRates.Add(s); }

        var setters = new Dictionary<string, Action<decimal>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Operator labor rate"] = v => s.OperatorRatePerHour = v,
            ["Setup / machinist rate"] = v => s.SetupRatePerHour = v,
            ["Programming rate"] = v => s.ProgrammingRatePerHour = v,
            ["Inspection rate"] = v => s.InspectionRatePerHour = v,
            ["Shop overhead"] = v => s.OverheadFraction = v,
            ["Default markup"] = v => s.DefaultMarkupFraction = v,
            ["Electricity cost"] = v => s.ElectricityCostPerKwh = v,
            ["Floor space cost"] = v => s.FloorSpaceCostPerSqFtYear = v,
            ["Standard shift hours per year"] = v => s.ShiftHoursPerYear = v,
            ["Minimum order charge"] = v => s.MinimumOrderCharge = v,
            ["Default tolerance (unspecified)"] = v => s.DefaultToleranceIn = v,
        };
        foreach (var row in ws.RowsUsed().Where(r => r.RowNumber() >= 4))
        {
            var label = Str(row, 1);
            if (label is null || !setters.TryGetValue(label, out var set)) continue;
            var v = Dec(row, 2);
            if (v is null) warnings.Add($"Shop Rates: '{label}' has no number; kept the current value.");
            else set(v.Value);
        }
        return true;
    }

    private async Task<(int added, int updated)> ImportMachines(XLWorkbook wb, List<string> warnings, CancellationToken ct)
    {
        if (!wb.TryGetWorksheet("Machines", out var ws)) { warnings.Add("Sheet 'Machines' not found."); return (0, 0); }
        wb.TryGetWorksheet("Machine Rates", out var rateSheet);
        var existing = await db.Machines.ToDictionaryAsync(m => m.Code, StringComparer.OrdinalIgnoreCase, ct);
        int added = 0, updated = 0;

        foreach (var row in ws.RowsUsed().Where(r => r.RowNumber() >= 2))
        {
            var code = Str(row, 1);
            if (code is null) continue;
            var notes = Str(row, 32);
            if (notes?.StartsWith("Example row", StringComparison.OrdinalIgnoreCase) == true) continue;

            if (!existing.TryGetValue(code, out var m))
            {
                m = new Machine { Code = code };
                db.Machines.Add(m);
                existing[code] = m;
                added++;
            }
            else updated++;

            m.Name = Str(row, 2) ?? code;
            m.Make = Str(row, 3); m.Model = Str(row, 4);
            m.Type = Str(row, 5) ?? "Other";
            m.Axes = (int)(Dec(row, 6) ?? 3);
            m.Control = Str(row, 7);
            m.XTravelIn = Dec(row, 8); m.YTravelIn = Dec(row, 9); m.ZTravelIn = Dec(row, 10);
            m.MaxPartWeightLb = Dec(row, 11); m.MaxSwingDiaIn = Dec(row, 12); m.MaxBarDiaIn = Dec(row, 13);
            m.MaxSpindleRpm = (int?)Dec(row, 14); m.SpindlePowerHp = Dec(row, 15); m.SpindleTaper = Str(row, 16);
            m.MaxCuttingFeedIpm = Dec(row, 17); m.RapidIpm = Dec(row, 18);
            m.ToolCapacity = (int?)Dec(row, 19); m.ToolChangeSeconds = Dec(row, 20);
            m.Pallets = (int)(Dec(row, 21) ?? 0);
            m.Probing = Yes(row, 22); m.ThroughSpindleCoolant = Yes(row, 23);
            m.PurchasePrice = Dec(row, 24); m.DepreciationYears = Dec(row, 25); m.AnnualMaintenance = Dec(row, 26);
            m.FloorSpaceSqFt = Dec(row, 27); m.PowerDrawKw = Dec(row, 28);
            m.OperatorsPerMachine = Dec(row, 29) ?? 1m;
            m.UnattendedCapable = Yes(row, 30);
            m.Active = Str(row, 31) is null || Yes(row, 31);
            m.Notes = notes;
            // Machine Rates is row-aligned with Machines; column G is the optional override.
            m.OverrideRatePerHour = rateSheet is null ? null : Dec(rateSheet.Row(row.RowNumber()), 7);
        }
        return (added, updated);
    }

    private async Task<(int added, int updated)> ImportTools(XLWorkbook wb, List<string> warnings, CancellationToken ct)
    {
        if (!wb.TryGetWorksheet("Tools", out var ws)) { warnings.Add("Sheet 'Tools' not found."); return (0, 0); }
        var existing = await db.Tools.ToDictionaryAsync(t => t.Code, StringComparer.OrdinalIgnoreCase, ct);
        int added = 0, updated = 0;
        foreach (var row in ws.RowsUsed().Where(r => r.RowNumber() >= 2))
        {
            var code = Str(row, 1);
            if (code is null) continue;
            var dia = Dec(row, 4);
            if (dia is null or <= 0) { warnings.Add($"Tools: '{code}' has no diameter; skipped."); continue; }
            if (!existing.TryGetValue(code, out var t))
            {
                t = new Tool { Code = code };
                db.Tools.Add(t);
                existing[code] = t;
                added++;
            }
            else updated++;
            t.Description = Str(row, 2) ?? code; t.Type = Str(row, 3) ?? "Other";
            t.DiameterIn = dia.Value; t.Flutes = (int)(Dec(row, 5) ?? 0); t.CornerRadiusIn = Dec(row, 6) ?? 0m;
            t.FluteLengthIn = Dec(row, 7); t.StickoutIn = Dec(row, 8);
            t.ToolMaterial = Str(row, 9); t.Coating = Str(row, 10); t.Holder = Str(row, 11);
            t.Vendor = Str(row, 12); t.VendorPartNumber = Str(row, 13);
            t.Cost = Dec(row, 14); t.ExpectedLifeMinutes = Dec(row, 15);
        }
        return (added, updated);
    }

    private async Task<(int added, int updated)> ImportCuttingData(XLWorkbook wb, List<string> warnings, CancellationToken ct)
    {
        if (!wb.TryGetWorksheet("Cutting Data", out var ws)) { warnings.Add("Sheet 'Cutting Data' not found."); return (0, 0); }
        static string Key(string tool, string mat, string op, string feat) => $"{tool}|{mat}|{op}|{feat}".ToUpperInvariant();
        var existing = (await db.CuttingData.ToListAsync(ct))
            .ToDictionary(c => Key(c.ToolCode, c.Material, c.Operation, c.FeatureType));
        var toolCodes = (await db.Tools.Select(t => t.Code).ToListAsync(ct))
            .Concat(db.Tools.Local.Select(t => t.Code)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0, updated = 0;
        foreach (var row in ws.RowsUsed().Where(r => r.RowNumber() >= 2))
        {
            var tool = Str(row, 1);
            if (tool is null) continue;
            int n = row.RowNumber();
            var material = Str(row, 2); var op = Str(row, 3);
            var sfm = Dec(row, 6); var chip = Dec(row, 7);
            if (material is null || op is null || sfm is null or <= 0 || chip is null or <= 0)
            {
                warnings.Add($"Cutting Data row {n}: needs material, operation, SFM and chip load; skipped.");
                continue;
            }
            if (!toolCodes.Contains(tool)) { warnings.Add($"Cutting Data row {n}: tool '{tool}' is not in Tools; skipped."); continue; }
            var feature = Str(row, 4) ?? CuttingData.AnyFeature;
            var key = Key(tool, material, op, feature);
            if (!existing.TryGetValue(key, out var c))
            {
                c = new CuttingData { ToolCode = tool, Material = material, Operation = op, FeatureType = feature };
                db.CuttingData.Add(c);
                existing[key] = c;
                added++;
            }
            else updated++;
            c.Strategy = Str(row, 5); c.Sfm = sfm.Value; c.ChipLoadIn = chip.Value;
            c.AxialDocIn = Dec(row, 8); c.RadialWocIn = Dec(row, 9); c.Notes = Str(row, 15);
        }
        return (added, updated);
    }

    private static string? Str(IXLRow row, int col)
    {
        var s = row.Cell(col).GetFormattedString().Trim();
        return s.Length == 0 ? null : s;
    }

    private static decimal? Dec(IXLRow row, int col)
    {
        var cell = row.Cell(col);
        if (cell.IsEmpty()) return null;
        if (cell.TryGetValue<decimal>(out var d)) return d;
        return null;
    }

    private static bool Yes(IXLRow row, int col) =>
        string.Equals(Str(row, col), "Yes", StringComparison.OrdinalIgnoreCase);
}
