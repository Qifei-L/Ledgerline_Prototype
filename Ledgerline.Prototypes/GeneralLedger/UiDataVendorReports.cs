namespace Ledgerline.Prototypes.GeneralLedger;

// 供应商报表 (BC reports 321 Vendor - Balance to Date, 329 Vendor - Trial Balance, 304 Vendor - Detail Trial Balance,
// 319 Payments on Hold) and 供应商采购报表 (307 Vendor - Order Summary, 309 Vendor - Purchase List, 313 Vendor/Item Purchases),
// read from the vendor ledger, its detailed entries and the purchase documents. Putting an entry on hold: UiWriteVendorEntries.cs.
//
// Amounts keep BC's sign (an invoice is negative, a payment positive) and the page descriptions negate the balances, so
// "we owe" reads positive as on the other AP pages; debit / credit columns are positive amounts.
// The desktop's report renderer has no grouping, so the grouped reports answer flat rows with a rowType
// (heading / opening / entry / detail / closing / total) and bold / indent for the row style. The purchase reports' amounts are
// positive for purchases (the AP pages' "we owe" direction), in LCY unless stated.
public static partial class UiData
{
    public static void RegisterVendorReports()
    {
        Sources["vendor-balance-to-date"] = VendorBalanceToDate;
        Sources["vendor-trial-balance"] = VendorTrialBalance;
        Sources["vendor-detail-trial-balance"] = VendorDetailTrialBalance;
        Sources["vendor-payments-on-hold"] = VendorPaymentsOnHold;
        Sources["vendor-posting-groups"] = VendorPostingGroups;
        Sources["bank-accounts"] = BankAccountRows;
        Sources["vendor-order-summary"] = VendorOrderSummary;
        Sources["vendor-purchase-list"] = VendorPurchaseList;
        Sources["vendor-item-purchases"] = VendorItemPurchases;
    }

    // ---------- shared ----------

    static IEnumerable<Contact> VendorsFor(GlBook gl, IQueryCollection q)
    {
        var only = Str(q, "vendor") is { } no ? VendorByNo(gl, no) : null;
        var group = Str(q, "postingGroup");
        return gl.M.Contacts.Where(c => c.IsVendor && (only == null || c == only) && (group == null || c.VendorGroup == group))
            .OrderBy(c => c.Vend.No, StringComparer.Ordinal);
    }

    /// The detailed entries that move a balance: everything except applications (an application moves the same LCY amount
    /// from one entry of the vendor to another, so it nets to zero; BC's Debit / Credit Amount FlowFields leave it out too).
    static bool Moves(DtlEntry x) => x.Type != DtlType.Application;

    /// vendor-posting-groups: the codes of the vendor posting groups (the trial balance's 供应商过账组 filter).
    static object VendorPostingGroups(GlBook gl, IQueryCollection q) =>
        List(gl.M.VendorGroups.Select(g => R(("code", g.Code), ("label", $"{g.Code}（{gl.M.Acc(g.AccountId)?.Code}）"))), q, ["code"]);

    /// bank-accounts: the bank accounts (code, name with currency) — the payment journal's 对方账户 option for 建议供应商付款.
    static object BankAccountRows(GlBook gl, IQueryCollection q) =>
        List(gl.M.BankAccounts.Select(b => R(("code", b.Code), ("name", $"{b.Name}{(b.Currency == "" ? "" : $"（{b.Currency}）")}"), ("currency", b.Currency))), q, ["code", "name"]);

    // ---------- 供应商 - 截至日期余额 (Vendor - Balance to Date, BC report 321) ----------

