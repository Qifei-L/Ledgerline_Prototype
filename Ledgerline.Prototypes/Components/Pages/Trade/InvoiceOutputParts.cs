using ClosedXML.Excel;
using Ledgerline.Application.Trade;

namespace Ledgerline.Prototypes.Components.Pages.Trade;

/// 发票输出的内容，打印页（PDF）和 Excel 共用一份：标题、右上的日期等一列、行上的名称、右下的合计行。
public static class InvoiceOutputParts
{
    /// 合计的一行：金额为 null 的是小标题（「折本位币」）；Kind = "" / "grand"（含税合计，加粗）/ "sub"（小标题）。
    public sealed record TotalRow(string Label, decimal? Amount, string Currency = "", string Kind = "");

    public static string Title(InvoiceDraftView d) => d.Side == "sales" ? L.T("Sales invoice") : L.T("Purchase invoice");

    /// 右上的一列：有值的才列。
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

    /// 右下的合计：算不出（草稿过不了账）只列行金额合计和整单折扣；本位币单据列不含税、各类税、含税合计；
    /// 外币单据先列单据币种的，再列折本位币的。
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

    /// 金额显示：负数用「−」，后面带币种。
    public static string Money(TotalRow r) => r.Amount is not { } a ? ""
        : (a < 0 ? "−" + (-a).ToString("N2") : a.ToString("N2")) + (r.Currency == "" ? "" : " " + r.Currency);

    /// 一张 A4 竖排的 Excel，样子照打印页：左上公司、右上标题和单号，下面一条粗黑线；往来方、收货地址并排，右边日期等一列；
    /// 发票行（数字是数值，可以再算）；左下备注和提示，右下合计；页脚行数和输出时间。打印按页上的边距，字不缩小。
    public static byte[] Excel(string company, InvoiceDraftView d, DocTotalsView? t)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(d.PostedDocument ?? d.No);
        var anyDisc = d.Lines.Any(l => l.LineDiscountPct != 0);
        // 列：行、商品 / 科目、说明、数量、单价、[折扣 %]、税、金额。
        var heads = new List<string> { L.T("Lines"), L.T("Item / account"), L.T("Description"), L.T("Quantity"), L.T("Unit price") };
        if (anyDisc) heads.Add(L.T("Discount %"));
        heads.AddRange([L.T("Taxes"), L.T("Amount")]);
        var last = heads.Count;
        var numCols = new HashSet<int> { 4, 5, last };
        if (anyDisc) numCols.Add(6);

        // 列宽按像素给（默认字体一个字宽 7 像素，存的宽度 Excel 另加约 8 像素边距，先减掉）：合起来约 664 像素，
        // 不超过 A4 去掉左右边距的 178mm（约 672 像素），打印不用缩。
        int[] px = anyDisc ? [30, 132, 148, 48, 82, 50, 74, 100] : [30, 148, 172, 52, 86, 76, 100];
        // 外币单据的合计金额后面带币种，金额列加宽，从「说明」列匀出来。
        var totals = Totals(d, t);
        if (totals.Any(r => r.Currency != "")) { px[last - 1] += 24; px[2] -= 24; }
        for (var c = 0; c < px.Length; c++) ws.Column(c + 1).Width = (px[c] - 8) / 7.0;

        // 字体、颜色照页上：微软雅黑 UI；正文黑、次要灰、浅线；字号是页上的 px 乘 0.75（磅）。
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

        // 抬头：左上公司，右上标题、下面单号（灰）；底下一条 2 像素黑线，上下留白照页上。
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

        // 往来方一栏从第一列起，收货地址一栏从「说明」列起，并排（字伸到右边空格子里）；日期等在右两列，名称灰、值靠右。
        // 都用同一套行，一行 24 像素。地址第一行加粗；地址第一行就是往来方名称时不再单写名称（同打印页）。
        var bill = new List<(string Text, double Size, bool Bold, XLColor Color)> { (d.Side == "sales" ? L.T("Customer") : L.T("Vendor"), sm, false, gray) };
        // 名称只加粗、和别的行同一字号（同打印页：字号不同会高低错开）。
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
                // 值太长（如运单号）放不下时缩小字号塞进格子，不被名称挡住。
                Put(row + i, last, kv[i].Value, sm, ink, right: true).Style.Alignment.ShrinkToFit = true;
            }
            ws.Row(row + i).Height = 18;
        }
        row += topRows;
        ws.Row(row++).Height = 21;

        // 发票行：表头灰色加粗、下面一条黑线；行之间浅线；数字靠右。数量、单价、折扣按实际小数位显示（整数不带点）。
        for (var c = 0; c < heads.Count; c++) Put(row, c + 1, heads[c], sm, gray, bold: true, right: numCols.Contains(c + 1));
        ws.Cell(row, last - 1).Style.Alignment.Indent = 1; // 「税」紧跟在靠右的数字后面，空开一点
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
            // 商品、说明、税太长就换行，行高按估的行数加高；一行字 19 像素，上下各留 9 像素。
            var lines = new[] { Lines(LineName(l), 13, px[1]), Lines(l.Description, 13, px[2]), Lines(string.Join(L.T(" / "), l.Taxes), 13, px[last - 2] - 9) }.Max();
            ws.Row(row).Height = Math.Max(36, lines * 19 + 18) * 0.75;
            ws.Range(row, 1, row, last).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            ws.Range(row, 1, row, last).Style.Border.BottomBorderColor = rule;
            row++;
        }
        ws.Row(row++).Height = 15;

        // 右下合计：名称从「单价」列起（灰，字伸到右边空格子里），金额在最后一列，币种跟在金额后面（仍是数值）；含税合计加粗、上面一条黑线。
        // 左下备注、过不了账的提示：各占一块合并的格子（第一列到「数量」列），自动换行，行数按字宽估。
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
            // 名称和金额同一字号、都贴格子顶上排，和左边备注 / 提示的第一行对齐（Excel 不能按基线对齐，字号不同就会高低错开）；
            // 含税合计上面有线，在格子里居中，不贴着线。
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

        // 页脚压到这一页底下（同打印页）；内容超过一页就跟在后面，中间留 40 像素。
        // A4 去掉上下边距高 265mm（约 751 磅）；但英文地区的 Excel 默认把 A4 换成 Letter 打（选项「缩放内容以适应 A4 或 Letter」），
        // Letter 只有约 701 磅，按它算再留 10 磅，两种纸页脚都不掉到第二页（A4 上页脚离底边约 2 厘米）。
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

        // A4 竖排，边距同打印页（上 18、左右 16、下 14 毫米），一页宽。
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

    /// 数字格式：至少 min 位小数，多出的按实际位数，整数不带小数点（「1」「1.5」「12.50」）。
    static string NumFormat(decimal v, int min)
    {
        var s = Math.Abs(v).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dec = s.Contains('.') ? s.TrimEnd('0').Split('.')[1].Length : 0;
        dec = Math.Max(dec, min);
        return dec == 0 ? "#,##0" : "#,##0." + new string('0', dec);
    }

    /// 估一段字在给定宽度（像素）里排几行：中文按一个字号宽，其它按 0.55 个字号宽。
    static int Lines(string? s, double fontPx, int widthPx)
    {
        if (string.IsNullOrEmpty(s)) return 1;
        var w = s.Sum(ch => ch >= 0x2E80 ? fontPx : 0.55 * fontPx);
        return Math.Max(1, (int)Math.Ceiling(w / (widthPx - 8)));
    }
}
