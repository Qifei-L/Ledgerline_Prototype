namespace Ledgerline.Prototypes.GeneralLedger;

/// One line of a posted journal-type document as it was entered (BC's posted journal line): 科目类型 + 编号 / 名称,
/// 借方 / 贷方 in LCY, the amount in the line's currency, 摘要, 核销到, 增值税组 and dimensions.
public record EnteredLine(JnlAccType Type, string No, string Name, string? Href, decimal Debit, decimal Credit, string Memo,
    string Currency, decimal Amount, string AppliesTo, string Vat, string? Dept, string? Project);

/// A G/L entry of a posted journal document that no entered line explains: what posting added (realized / unrealized FX on an
/// application, payment discount and tolerance, rounding, VAT, unrealized VAT realized, ...), with why.
public record SystemLine(int EntryNo, int AccountId, decimal Debit, decimal Credit, string Reason, string? Dept, string? Project);

public partial class GlBook
{
    /// 单据类型 of a posted document as BC names it: a journal-posted document takes its journal lines' Document Type (付款, 退款,
    /// 发票, 贷项通知单, ...), else its customer / vendor entry's; a journal document with none is 普通凭证.
    public string DocTypeText(GlDoc? d)
    {
        if (d == null) return "";
        if (d.Kind != GlKind.Journal) return d.Kind.Text();
        var t = PostedJournals.FirstOrDefault(p => p.RegisterNo == d.RegisterNo && p.DocNo == d.No && p.Date == d.Date && p.DocType != "")?.DocType;
        if (t is { Length: > 0 })
            try { if (CvText.ParseDocType(t) is var ct && ct != CvDocType.None) return ct.Text(); } catch (ArgumentException) { return t; }
        var cv = CvEntries.FirstOrDefault(e => e.DocId == d.Id && e.DocNo == d.No && e.ReversalOfNo == 0 && e.DocType != CvDocType.None);
        return cv?.DocType.Text() ?? d.Kind.Text();
    }

    /// The G/L entries of a posted journal document (its own posting, not a reversal) that the entered lines do not account for: an
    /// entered line takes the entry of its amount (on its account when known); a G/L line split into net + VAT takes both.
    public List<SystemLine> SystemLines(GlDoc d, List<EnteredLine> entered)
    {
        if (d.Kind != GlKind.Journal) return [];
        var es = Entries.Where(e => e.DocId == d.Id && e.DocNo == d.No && e.ReversalOfNo == 0).ToList();
        var used = new bool[es.Count];
        decimal Amt(GlEntry e) => e.Debit - e.Credit;
        int? AccOf(EnteredLine l) => l.Type switch
        {
            JnlAccType.GL => M.Accounts.FirstOrDefault(a => a.Code == l.No)?.Id,
            JnlAccType.Bank => M.BankAccounts.FirstOrDefault(b => b.Code == l.No)?.AccountId,
            _ => null
        };
        int Find(Func<GlEntry, bool> f) { for (var i = 0; i < es.Count; i++) if (!used[i] && f(es[i])) return i; return -1; }
        foreach (var l in entered)
        {
            var amt = l.Debit - l.Credit;
            var acc = AccOf(l);
            var k = Find(e => Amt(e) == amt && (acc == null || e.AccountId == acc));
            if (k < 0 && acc != null) k = Find(e => Amt(e) == amt);
            if (k >= 0) { used[k] = true; continue; }
            // Net on the line's account, the rest (VAT) on another.
            if (acc == null) continue;
            k = Find(e => e.AccountId == acc && Math.Sign(Amt(e)) == Math.Sign(amt) && Math.Abs(Amt(e)) < Math.Abs(amt));
            if (k < 0) continue;
            used[k] = true;
            var rest = amt - Amt(es[k]);
            var v = Find(e => Amt(e) == rest);
            if (v >= 0) used[v] = true;
        }
        var res = new List<SystemLine>();
        for (var i = 0; i < es.Count; i++)
            if (!used[i]) res.Add(new SystemLine(es[i].No, es[i].AccountId, es[i].Debit, es[i].Credit, SystemReason(d, es[i]), es[i].Dept, es[i].Project));
        return res;
    }

