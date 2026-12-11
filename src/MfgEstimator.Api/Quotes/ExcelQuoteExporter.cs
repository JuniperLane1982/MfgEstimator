using ClosedXML.Excel;

namespace MfgEstimator.Api.Quotes;

/// <summary>Internal workbook: the quote plus the full cost and time breakdown by component, operation and tool.</summary>
public class ExcelQuoteExporter : IQuoteExporter
{
    private static readonly XLColor Carbon = XLColor.FromHtml("#545759");
    private const string Money = "$#,##0.00";

    public string Format => "xlsx";
    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public string FileExtension => ".xlsx";

    public byte[] Export(Quote q)
    {
        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Arial";
        wb.Style.Font.FontSize = 10;

        var s = wb.AddWorksheet("Quote");
        s.Cell("A1").Value = $"Quote {q.Number}{(q.AllApproved ? "" : " (DRAFT: not all estimates approved)")}";
        s.Cell("A1").Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(XLColor.FromHtml("#FF6A00"));
        (string, XLCellValue)[] meta =
        [
            ("Job", q.Job.Name), ("Customer", q.Job.Customer ?? ""), ("Quantity", q.Job.Quantity),
            ("Date (UTC)", q.IssuedUtc.Date), ("Valid days", q.ValidDays), ("Controlled data", q.Job.ControlledData ? "Yes" : "No"),
        ];
        for (int i = 0; i < meta.Length; i++)
        {
            s.Cell(3 + i, 1).Value = meta[i].Item1;
            s.Cell(3 + i, 1).Style.Font.SetBold();
            s.Cell(3 + i, 2).Value = meta[i].Item2;
        }
        s.Cell(6, 2).Style.DateFormat.Format = "yyyy-mm-dd";

        int row = 11;
        Header(s, row, "Component", "Status", "Sourcing", "Qty per assy", "Order qty", "Estimate version", "Approved",
            "Run min per part", "Setup min", "Total hours", "Run cost per part", "Setup cost", "Stock cost each",
            "Total cost", "Markup", "Unit price", "Price", "Not quoted reason");
        int first = row + 1;
        foreach (var l in q.Lines)
        {
            row++;
            var p = l.Quoted ? l.Price : null;
            s.Cell(row, 1).Value = l.Component.Part.PartNumber;
            s.Cell(row, 2).Value = l.Quoted ? "Quoted" : "Not quoted";
            s.Cell(row, 3).Value = l.Component.Sourcing.ToString();
            s.Cell(row, 4).Value = l.Component.QuantityPerAssembly;
            s.Cell(row, 5).Value = l.Component.QuantityPerAssembly * q.Job.Quantity;
            if (p is not null)
            {
                s.Cell(row, 6).Value = l.Estimate!.Version;
                s.Cell(row, 7).Value = l.Estimate.Approved ? "Yes" : "No";
                s.Cell(row, 8).Value = p.RunMinutesPerPart;
                s.Cell(row, 9).Value = p.SetupMinutes;
                s.Cell(row, 10).Value = p.TotalHours;
                s.Cell(row, 11).Value = p.RunCostPerPart;
                s.Cell(row, 12).Value = p.SetupCost;
                s.Cell(row, 13).Value = p.StockCostEach;
                s.Cell(row, 14).Value = p.TotalCost;
                s.Cell(row, 15).Value = p.MarkupFraction;
                s.Cell(row, 16).Value = p.UnitPrice;
                s.Cell(row, 17).Value = p.Price;
            }
            else s.Cell(row, 18).Value = l.NotQuotedReason;
        }
        if (q.Totals.MinimumAdjustment > 0)
        {
            row++;
            s.Cell(row, 1).Value = "Minimum order charge adjustment";
            s.Cell(row, 17).Value = q.Totals.MinimumAdjustment;
        }
        int totalRow = row + 1;
        s.Cell(totalRow, 1).Value = "Total";
        foreach (int col in new[] { 10, 14, 17 })
            s.Cell(totalRow, col).FormulaA1 = $"SUM({s.Cell(first, col).Address}:{s.Cell(row, col).Address})";
        s.Row(totalRow).Style.Font.SetBold();
        s.Range(first, 11, totalRow, 14).Style.NumberFormat.Format = Money;
        s.Range(first, 16, totalRow, 17).Style.NumberFormat.Format = Money;
        s.Range(first, 15, row, 15).Style.NumberFormat.Format = "0%";
        s.Range(first, 8, totalRow, 10).Style.NumberFormat.Format = "0.00";
        s.Columns().AdjustToContents();
        s.SheetView.FreezeRows(11);

        var o = wb.AddWorksheet("Operations");
        Header(o, 1, "Component", "Op", "Setup", "Machine", "Description", "Machine rate ($/hr)", "Setup rate ($/hr)",
            "Setup min", "Setup cost", "Run min per part", "Run cost per part");
        var t = wb.AddWorksheet("Tool passes");
        Header(t, 1, "Component", "Op", "Machine", "Pass", "Tool", "Tool description", "Operation", "Feature type",
            "RPM", "Feed (in/min)", "Speed capped", "Cut min", "Non-cut min", "Calibration factor", "Min per part", "Order qty", "Total min");
        int orow = 1, trow = 1;
        foreach (var l in q.QuotedLines)
        {
            string name = l.Component.Part.PartNumber;
            foreach (var op in l.Price!.Operations)
            {
                orow++;
                o.Cell(orow, 1).Value = name; o.Cell(orow, 2).Value = op.Sequence; o.Cell(orow, 3).Value = op.SetupNumber;
                o.Cell(orow, 4).Value = op.MachineCode; o.Cell(orow, 5).Value = op.Description;
                o.Cell(orow, 6).Value = op.RatePerHour; o.Cell(orow, 7).Value = op.SetupRatePerHour;
                o.Cell(orow, 8).Value = op.SetupMinutes; o.Cell(orow, 9).Value = op.SetupCost;
                o.Cell(orow, 10).Value = op.RunMinutesPerPart; o.Cell(orow, 11).Value = op.RunCostPerPart;
                foreach (var p in op.ToolPasses)
                {
                    trow++;
                    t.Cell(trow, 1).Value = name; t.Cell(trow, 2).Value = op.Sequence; t.Cell(trow, 3).Value = op.MachineCode;
                    t.Cell(trow, 4).Value = p.Sequence; t.Cell(trow, 5).Value = p.ToolCode; t.Cell(trow, 6).Value = p.ToolDescription ?? "";
                    t.Cell(trow, 7).Value = p.OperationType; t.Cell(trow, 8).Value = p.FeatureType;
                    if (p.Rpm is not null) t.Cell(trow, 9).Value = p.Rpm.Value;
                    if (p.FeedIpm is not null) t.Cell(trow, 10).Value = p.FeedIpm.Value;
                    t.Cell(trow, 11).Value = p.SpeedCapped ? "Yes" : "No";
                    t.Cell(trow, 12).Value = p.CutMinutes; t.Cell(trow, 13).Value = p.NonCutMinutes;
                    t.Cell(trow, 14).Value = p.CalibrationFactor; t.Cell(trow, 15).Value = p.Minutes;
                    t.Cell(trow, 16).Value = l.Price.Quantity;
                    t.Cell(trow, 17).FormulaA1 = $"O{trow}*P{trow}";
                }
            }
        }
        if (orow > 1)
        {
            o.Range(2, 6, orow, 7).Style.NumberFormat.Format = Money;
            o.Range(2, 9, orow, 9).Style.NumberFormat.Format = Money;
            o.Range(2, 11, orow, 11).Style.NumberFormat.Format = Money;
            o.Range(2, 10, orow, 10).Style.NumberFormat.Format = "0.00";
        }
        if (trow > 1)
        {
            t.Range(2, 12, trow, 15).Style.NumberFormat.Format = "0.00";
            t.Range(2, 17, trow, 17).Style.NumberFormat.Format = "0.00";
            t.Range(2, 9, trow, 9).Style.NumberFormat.Format = "#,##0";
        }
        foreach (var ws in new[] { o, t }) { ws.Columns().AdjustToContents(); ws.SheetView.FreezeRows(1); }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Header(IXLWorksheet ws, int row, params string[] titles)
    {
        for (int i = 0; i < titles.Length; i++) ws.Cell(row, i + 1).Value = titles[i];
        var range = ws.Range(row, 1, row, titles.Length);
        range.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Carbon);
    }
}
