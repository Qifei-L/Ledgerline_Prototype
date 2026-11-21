using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// 供应商报表 (BC reports 321 Vendor - Balance to Date, 329 Vendor - Trial Balance, 304 Vendor - Detail Trial Balance,
// 319 Payments on Hold), read from the vendor ledger and its detailed entries, and the write that puts a vendor ledger entry
// on hold (暂挂, BC: Vendor Ledger Entry."On Hold", edited on the Vendor Ledger Entries page).
//
// Amounts keep BC's sign (an invoice is negative, a payment positive) and the page descriptions negate the balances, so
// "we owe" reads positive as on the other AP pages; debit / credit columns are positive amounts.
// The desktop's report renderer has no grouping, so the grouped reports answer flat rows with a rowType
// (heading / opening / entry / detail / closing / total) and bold / indent for the row style.
public static partial class UiData
{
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
}

/// write vendor-entry: key { entryNo }; values { onHold } (BC: the On Hold field of Vendor Ledger Entries, up to 3 characters;
/// blank releases the entry). An entry on hold is left out of 建议供应商付款 and listed by 暂挂付款.
public static class UiWriteVendorEntries
{
    public static void Register() => UiWrite.Writes["vendor-entry"] = Write;

    static object Write(GlBook gl, WriteReq r)
    {
        if (r.Op != "update") throw new UiFieldException("op", "供应商分类账分录只能修改（暂挂），不能新建或删除");
        var no = r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）");
        var e = gl.Cv(CvSide.Vendor, no);
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
            switch (k)
            {
                case "onHold":
                    gl.SetOnHold(e, r.Values.Str(k));
                    break;
                default:
                    throw new UiFieldException(k, $"供应商分类账分录上只能改「暂挂」（{k} 不能改）");
            }
        return new { record = new Dictionary<string, object?> { ["entryNo"] = e.No, ["onHold"] = e.OnHold } };
    }
}

public partial class GlBook
{
    /// 暂挂 (On Hold): a code of up to 3 characters (BC), blank = not on hold. Only an open entry can be put on hold.
    public void SetOnHold(CvEntry e, string? code)
    {
        var v = (code ?? "").Trim().ToUpperInvariant();
        if (v.Length > 3) throw new UiFieldException("onHold", "暂挂代码最多 3 个字符（BC：On Hold，例如 DSP）");
        if (v != "" && !e.Open) throw new UiFieldException("onHold", $"分录 #{e.No}（{e.DocNo}）已经结清，不用暂挂");
        e.OnHold = v;
    }
}
