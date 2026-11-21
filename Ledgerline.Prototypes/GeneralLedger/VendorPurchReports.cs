namespace Ledgerline.Prototypes.GeneralLedger;

// 供应商采购报表 (BC reports 307 Vendor - Order Summary, 309 Vendor - Purchase List, 313 Vendor/Item Purchases), registered from
// UiData.RegisterVendorCard. Like VendorReports.cs the grouped report answers flat rows with a rowType (heading / entry / closing /
// total) and bold / indent; amounts are positive for purchases (the AP pages' "we owe" direction), in LCY unless stated.
public static partial class UiData
{
    static void RegisterVendorPurchReports()
    {
        Sources["vendor-order-summary"] = VendorOrderSummary;
        Sources["vendor-purchase-list"] = VendorPurchaseList;
        Sources["vendor-item-purchases"] = VendorItemPurchases;
    }

    // ---------- 供应商 - 订单汇总 (Vendor - Order Summary, BC report 307) ----------

    /// vendor-order-summary?startingDate=&amountsInLcy=&vendor=&postingGroup=: per vendor (and currency) the outstanding amount of its
    /// purchase order lines (BC: Outstanding Amount excl. VAT, i.e. outstanding quantity × the line's net amount per unit), by the
    /// lines' expected receipt date: before the starting date, three periods of one month from it, after them, and the total.
    /// record holds the column titles (the period dates). Orders only (not quotes, blanket orders or return orders).
    static object VendorOrderSummary(GlBook gl, IQueryCollection q)
    {
        var start = Date(q, "startingDate") ?? gl.WorkDate;
        var lcy = Bool(q, "amountsInLcy") == true;
        // BC: PeriodStartDate[i + 1] = CalcDate('<1M>', PeriodStartDate[i]).
        var bounds = new[] { start, start.AddMonths(1), start.AddMonths(2), start.AddMonths(3) };
        int Bucket(DateTime d) => d < bounds[0] ? 0 : d < bounds[1] ? 1 : d < bounds[2] ? 2 : d < bounds[3] ? 3 : 4;
        var keys = new[] { "before", "period1", "period2", "period3", "after" };
        var rows = new List<Row>();
        var grand = new Dictionary<string, decimal[]>();
        foreach (var c in VendorsFor(gl, q))
        {
            var byCur = new Dictionary<string, decimal[]>();
            foreach (var d in gl.PurchDrafts.Where(d => d.Type == PurchDocType.Order && d.VendorId == c.Id).OrderBy(d => d.No))
            {
                var cur = lcy ? "" : d.Currency;
                foreach (var (l, amount) in OutstandingLines(gl, d, false))
                {
                    var a = lcy && d.Currency != "" ? GlBook.ToLcy(amount, gl.RateAt(d.Currency, d.PostingDate)) : amount;
                    var date = l.ExpectedReceiptDate ?? d.ExpectedReceiptDate ?? d.OrderDate;
                    if (!byCur.TryGetValue(cur, out var arr)) byCur[cur] = arr = new decimal[5];
                    arr[Bucket(date)] += a;
                }
            }
            foreach (var (cur, arr) in byCur.OrderBy(x => x.Key))
            {
                var row = R(("rowType", "entry"), ("bold", false), ("indent", 0), ("no", c.Vend.No), ("name", c.Name), ("currency", cur), ("total", arr.Sum()));
                for (var i = 0; i < 5; i++) row[keys[i]] = arr[i];
                rows.Add(row);
                if (!grand.TryGetValue(cur, out var g)) grand[cur] = g = new decimal[5];
                for (var i = 0; i < 5; i++) g[i] += arr[i];
            }
        }
        foreach (var (cur, g) in grand.OrderBy(x => x.Key))
        {
            var row = R(("rowType", "total"), ("bold", true), ("indent", 0), ("name", lcy || cur == "" ? "合计（本位币）" : $"合计（{cur}）"), ("currency", cur), ("total", g.Sum()));
            for (var i = 0; i < 5; i++) row[keys[i]] = g[i];
            rows.Add(row);
        }
        var r = List(rows, q, ["no", "name"]);
        r["record"] = R(("beforeTitle", $"早于 {D(start)}"),
            ("period1Title", $"{D(bounds[0])} ~ {D(bounds[1].AddDays(-1))}"), ("period2Title", $"{D(bounds[1])} ~ {D(bounds[2].AddDays(-1))}"),
            ("period3Title", $"{D(bounds[2])} ~ {D(bounds[3].AddDays(-1))}"), ("afterTitle", $"{D(bounds[3])} 及以后"));
        return r;
    }

