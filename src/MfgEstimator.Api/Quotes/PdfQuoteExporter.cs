using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;

namespace MfgEstimator.Api.Quotes;

/// <summary>
/// Customer-facing quote. Shows prices only: no costs, rates, hours or routing.
/// </summary>
public class PdfQuoteExporter : IQuoteExporter
{
    private static readonly Color Orange = new(0xFF, 0x6A, 0x00);
    private static readonly Color Carbon = new(0x54, 0x57, 0x59);
    private static readonly Color Airframe = new(0xA3, 0xA9, 0xAC);
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private const string FontName = "Liberation Sans";

    static PdfQuoteExporter() => GlobalFontSettings.FontResolver ??= new EmbeddedFontResolver();

    public string Format => "pdf";
    public string ContentType => "application/pdf";
    public string FileExtension => ".pdf";

    public byte[] Export(Quote q)
    {
        var doc = new Document();
        doc.Info.Title = $"Quote {q.Number}";
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = FontName;
        normal.Font.Size = 10;
        normal.Font.Color = Carbon;

        var section = doc.AddSection();
        section.PageSetup.PageFormat = PageFormat.Letter;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromInch(0.75);
        section.PageSetup.TopMargin = Unit.FromInch(0.75);

        var title = section.AddParagraph(q.CompanyName ?? "Quotation");
        title.Format.Font.Size = 22;
        title.Format.Font.Bold = true;
        title.Format.Font.Color = Orange;
        if (q.CompanyName is not null)
        {
            var sub = section.AddParagraph("Quotation");
            sub.Format.Font.Size = 13;
            sub.Format.Font.Bold = true;
        }
        if (!q.AllApproved)
        {
            var draft = section.AddParagraph("DRAFT: not all estimates are approved");
            draft.Format.Font.Bold = true;
            draft.Format.SpaceBefore = 4;
        }

        var meta = section.AddTable();
        meta.Format.SpaceBefore = 2;
        meta.AddColumn(Unit.FromInch(1.4));
        meta.AddColumn(Unit.FromInch(5.6));
        void Meta(string label, string value)
        {
            var r = meta.AddRow();
            r.Cells[0].AddParagraph(label).Format.Font.Bold = true;
            r.Cells[1].AddParagraph(value);
        }
        section.AddParagraph().Format.SpaceAfter = 6;
        Meta("Quote number", q.Number);
        Meta("Date", q.IssuedUtc.ToString("MMMM d, yyyy", Us));
        Meta("Valid until", q.IssuedUtc.AddDays(q.ValidDays).ToString("MMMM d, yyyy", Us));
        if (q.Job.Customer is not null) Meta("Customer", q.Job.Customer);
        Meta("Job", q.Job.Name);
        Meta("Quantity", q.Job.Quantity.ToString(Us));
        section.LastTable!.Rows.Height = 15;

        section.AddParagraph().Format.SpaceAfter = 10;
        var table = section.AddTable();
        table.Borders.Color = Airframe;
        table.Borders.Width = 0.5;
        table.Rows.LeftIndent = 0;
        foreach (double w in new[] { 0.5, 3.1, 0.8, 1.2, 1.4 }) table.AddColumn(Unit.FromInch(w));
        var head = table.AddRow();
        head.HeadingFormat = true;
        head.Shading.Color = Carbon;
        head.Format.Font.Color = Colors.White;
        head.Format.Font.Bold = true;
        string[] headers = ["Item", "Part", "Qty", "Unit price", "Price"];
        for (int i = 0; i < headers.Length; i++)
        {
            head.Cells[i].AddParagraph(headers[i]);
            if (i >= 2) head.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }

        int item = 1;
        foreach (var line in q.QuotedLines)
        {
            var p = line.Price!;
            var r = table.AddRow();
            r.Cells[0].AddParagraph((item++).ToString(Us));
            var part = line.Component.Part;
            r.Cells[1].AddParagraph(part.Revision is { Length: > 0 } ? $"{part.PartNumber} rev {part.Revision}" : part.PartNumber);
            if (part.Material is not null) r.Cells[1].AddParagraph(part.Material).Format.Font.Size = 8;
            r.Cells[2].AddParagraph(p.Quantity.ToString(Us));
            r.Cells[3].AddParagraph(p.UnitPrice.ToString("C2", Us));
            r.Cells[4].AddParagraph(p.Price.ToString("C2", Us));
            for (int i = 2; i < 5; i++) r.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
        if (q.Totals.MinimumAdjustment > 0)
        {
            var min = table.AddRow();
            min.Cells[0].MergeRight = 3;
            min.Cells[0].AddParagraph("Minimum order charge adjustment");
            min.Cells[0].Format.Alignment = ParagraphAlignment.Right;
            min.Cells[4].AddParagraph(q.Totals.MinimumAdjustment.ToString("C2", Us));
            min.Cells[4].Format.Alignment = ParagraphAlignment.Right;
        }
        var total = table.AddRow();
        total.Format.Font.Bold = true;
        total.Cells[0].MergeRight = 3;
        total.Cells[0].AddParagraph("Total");
        total.Cells[0].Format.Alignment = ParagraphAlignment.Right;
        total.Cells[4].AddParagraph(q.Totals.Total.ToString("C2", Us));
        total.Cells[4].Format.Alignment = ParagraphAlignment.Right;
        foreach (Row? row in table.Rows)
        {
            if (row is null) continue;
            row.TopPadding = 3;
            row.BottomPadding = 3;
            row.VerticalAlignment = VerticalAlignment.Center;
        }

        var notQuoted = q.NotQuotedLines.ToList();
        if (notQuoted.Count > 0)
        {
            var h = section.AddParagraph("Not included in this quote");
            h.Format.Font.Bold = true;
            h.Format.SpaceBefore = 14;
            h.Format.SpaceAfter = 3;
            foreach (var line in notQuoted)
                section.AddParagraph($"{line.Component.Part.PartNumber} (qty {line.Component.QuantityPerAssembly * q.Job.Quantity}): {line.NotQuotedReason}");
        }

        var terms = section.AddParagraph(q.Terms ?? $"Prices are in US dollars and valid for {q.ValidDays} days from the quote date.");
        terms.Format.SpaceBefore = 16;
        terms.Format.Font.Size = 9;

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        using var ms = new MemoryStream();
        renderer.PdfDocument.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Serves the embedded fonts so PDFs render the same on Windows and Linux servers.</summary>
    private sealed class EmbeddedFontResolver : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) =>
            new(bold ? "LiberationSans-Bold" : "LiberationSans-Regular", false, italic);

        public byte[] GetFont(string faceName)
        {
            var assembly = typeof(EmbeddedFontResolver).Assembly;
            string resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith($"{faceName}.ttf", StringComparison.Ordinal));
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
    }
}
