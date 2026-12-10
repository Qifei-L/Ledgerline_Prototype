using ClosedXML.Excel;
using Ledgerline.Application.Trade;

namespace Ledgerline.Prototypes.Components.Pages.Trade;

/// The content of the invoice output, shared by the print page (PDF) and Excel: the title, the column of date etc. at top right, the names on the lines, the totals rows at bottom right.
public static class InvoiceOutputParts
{
    /// One totals row: an amount of null is a sub-heading ("in local currency"); Kind = "" / "grand" (total including tax, bold) / "sub" (sub-heading).
    public sealed record TotalRow(string Label, decimal? Amount, string Currency = "", string Kind = "");

    public static string Title(InvoiceDraftView d) => d.Side == "sales" ? L.T("Sales invoice") : L.T("Purchase invoice");

    /// The column at top right: only those with a value are listed.
    public static List<(string Label, string Value)> Fields(InvoiceDraftView d)
    {
        var list = new List<(string, string?)>
        {
            (L.T("Date"), d.DocumentDate ?? d.Date), (L.T("Due date"), d.DueDate), (L.T("Payment terms"), d.PaymentTerms), (L.T("Currency"), d.Currency),
            (L.T("External document no."), d.ExternalDocumentNo), (L.T("Payment method"), d.PaymentMethod), (L.T("Shipment method"), d.ShipmentMethod),
            (L.T("Carrier"), d.ShippingAgent), (L.T("Tracking no."), d.PackageTrackingNo),
        };
        return list.Where(x => !string.IsNullOrWhiteSpace(x.Item2)).Select(x => (x.Item1, x.Item2!)).ToList();
    }

    public static string LineName(InvoiceDraftLineView l) => l.LineType switch { "Item" => l.Item ?? "", "Charge" => l.Charge ?? "", _ => l.AccountLabel ?? "" };

    /// Totals at bottom right: when they cannot be worked out (the draft cannot be posted) only the line amount total and the whole-document discount are listed; a local-currency document lists excluding tax, each tax, and total including tax;
    /// a foreign-currency document lists those in the document currency first, then those converted to local currency.
    public static List<TotalRow> Totals(InvoiceDraftView d, DocTotalsView? t)
    {
        var cur = d.Currency ?? "";
        var lineLabel = d.PricesIncludeTax ? L.T("Line amount total (incl. tax)") : L.T("Line amount total");
        var rows = new List<TotalRow>();
        void Discount(string c) { if (d.InvoiceDiscountPct != 0) rows.Add(new(L.T("Whole-document discount {0:0.##}%", d.InvoiceDiscountPct), -d.InvoiceDiscountAmount, c)); }
        void Taxes()
        {
            if (t!.TaxByCategory is { Count: > 0 } parts) rows.AddRange(parts.Select(p => new TotalRow(p.Category, p.AmountLcy)));
            else rows.Add(new(L.T("Tax amount"), t.TaxLcy));
        }
        if (t is not { Error: null })
        {
            rows.Add(new(lineLabel, d.TotalAmount, cur));
            Discount(cur);
        }
        else if (t.Currency == null)
        {
            Discount("");
            rows.Add(new(L.T("Amount excl. tax"), t.NetLcy));
            Taxes();
            rows.Add(new(L.T("Total including tax"), t.GrossLcy, "", "grand"));
        }
        else
        {
            rows.Add(new(lineLabel, t.LineNet, cur));
            Discount(cur);
            rows.Add(new(L.T("Total including tax"), t.Gross, cur, "grand"));
            rows.Add(new(L.T("In local currency"), null, "", "sub"));
            rows.Add(new(L.T("Amount excl. tax"), t.NetLcy));
            Taxes();
            rows.Add(new(L.T("Total including tax"), t.GrossLcy));
        }
        return rows;
    }

    /// Amount display: negative numbers use "-", followed by the currency.
    public static string Money(TotalRow r) => r.Amount is not { } a ? ""
        : (a < 0 ? "−" + (-a).ToString("N2") : a.ToString("N2")) + (r.Currency == "" ? "" : " " + r.Currency);