    /// vendor-balance-to-date?endingDate=&vendor=&amountsInLcy=&includeUnapplied=&showZeroBalance=: per vendor a heading, its
    /// entries posted by the ending date that are still open on that date (original amount, remaining as of the date, due date)
    /// with the applications (and discounts, gains / losses) posted by then under each entry, and the vendor's total; at the
    /// end the total per currency (one LCY total with 显示金额（本位币））; totals.remainingLcy = the LCY balance. Unapplied applications (and their undoing) are left
    /// out unless includeUnapplied. showZeroBalance also lists entries closed by the ending date.
    static object VendorBalanceToDate(GlBook gl, IQueryCollection q)
    {
        var end = Date(q, "endingDate") ?? gl.WorkDate;
        var lcy = Bool(q, "amountsInLcy") == true;
        var unapplied = Bool(q, "includeUnapplied") == true;
        var zero = Bool(q, "showZeroBalance") == true;
        var rows = new List<Row>();
        var grand = new Dictionary<string, decimal>();
        string Cur(CvEntry e) => lcy ? "" : e.Currency;
        foreach (var c in VendorsFor(gl, q))
        {
            var entries = gl.CvOf(CvSide.Vendor).Where(e => e.ContactId == c.Id && e.Date <= end)
                .Select(e => (E: e, Rem: lcy ? gl.RemainingLcyAt(e, end) : gl.RemainingAt(e, end)))
                .Where(x => zero || x.Rem != 0).OrderBy(x => x.E.Date).ThenBy(x => x.E.No).ToList();
            if (entries.Count == 0) continue;
            rows.Add(R(("rowType", "heading"), ("bold", true), ("indent", 0), ("vendorNo", c.Vend.No),
                ("description", $"{c.Vend.No} {c.Name}"), ("asOf", D(end))));
            var totals = new Dictionary<string, decimal>();
            foreach (var (e, rem) in entries)
            {
                rows.Add(R(("rowType", "entry"), ("bold", false), ("indent", 1), ("vendorNo", c.Vend.No), ("entryNo", e.No), ("postingDate", D(e.Date)),
                    ("documentType", e.DocType.Text()), ("documentNo", e.DocNo), ("description", e.Description),
                    ("originalAmount", lcy ? e.AmountLcy : e.Amount), ("remainingAmount", rem), ("currency", Cur(e)),
                    ("dueDate", e.DocType == CvDocType.Payment ? null : D(e.DueDate)), ("onHold", e.OnHold), ("asOf", D(end))));
                totals[Cur(e)] = totals.GetValueOrDefault(Cur(e)) + rem;
                // What happened to the entry by the ending date (BC prints the detailed entries under the entry).
                foreach (var x in gl.DtlOf(e).Where(x => x.Type != DtlType.InitialEntry && x.Date <= end && (x.Amount != 0 || x.AmountLcy != 0)
                             && (unapplied || !x.Unapplied)).OrderBy(x => x.No))
                    rows.Add(R(("rowType", "detail"), ("bold", false), ("indent", 2), ("vendorNo", c.Vend.No), ("entryNo", x.No), ("postingDate", D(x.Date)),
                        ("documentType", x.DocType.Text()), ("documentNo", x.DocNo),
                        ("description", x.Type.Text() + (x.Unapplied ? "（已撤销）" : "") + (x.AppliedEntryNo != 0 ? $"（分录 #{x.AppliedEntryNo}）" : "")),
                        ("originalAmount", lcy ? x.AmountLcy : x.Amount), ("currency", Cur(e)), ("asOf", D(end))));
            }
            foreach (var (cur, t) in totals.OrderBy(t => t.Key))
            {
                rows.Add(R(("rowType", "closing"), ("bold", true), ("indent", 0), ("vendorNo", c.Vend.No), ("description", $"{c.Name} 合计"),
                    ("remainingAmount", t), ("currency", cur), ("asOf", D(end))));
                grand[cur] = grand.GetValueOrDefault(cur) + t;
            }
        }
        foreach (var (cur, t) in grand.OrderBy(t => t.Key))
            rows.Add(R(("rowType", "total"), ("bold", true), ("indent", 0), ("description", lcy || cur == "" ? "总计（本位币）" : $"总计（{cur}）"),
                ("remainingAmount", t), ("currency", cur), ("asOf", D(end))));
        var r = List(rows, q, ["description", "documentNo", "vendorNo"]);
        var ids = VendorsFor(gl, q).Select(c => c.Id).ToHashSet();
        ((Row)r["totals"]!)["remainingLcy"] = gl.CvOf(CvSide.Vendor).Where(e => e.Date <= end && ids.Contains(e.ContactId)).Sum(e => gl.RemainingLcyAt(e, end));
        return r;
    }

    // ---------- 供应商 - 试算平衡 (Vendor - Trial Balance, BC report 329) ----------