    /// Why posting wrote a system entry: its memo, and for a realized FX difference the application and the two rates
    /// (e.g. 已实现汇兑损失 · 核销 PI-033：汇率 7.12 → 7.18).
    string SystemReason(GlDoc d, GlEntry e)
    {
        var memo = e.Memo;
        var fx = memo.StartsWith("已实现汇兑损失") ? "已实现汇兑损失" : memo.StartsWith("已实现汇兑收益") ? "已实现汇兑收益" : null;
        if (fx == null || memo.IndexOf('↔') is var at && at < 0) return memo;
        var other = memo[(at + 1)..].Trim();
        var mine = CvEntries.FirstOrDefault(x => x.DocId == d.Id && x.DocNo == d.No && x.ReversalOfNo == 0 && x.Currency != "" && x.Amount != 0);
        var applied = mine == null ? null : CvEntries.FirstOrDefault(x => x.Side == mine.Side && x.ContactId == mine.ContactId && x.DocNo == other && x.Amount != 0 && x.ReversalOfNo == 0);
        if (mine == null || applied == null) return $"{fx} · 核销 {other}";
        decimal Rate(CvEntry x) => Math.Round(x.AmountLcy / x.Amount, 6);
        return $"{fx} · 核销 {other}：汇率 {Rate(applied):0.######} → {Rate(mine):0.######}";
    }