    /// BC's −Σ Vendor Ledger Entry."Purchase (LCY)" of invoice / credit memo entries: the amount (LCY) less the VAT that the posting
    /// put into it (the VAT entries of the same transaction, deductible or not). Reverse charge VAT is not part of what the vendor
    /// is owed (the buyer accounts for it), so it is not taken off.
    public static decimal PurchaseLcy(GlBook gl, IEnumerable<CvEntry> entries)
    {
        var es = entries.ToList();
        var txs = es.Select(e => e.TransactionNo).ToHashSet();
        var vat = gl.VatEntries.Where(x => x.Type == VatEntryType.Purchase && x.CalcType != VatCalcType.ReverseCharge && txs.Contains(x.TransactionNo))
            .GroupBy(x => x.TransactionNo).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount + x.NonDeductible));
        return es.Sum(e => -e.AmountLcy - vat.GetValueOrDefault(e.TransactionNo));
    }

    // ---------- 供应商 - 采购清单 (Vendor - Purchase List, BC report 309) ----------

    /// vendor-purchase-list?from=&to=&vendor=&postingGroup=&minAmount=&hideAddresses=: vendors whose purchases in the period reach
    /// the minimum, with address and VAT registration no. Amount (LCY) = BC's −Σ Vendor Ledger Entry."Purchase (LCY)" of the invoices
    /// and credit memos posted in the period: the amount excluding the VAT the posting wrote (as the vendor card's 采购额).
    static object VendorPurchaseList(GlBook gl, IQueryCollection q)
    {
        DateTime from = Date(q, "from") ?? DateTime.MinValue, to = Date(q, "to") ?? DateTime.MaxValue;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var min = Str(q, "minAmount") is { } ms
            ? decimal.TryParse(ms.Replace(",", ""), out var mv) ? mv : throw new ArgumentException($"最小金额看不懂：{ms}") : 0m;
        var hide = Bool(q, "hideAddresses") == true;
        var m = gl.M;
        var rows = new List<Row>();
        foreach (var c in VendorsFor(gl, q))
        {
            var es = gl.CvOf(CvSide.Vendor).Where(e => e.ContactId == c.Id && e.DocType is CvDocType.Invoice or CvDocType.CreditMemo && e.Date >= from && e.Date <= to).ToList();
            if (es.Count == 0) continue;
            var amount = PurchaseLcy(gl, es);
            if (amount == 0 || amount < min) continue;
            var country = m.Countries.FirstOrDefault(x => x.Code == c.Country)?.Description ?? c.Country;
            var addr = hide ? null : string.Join("，", new[] { c.Address, c.Address2, $"{c.PostCode} {c.City}".Trim(), c.County, country }.Where(x => !string.IsNullOrWhiteSpace(x)));
            rows.Add(R(("no", c.Vend.No), ("name", c.Name), ("address", addr), ("vatRegistrationNo", c.VatRegNo), ("amountLcy", amount),
                ("invoices", es.Count(e => e.DocType == CvDocType.Invoice)), ("creditMemos", es.Count(e => e.DocType == CvDocType.CreditMemo)),
                ("from", from == DateTime.MinValue ? null : D(from)), ("to", to == DateTime.MaxValue ? null : D(to))));
        }
        return List(rows, q, ["no", "name", "vatRegistrationNo"], "amountLcy", "invoices", "creditMemos");
    }

    // ---------- 供应商/商品采购 (Vendor/Item Purchases, BC report 313) ----------

    /// vendor-item-purchases?from=&to=&vendor=&postingGroup=: per vendor the items it invoiced in the period, from the value entries
    /// (BC: Value Entry with Source Type Vendor, Item Ledger Entry Type Purchase, Expected Cost No): Invoiced Quantity (base unit),
    /// Amount (Purchase Amount (Actual), LCY: invoices less credit memos, item charges included with quantity 0) and Discount Amount
    /// (line discounts of the posted lines, LCY). The vendor is the document's buy-from vendor. Heading, item rows, vendor total, grand total.
    static object VendorItemPurchases(GlBook gl, IQueryCollection q)
    {
        DateTime from = Date(q, "from") ?? DateTime.MinValue, to = Date(q, "to") ?? DateTime.MaxValue;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var m = gl.M;
        var vendors = VendorsFor(gl, q).ToList();
        var ids = vendors.Select(c => c.Id).ToHashSet();
        var docs = gl.Docs.Where(d => d.Posted && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo && d.Date >= from && d.Date <= to && ids.Contains(d.BuyFrom))
            .ToDictionary(d => d.No, StringComparer.OrdinalIgnoreCase);
        // Per (vendor, item): invoiced quantity and amount from the value entries; the discount from the documents' item lines.
        var sums = new Dictionary<(int Vendor, int Item), (decimal Qty, decimal Amount, decimal Disc)>();
        foreach (var ve in gl.Values.Where(v => !v.ExpectedCost && !v.IsAdjustment && v.EntryType == ValueEntryType.DirectCost && v.Date >= from && v.Date <= to))
        {
            if (!docs.TryGetValue(ve.DocNo, out var d)) continue;
            var k = (d.BuyFrom, ve.ItemId);
            var s = sums.GetValueOrDefault(k);
            sums[k] = (s.Qty + ve.InvoicedQty, s.Amount + ve.ActualAmount, s.Disc);
        }
        foreach (var d in docs.Values)
        {
            var sign = d.Kind == GlKind.PurchaseCreditMemo ? -1 : 1;
            var dec = gl.DecimalsOf(d.Currency);
            foreach (var l in d.Lines.Where(l => l.ItemId != 0 && l.ChargeNo == null && l.DirectUnitCost is not null))
            {
                var disc = Money.Round(Math.Abs(l.PriceQty) * l.DirectUnitCost!.Value, dec) - Money.Round(Math.Abs(l.PriceQty) * l.Price, dec);
                if (disc == 0) continue;
                var lcyDisc = d.Currency == "" ? disc : GlBook.ToLcy(disc, d.Rate);
                var k = (d.BuyFrom, l.ItemId);
                var s = sums.GetValueOrDefault(k);
                sums[k] = (s.Qty, s.Amount, s.Disc + sign * lcyDisc);
            }
        }
        var rows = new List<Row>();
        decimal tAmt = 0, tDisc = 0;
        foreach (var c in vendors)
        {
            var items = sums.Where(x => x.Key.Vendor == c.Id).Select(x => (Item: m.ItemById(x.Key.Item), x.Value)).OrderBy(x => x.Item?.No, StringComparer.Ordinal).ToList();
            if (items.Count == 0) continue;
            rows.Add(R(("rowType", "heading"), ("bold", true), ("indent", 0), ("vendorNo", c.Vend.No), ("description", $"{c.Vend.No} {c.Name}")));
            foreach (var (item, v) in items)
                rows.Add(R(("rowType", "entry"), ("bold", false), ("indent", 1), ("vendorNo", c.Vend.No), ("itemNo", item?.No), ("description", item?.Name),
                    ("invoicedQuantity", v.Qty), ("unitOfMeasure", item?.Unit), ("amount", v.Amount), ("discountAmount", v.Disc),
                    ("from", from == DateTime.MinValue ? null : D(from)), ("to", to == DateTime.MaxValue ? null : D(to))));
            decimal a = items.Sum(x => x.Value.Amount), di = items.Sum(x => x.Value.Disc);
            rows.Add(R(("rowType", "closing"), ("bold", true), ("indent", 0), ("vendorNo", c.Vend.No), ("description", $"{c.Name} 合计"), ("amount", a), ("discountAmount", di)));
            tAmt += a; tDisc += di;
        }
        if (rows.Count > 0) rows.Add(R(("rowType", "total"), ("bold", true), ("indent", 0), ("description", "总计"), ("amount", tAmt), ("discountAmount", tDisc)));
        var r = List(rows, q, ["vendorNo", "itemNo", "description"]);
        ((Row)r["totals"]!)["amount"] = tAmt;
        ((Row)r["totals"]!)["discountAmount"] = tDisc;
        return r;
    }
}