    /// vendor-trial-balance?from=&to=&vendor=&postingGroup=: per vendor (LCY) the balance before the period, the period's debit
    /// (payments, credit memos, gains) and credit (invoices, losses), the ending balance; and the same from the start of the
    /// fiscal year (1 January of the period's year) to the period's end. Vendors with nothing to show are left out.
    static object VendorTrialBalance(GlBook gl, IQueryCollection q)
    {
        DateTime from = Date(q, "from") ?? DateTime.MinValue, to = Date(q, "to") ?? DateTime.MaxValue;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var fy = new DateTime((to == DateTime.MaxValue ? gl.WorkDate : to).Year, 1, 1);
        if (from != DateTime.MinValue && from < fy) fy = new DateTime(from.Year, 1, 1);
        var rows = new List<Row>();
        foreach (var c in VendorsFor(gl, q))
        {
            var dtl = gl.DtlEntries.Where(x => x.Side == CvSide.Vendor && x.ContactId == c.Id && Moves(x)).ToList();
            if (dtl.Count == 0) continue;
            decimal Bal(DateTime before) => dtl.Where(x => x.Date < before).Sum(x => x.AmountLcy);
            (decimal Dr, decimal Cr) Move(DateTime a, DateTime b)
            {
                var m = dtl.Where(x => x.Date >= a && x.Date <= b).ToList();
                return (m.Where(x => x.AmountLcy > 0).Sum(x => x.AmountLcy), -m.Where(x => x.AmountLcy < 0).Sum(x => x.AmountLcy));
            }
            var begin = Bal(from);
            var (dr, cr) = Move(from, to);
            var ytdBegin = Bal(fy);
            var (ydr, ycr) = Move(fy, to);
            if (begin == 0 && dr == 0 && cr == 0 && ytdBegin == 0 && ydr == 0 && ycr == 0) continue;
            rows.Add(R(("no", c.Vend.No), ("name", c.Name), ("postingGroup", c.VendorGroup), ("currency", c.Currency),
                ("periodBeginBalance", begin), ("periodDebit", dr), ("periodCredit", cr), ("periodEndBalance", begin + dr - cr),
                ("ytdBeginBalance", ytdBegin), ("ytdDebit", ydr), ("ytdCredit", ycr), ("ytdEndBalance", ytdBegin + ydr - ycr),
                ("from", from == DateTime.MinValue ? null : D(from)), ("to", to == DateTime.MaxValue ? null : D(to)), ("fiscalYearStart", D(fy))));
        }
        return List(rows, q, ["no", "name"], "periodBeginBalance", "periodDebit", "periodCredit", "periodEndBalance", "ytdBeginBalance", "ytdDebit", "ytdCredit", "ytdEndBalance");
    }

    // ---------- 供应商 - 明细试算平衡 (Vendor - Detail Trial Balance, BC report 304) ----------