    /// An A4 portrait Excel that looks like the print page: company at top left, title and number at top right, a thick black line below; the party and ship-to address side by side, with a column of date etc. on the right;
    /// the invoice lines (numbers are numeric, so they can be calculated further); remarks and notes at bottom left, totals at bottom right; footer line count and output time. Printing uses the margins on the page and does not shrink the text.
    public static byte[] Excel(string company, InvoiceDraftView d, DocTotalsView? t)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(d.PostedDocument ?? d.No);
        var anyDisc = d.Lines.Any(l => l.LineDiscountPct != 0);
        // Columns: line, item / account, description, quantity, unit price, [discount %], tax, amount.
        var heads = new List<string> { L.T("Lines"), L.T("Item / account"), L.T("Description"), L.T("Quantity"), L.T("Unit price") };
        if (anyDisc) heads.Add(L.T("Discount %"));
        heads.AddRange([L.T("Taxes"), L.T("Amount")]);
        var last = heads.Count;
        var numCols = new HashSet<int> { 4, 5, last };
        if (anyDisc) numCols.Add(6);

        // Column widths are given in pixels (the default font is 7 pixels per character, and the stored width in Excel adds about 8 pixels of margin, so subtract it first): together about 664 pixels,
        // not more than the 178 mm of A4 without left and right margins (about 672 pixels), so printing needs no shrinking.
        int[] px = anyDisc ? [30, 132, 148, 48, 82, 50, 74, 100] : [30, 148, 172, 52, 86, 76, 100];
        // On a foreign-currency document the total amounts are followed by the currency, so the amount columns are widened, taking the width from the description column.
        var totals = Totals(d, t);
        if (totals.Any(r => r.Currency != "")) { px[last - 1] += 24; px[2] -= 24; }
        for (var c = 0; c < px.Length; c++) ws.Column(c + 1).Width = (px[c] - 8) / 7.0;

        // Font and colors as on the page: Microsoft YaHei UI; body text black, secondary grey, light lines; the font size is the px on the page times 0.75 (points).
        var ink = XLColor.FromHtml("#1c1917");
        var gray = XLColor.FromHtml("#78716c");
        var rule = XLColor.FromHtml("#e7e5e4");
        const double xs = 9, sm = 9.75, fbase = 10.5, md = 11.25, xl = 16.5;
        ws.Style.Font.FontName = "Microsoft YaHei UI";
        ws.Style.Font.FontSize = sm;
        ws.Style.Font.FontColor = ink;
        ws.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        IXLCell Put(int r, int c, XLCellValue v, double size, XLColor color, bool bold = false, bool right = false)
        {
            var cell = ws.Cell(r, c);
            cell.Value = v;
            cell.Style.Font.FontSize = size;
            cell.Style.Font.FontColor = color;
            cell.Style.Font.Bold = bold;
            if (right) cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            return cell;
        }

        // Heading: company at top left, title at top right with the number below (grey); a 2-pixel black line underneath, with the same white space above and below as on the page.
        Put(1, 1, company, md, ink, bold: true);
        Put(1, last, Title(d), xl, ink, bold: true, right: true);
        Put(2, last, d.PostedDocument ?? d.No, fbase, gray, right: true);
        ws.Range(1, 1, 2, last).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Row(1).Height = 24;
        ws.Row(2).Height = 32.25;
        ws.Range(2, 1, 2, last).Style.Border.BottomBorder = XLBorderStyleValues.Medium;
        ws.Range(2, 1, 2, last).Style.Border.BottomBorderColor = ink;
        ws.Row(3).Height = 18;
        var row = 4;

        // The party block starts at the first column and the ship-to address block at the "description" column, side by side (the text extends into the empty cells on the right); the date etc. are in the two columns on the right, names grey and values right-aligned.
        // They all use the same set of rows, 24 pixels per row. The first address line is bold; when the first address line is the party name the name is not written again (same as the print page).
        var bill = new List<(string Text, double Size, bool Bold, XLColor Color)> { (d.Side == "sales" ? L.T("Customer") : L.T("Vendor"), sm, false, gray) };
        // The name is only bold and has the same font size as the other rows (same as the print page: different sizes would misalign vertically).
        if (d.BillTo == null || d.BillTo.Name != d.Contact) bill.Add((d.Contact ?? "", sm, true, ink));
        if (d.BillTo != null) bill.AddRange(d.BillTo.Lines().Select((s, i) => (s, sm, i == 0, ink)));
        var ship = new List<(string Text, double Size, bool Bold, XLColor Color)>();
        if (d.ShipTo != null)
        {
            ship.Add((L.T("Ship-to address"), sm, false, gray));
            ship.AddRange(d.ShipTo.Lines().Select((s, i) => (s, sm, i == 0, ink)));
        }
        var kv = Fields(d);
        var topRows = new[] { bill.Count, ship.Count, kv.Count }.Max();
        for (var i = 0; i < topRows; i++)
        {
            if (i < bill.Count) Put(row + i, 1, bill[i].Text, bill[i].Size, bill[i].Color, bill[i].Bold);
            if (i < ship.Count) Put(row + i, 3, ship[i].Text, ship[i].Size, ship[i].Color, ship[i].Bold);
            if (i < kv.Count)
            {
                Put(row + i, last - 1, kv[i].Label, sm, gray);
                // When a value is too long (such as a waybill number) to fit, shrink the font to fit the cell so that it is not covered by the name.
                Put(row + i, last, kv[i].Value, sm, ink, right: true).Style.Alignment.ShrinkToFit = true;
            }
            ws.Row(row + i).Height = 18;
        }
        row += topRows;
        ws.Row(row++).Height = 21;