    /// The lines of a posted journal document as entered. A document posted from a journal batch shows its posted journal lines
    /// (a line with a balancing account gives two rows); any other journal document shows its own lines, with the account type
    /// recorded at posting.
    public List<EnteredLine> EnteredLines(GlDoc d)
    {
        if (d.Kind != GlKind.Journal) return [];
        var cvs = CvEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No).ToList();
        var banks = BankEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No && e.ReversalOfNo == 0).ToList();
        var posted = PostedJournals.Where(p => p.RegisterNo == d.RegisterNo && p.DocNo == d.No && p.Date == d.Date).ToList();
        return posted.Count > 0 ? FromJournal(d, posted, cvs, banks) : FromDocLines(d, cvs);
    }

    List<EnteredLine> FromJournal(GlDoc d, List<PostedJournalLine> posted, List<CvEntry> cvs, List<BankEntry> banks)
    {
        var rows = new List<EnteredLine>();
        foreach (var p in posted)
        {
            var vat = p.GenPostingType is { } pt ? $"{pt.Text()} {p.VatBus}/{p.VatProd}" : "";
            var main = Side(p.AccType, p.AccNo, p.Amount, p.Currency);
            (decimal? Lcy, CvEntry? Cv)? bal = p.HasBal ? Side(p.BalType!.Value, p.BalNo!, -p.Amount, p.Currency) : null;
            // LCY: a LCY line is its amount; a foreign-currency line takes what its customer / vendor / bank entry posted at.
            var lcyMain = main.Lcy ?? (bal?.Lcy is { } bl ? -bl : ToLcy(p.Amount, RateAt(p.Currency, p.Date)));
            // 预扣税 (WhtJournal.cs): the side that is not the vendor / customer was paid net of the WHT.
            var wht = WhtOnPostedLine(d, p);
            var partyMain = p.AccType is JnlAccType.Customer or JnlAccType.Vendor;
            rows.Add(Row(p.AccType, p.AccNo, lcyMain + (partyMain ? 0 : wht), p.Amount + (partyMain ? 0 : wht), main.Cv, p, vat));
            if (bal != null) rows.Add(Row(p.BalType!.Value, p.BalNo!, -lcyMain + (partyMain ? wht : 0), -p.Amount + (partyMain ? wht : 0), bal.Value.Cv, p, ""));
        }
        return rows;

        (decimal? Lcy, CvEntry? Cv) Side(JnlAccType t, string no, decimal amount, string cur)
        {
            switch (t)
            {
                case JnlAccType.Customer or JnlAccType.Vendor:
                    var side = t == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
                    var c = M.Contacts.FirstOrDefault(x => x.Name == no);
                    var cv = cvs.FirstOrDefault(x => x.Side == side && x.ContactId == c?.Id && x.Amount == amount);
                    if (cv != null) cvs.Remove(cv);
                    return (cv?.AmountLcy ?? (cur == "" ? amount : null), cv);
                case JnlAccType.Bank:
                    if (cur == "") return (amount, null);
                    // A foreign-currency bank keeps the line's amount; its entry has the LCY it posted at.
                    var be = Bank(no).Currency == "" ? null : banks.FirstOrDefault(x => x.Bank == no && x.Amount == amount);
                    if (be != null) banks.Remove(be);
                    return (be?.AmountLcy, null);
                case JnlAccType.GL when cur == "":
                    return (amount, null);
                default:
                    return (null, null);
            }
        }
    }

    EnteredLine Row(JnlAccType t, string no, decimal lcy, decimal amount, CvEntry? cv, PostedJournalLine p, string vat)
    {
        var applies = cv == null ? "" : p.AppliesToDocNo is { Length: > 0 } adn ? adn
            : p.AppliesToEntries.Count > 0 ? string.Join("、", p.AppliesToEntries.Select(n => Cv(cv.Side, n).DocNo).Distinct())
            : AppliedBy(cv, p.DocNo);
        var currency = t is JnlAccType.Customer or JnlAccType.Vendor || (t == JnlAccType.Bank && Bank(no).Currency != "") ? p.Currency : "";
        return Entered(t, no, lcy, currency, currency == "" ? lcy : amount, p.Description, applies, vat, p.Dept, p.Project);
    }

    List<EnteredLine> FromDocLines(GlDoc d, List<CvEntry> cvs)
    {
        var rows = new List<EnteredLine>();
        foreach (var l in d.Lines)
        {
            var dmc = l.Debit - l.Credit;
            var t = l.AccType;
            var no = t == JnlAccType.GL && string.IsNullOrEmpty(l.AccNo) ? M.Code(l.AccountId) ?? "" : l.AccNo ?? "";
            // The customer / vendor ledger entry the line wrote (for its currency and applications).
            var cv = t is JnlAccType.Customer or JnlAccType.Vendor
                ? cvs.FirstOrDefault(x => x.AccountId == l.AccountId && x.AmountLcy == dmc && (t == JnlAccType.Customer) == (x.Side == CvSide.Customer))
                : null;
            if (cv != null) cvs.Remove(cv);
            var (currency, amount) = t == JnlAccType.Bank && l.BankCode != null && Bank(l.BankCode).Currency is { Length: > 0 } bc ? (bc, l.BankAmount)
                : cv is { Currency.Length: > 0 } ? (cv.Currency, cv.Amount) : ("", dmc);
            rows.Add(Entered(t, no, dmc, currency, amount, l.Memo, cv == null ? "" : AppliedBy(cv, d.No), "", l.Dept, l.Project));
        }
        return rows;
    }

    EnteredLine Entered(JnlAccType t, string no, decimal lcy, string currency, decimal amount, string memo, string applies, string vat, string? dept, string? project)
    {
        var c = t is JnlAccType.Customer or JnlAccType.Vendor ? M.Contacts.FirstOrDefault(x => x.Name == no) : null;
        var (name, href) = t switch
        {
            JnlAccType.Customer => (no, c == null ? null : $"/ar/customers/{c.Id}"),
            JnlAccType.Vendor => (no, c == null ? null : $"/ap/vendors/{c.Id}"),
            JnlAccType.Bank => (M.BankAccounts.FirstOrDefault(b => b.Code == no)?.Name ?? "", $"/bank/accounts/{Uri.EscapeDataString(no)}"),
            _ => (M.Accounts.FirstOrDefault(a => a.Code == no)?.Name ?? "", (string?)null)
        };
        return new EnteredLine(t, no, name, href, lcy > 0 ? lcy : 0, lcy < 0 ? -lcy : 0, memo, currency, amount, applies, vat, dept, project);
    }

    /// The documents a customer / vendor entry was applied to by the document that posted it (applications still in force).
    string AppliedBy(CvEntry e, string docNo) => string.Join("、", DtlOf(e)
        .Where(x => x.Type == DtlType.Application && !x.Unapplied && x.DocNo == docNo && x.AppliedEntryNo != 0)
        .Select(x => Cv(e.Side, x.AppliedEntryNo).DocNo).Distinct());
}