    /// vendor-detail-trial-balance?from=&to=&vendor=&amountsInLcy=&excludeBalanceOnly=: per vendor a heading, the balance before the
    /// period (LCY), every ledger entry posted in the period and every discount, tolerance or exchange gain / loss posted on its
    /// entries in the period (BC prints these as adjustments), with the running LCY balance, and the ending balance; at the end the
    /// total of the vendors' ending balances. 金额 is in the entry's currency unless amountsInLcy; 余额（本位币） always LCY.
    /// excludeBalanceOnly leaves out vendors with no movement in the period.
    static object VendorDetailTrialBalance(GlBook gl, IQueryCollection q)
    {
        DateTime from = Date(q, "from") ?? DateTime.MinValue, to = Date(q, "to") ?? DateTime.MaxValue;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var lcy = Bool(q, "amountsInLcy") == true;
        var balanceOnly = Bool(q, "excludeBalanceOnly") == true;
        var rows = new List<Row>();
        decimal total = 0;
        foreach (var c in VendorsFor(gl, q))
        {
            var all = gl.CvOf(CvSide.Vendor).Where(e => e.ContactId == c.Id).ToDictionary(e => e.No);
            var dtl = gl.DtlEntries.Where(x => x.Side == CvSide.Vendor && x.ContactId == c.Id && Moves(x)).ToList();
            var begin = dtl.Where(x => x.Date < from).Sum(x => x.AmountLcy);
            var moves = dtl.Where(x => x.Date >= from && x.Date <= to).OrderBy(x => x.Date).ThenBy(x => x.No).ToList();
            if (moves.Count == 0 && (balanceOnly || begin == 0)) continue;
            var period = from == DateTime.MinValue && to == DateTime.MaxValue ? "" : $"{(from == DateTime.MinValue ? "" : D(from))}..{(to == DateTime.MaxValue ? "" : D(to))}";
            rows.Add(R(("rowType", "heading"), ("bold", true), ("indent", 0), ("vendorNo", c.Vend.No), ("description", $"{c.Vend.No} {c.Name}"),
                ("currency", c.Currency), ("period", period)));
            rows.Add(R(("rowType", "opening"), ("bold", false), ("indent", 1), ("vendorNo", c.Vend.No), ("description", "期初余额"),
                ("postingDate", from == DateTime.MinValue ? null : D(from.AddDays(-1))), ("balanceLcy", begin)));
            var bal = begin;
            foreach (var x in moves)
            {
                var e = all[x.EntryNo];
                bal += x.AmountLcy;
                var initial = x.Type == DtlType.InitialEntry;
                rows.Add(R(("rowType", "entry"), ("bold", false), ("indent", 1), ("vendorNo", c.Vend.No), ("postingDate", D(x.Date)),
                    ("documentType", initial ? e.DocType.Text() : x.Type.Text()), ("documentNo", x.DocNo),
                    ("description", initial ? e.Description : $"{x.Type.Text()}：{e.DocType.Text()} {e.DocNo}" + (x.Unapplied ? "（撤销核销）" : "")),
                    ("amount", lcy ? x.AmountLcy : x.Amount), ("currency", lcy ? "" : x.Currency), ("amountLcy", x.AmountLcy), ("balanceLcy", bal),
                    ("dueDate", initial && e.DocType != CvDocType.Payment ? D(e.DueDate) : null), ("entryNo", e.No), ("dtlEntryNo", x.No)));
            }
            rows.Add(R(("rowType", "closing"), ("bold", true), ("indent", 1), ("vendorNo", c.Vend.No), ("description", "期末余额"),
                ("postingDate", to == DateTime.MaxValue ? null : D(to)), ("balanceLcy", bal)));
            total += bal;
        }
        if (rows.Count > 0) rows.Add(R(("rowType", "total"), ("bold", true), ("indent", 0), ("description", "合计（各供应商期末余额）"), ("balanceLcy", total)));
        var r = List(rows, q, ["description", "documentNo", "vendorNo"]);
        var t = (Row)r["totals"]!;
        t["balanceLcy"] = total;
        t["netChangeLcy"] = rows.Where(x => (string?)x["rowType"] == "entry").Sum(x => (decimal)x["amountLcy"]!);
        return r;
    }

    // ---------- 暂挂付款 (Payments on Hold, BC report 319) ----------

    /// vendor-payments-on-hold?from=&to=&vendor=: open vendor ledger entries with 暂挂 set, by due date (from / to filter the due date).
    static object VendorPaymentsOnHold(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var who = Str(q, "vendor") is { } no ? VendorByNo(gl, no).Id : (int?)null;
        var rows = gl.CvOf(CvSide.Vendor).Where(e => e.Open && e.OnHold != "" && (who == null || e.ContactId == who)
                && (from == null || e.DueDate >= from) && (to == null || e.DueDate <= to))
            .OrderBy(e => e.DueDate).ThenBy(e => e.No)
            .Select(e =>
            {
                var c = gl.M.ContactById(e.ContactId);
                return R(("entryNo", e.No), ("dueDate", D(e.DueDate)), ("postingDate", D(e.Date)), ("documentType", e.DocType.Text()), ("documentNo", e.DocNo),
                    ("docPage", DocPage(gl.Doc(e.DocNo))), ("description", e.Description), ("vendorNo", c?.Vend.No), ("vendorName", c?.Name), ("onHold", e.OnHold),
                    ("currency", e.Currency), ("remainingAmount", e.Remaining), ("remainingAmountLcy", e.RemainingLcy));
            });
        return List(rows, q, ["documentNo", "vendorNo", "vendorName", "description", "onHold"], "remainingAmountLcy");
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