        // Invoice lines: grey bold header with a black line below; light lines between rows; numbers right-aligned. Quantity, unit price and discount show with their actual decimals (integers without a point).
        for (var c = 0; c < heads.Count; c++) Put(row, c + 1, heads[c], sm, gray, bold: true, right: numCols.Contains(c + 1));
        ws.Cell(row, last - 1).Style.Alignment.Indent = 1; // "Tax" immediately follows the right-aligned number, with a small gap
        ws.Range(row, 1, row, last).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        ws.Range(row, 1, row, last).Style.Border.BottomBorderColor = ink;
        ws.Row(row++).Height = 26.25;
        foreach (var l in d.Lines)
        {
            var account = l.LineType == "Account";
            var c = 1;
            Put(row, c++, l.LineNo, sm, gray).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            Put(row, c++, LineName(l), sm, ink).Style.Alignment.WrapText = true;
            Put(row, c++, l.Description, sm, ink).Style.Alignment.WrapText = true;
            if (!account) Put(row, c, l.Qty, sm, ink, right: true).Style.NumberFormat.Format = NumFormat(l.Qty, 0);
            c++;
            if (!account) Put(row, c, l.UnitPrice, sm, ink, right: true).Style.NumberFormat.Format = NumFormat(l.UnitPrice, 2);
            c++;
            if (anyDisc)
            {
                if (l.LineDiscountPct != 0) Put(row, c, l.LineDiscountPct, sm, ink, right: true).Style.NumberFormat.Format = NumFormat(l.LineDiscountPct, 0);
                c++;
            }
            var taxes = Put(row, c++, string.Join(L.T(" / "), l.Taxes), sm, ink);
            taxes.Style.Alignment.Indent = 1;
            taxes.Style.Alignment.WrapText = true;
            Put(row, c, l.Amount, sm, ink, right: true).Style.NumberFormat.Format = "#,##0.00";
            // When item, description or tax is too long it wraps, and the row height is raised by the estimated number of lines; one line of text is 19 pixels, with 9 pixels above and below.
            var lines = new[] { Lines(LineName(l), 13, px[1]), Lines(l.Description, 13, px[2]), Lines(string.Join(L.T(" / "), l.Taxes), 13, px[last - 2] - 9) }.Max();
            ws.Row(row).Height = Math.Max(36, lines * 19 + 18) * 0.75;
            ws.Range(row, 1, row, last).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            ws.Range(row, 1, row, last).Style.Border.BottomBorderColor = rule;
            row++;
        }
        ws.Row(row++).Height = 15;

        // Totals at bottom right: the names start at the "unit price" column (grey, the text extends into the empty cells on the right), the amounts are in the last column, and the currency follows the amount (still numeric); the total including tax is bold with a black line above it.
        // Remarks and the note that it cannot be posted at bottom left: each takes one merged block of cells (first column to the "quantity" column), wrapping automatically, with the number of rows estimated from the text width.
        var top = row;
        var lc = 5;
        var notesPx = px[0] + px[1] + px[2] + px[3];
        var left = top;
        void Block(string text, XLColor color)
        {
            var n = text.Split('\n').Sum(p => Lines(p, 13, notesPx));
            var k = (int)Math.Ceiling(n * 20 / 26.0);
            var rg = ws.Range(left, 1, left + k - 1, 4).Merge();
            ws.Cell(left, 1).Value = text;
            rg.Style.Font.FontSize = sm;
            rg.Style.Font.FontColor = color;
            rg.Style.Alignment.WrapText = true;
            rg.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            left += k;
        }
        if (!string.IsNullOrWhiteSpace(d.Comment))
        {
            Put(left++, 1, L.T("Notes"), xs, gray).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            Block(d.Comment, ink);
        }
        if (t?.Error is { } err) Block(L.T("This draft cannot be posted yet, and the tax and total including tax cannot be calculated: {0}", err), gray);
        for (var i = 0; i < totals.Count; i++)
        {
            var r = totals[i];
            var rr = top + i;
            var grand = r.Kind == "grand";
            if (r.Kind == "sub")
            {
                Put(rr, lc, r.Label, xs, gray).Style.Alignment.Vertical = XLAlignmentVerticalValues.Bottom;
                ws.Row(rr).Height = 22.5;
                continue;
            }
            // Name and amount have the same font size and are both aligned to the top of the cell, level with the first line of the remarks / notes on the left (Excel cannot align on the baseline, so different font sizes would misalign vertically);
            // the total including tax has a line above it and is centered in the cell, not touching the line.
            var v = grand ? XLAlignmentVerticalValues.Center : XLAlignmentVerticalValues.Top;
            Put(rr, lc, r.Label, grand ? md : sm, grand ? ink : gray, bold: grand).Style.Alignment.Vertical = v;
            if (r.Amount is { } a)
            {
                var suffix = r.Currency == "" ? "" : $"\" {r.Currency}\"";
                var amt = Put(rr, last, a, grand ? md : sm, ink, bold: grand, right: true);
                amt.Style.NumberFormat.Format = $"#,##0.00{suffix};\"−\"#,##0.00{suffix}";
                amt.Style.Alignment.Vertical = v;
            }
            if (grand)
            {
                ws.Range(rr, lc, rr, last).Style.Border.TopBorder = XLBorderStyleValues.Thin;
                ws.Range(rr, lc, rr, last).Style.Border.TopBorderColor = ink;
            }
            ws.Row(rr).Height = grand ? 25.5 : 19.5;
        }
        var bottom = Math.Max(left, top + totals.Count);
        for (var rr = top + totals.Count; rr < bottom; rr++) ws.Row(rr).Height = 19.5;
        row = bottom;

        // The footer is pushed to the bottom of this page (same as the print page); content longer than one page follows after it, with 40 pixels between.
        // A4 minus the top and bottom margins is 265 mm high (about 751 points); but Excel in English locales prints A4 on Letter by default (the option "Scale content for A4 or Letter paper sizes"),
        // Letter is only about 701 points, so work it out for that and leave 10 points more; on both papers the footer does not fall onto a second page (on A4 the footer is about 2 cm from the bottom edge).
        var used = Enumerable.Range(1, row - 1).Sum(i => ws.Row(i).Height);
        var gap = 701 - 10 - used - 21;
        if (gap < 30) gap = 30;
        while (gap > 0)
        {
            ws.Row(row++).Height = Math.Min(gap, 400);
            gap -= 400;
        }
        Put(row, 1, L.T("{0} rows in total", d.Lines.Count), xs, gray);
        Put(row, last, L.T("Output time {0:yyyy-MM-dd HH:mm}", DateTime.Now), xs, gray, right: true);
        ws.Range(row, 1, row, last).Style.Alignment.Vertical = XLAlignmentVerticalValues.Bottom;
        ws.Range(row, 1, row, last).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        ws.Range(row, 1, row, last).Style.Border.TopBorderColor = rule;
        ws.Row(row).Height = 21;

        // A4 portrait, margins the same as the print page (top 18, left and right 16, bottom 14 mm), one page wide.
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        ws.PageSetup.Margins.Top = 18 / 25.4;
        ws.PageSetup.Margins.Left = 16 / 25.4;
        ws.PageSetup.Margins.Right = 16 / 25.4;
        ws.PageSetup.Margins.Bottom = 14 / 25.4;
        ws.PageSetup.Margins.Header = 0.2;
        ws.PageSetup.Margins.Footer = 0.2;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.PrintAreas.Add(1, 1, row, last);
        ws.ShowGridLines = false;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// Number format: at least min decimals, more digits as actually present, and integers without a decimal point ("1", "1.5", "12.50").
    static string NumFormat(decimal v, int min)
    {
        var s = Math.Abs(v).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dec = s.Contains('.') ? s.TrimEnd('0').Split('.')[1].Length : 0;
        dec = Math.Max(dec, min);
        return dec == 0 ? "#,##0" : "#,##0." + new string('0', dec);
    }

    /// Estimate how many lines a piece of text takes in a given width (pixels): Chinese characters count as one font size wide, others as 0.55 of a font size.
    static int Lines(string? s, double fontPx, int widthPx)
    {
        if (string.IsNullOrEmpty(s)) return 1;
        var w = s.Sum(ch => ch >= 0x2E80 ? fontPx : 0.55 * fontPx);
        return Math.Max(1, (int)Math.Ceiling(w / (widthPx - 8)));
    }
}
