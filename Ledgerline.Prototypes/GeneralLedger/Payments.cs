namespace Ledgerline.Prototypes.GeneralLedger;

/// 建议供应商付款 (Suggest Vendor Payments): see GlBook.SuggestVendorPayments. StartingDocNo: the first line's document no.
/// (one per line, counting up); blank = the batch's number series.
public record SuggestReq(DateTime LastPaymentDate, DateTime PostingDate, string? Bank = null, bool FindPaymentDiscounts = true,
    bool SummarizePerVendor = false, List<string>? Vendors = null, decimal? AvailableAmount = null, string? StartingDocNo = null);

public partial class GlBook
{
    /// Runs inside the next document posting, after its lines (same register and transaction): ledger entries and applications.
    Action<GlDoc>? _hook;

    /// What a payment made on a date would settle of an entry: the remaining amount less the payment discount still possible.
    public decimal DueOn(CvEntry e, DateTime date) =>
        Math.Abs(e.Remaining) - (e.PmtDiscDate is { } dd && date <= dd ? Math.Abs(e.RemPmtDiscPossible) : 0);

    /// The vendor / customer ledger entries the unposted journal lines will apply to: marked entries (Applies-to ID) and the open
    /// entries of an Applies-to Doc. No. of the line's account.
    public HashSet<(CvSide, int)> AppliedInJournals()
    {
        var set = new HashSet<(CvSide, int)>();
        foreach (var l in Batches.SelectMany(b => b.Lines).Where(l => l.AccType is JnlAccType.Customer or JnlAccType.Vendor))
        {
            var side = l.AccType == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
            foreach (var n in l.AppliesToEntries) set.Add((side, n));
            if (l.AppliesToDocNo is { Length: > 0 } adn && M.Contacts.FirstOrDefault(c => c.Name == l.AccNo) is { } c)
                foreach (var e in CvEntries.Where(e => e.Side == side && e.ContactId == c.Id && e.DocNo == adn && e.Open)) set.Add((side, e.No));
        }
        return set;
    }

    /// BC's IncStr: the number at the end of a code plus one, keeping its width (PV00009 → PV00010).
    static string IncStr(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^(.*?)(\d+)$");
        if (!m.Success) throw new UiFieldException("startingDocNo", $"起始单据号 {s} 末尾要有数字（BC：IncStr）");
        var n = (long.Parse(m.Groups[2].Value) + 1).ToString();
        return m.Groups[1].Value + n.PadLeft(m.Groups[2].Value.Length, '0');
    }

    /// 建议供应商付款 (Suggest Vendor Payments, BC report 393): fills a payment journal batch with lines applied to open vendor
    /// invoices (and other entries we owe) due by the last payment date, or, with 发现付款折扣, whose payment discount date falls
    /// between the posting date and the last payment date. Skipped: entries on hold (暂挂), entries another unposted journal line
    /// already applies to, entries posted after the posting date, and (with a foreign-currency bank) other currencies. Each line is
    /// in the entry's currency, its amount the remaining amount less the discount still possible on the posting date, balanced by
    /// the bank. Per entry the line applies by Applies-to Doc. No.; 汇总每个供应商 makes one line per vendor and currency that applies
    /// by Applies-to ID to the entries and to the vendor's open credits (payments, credit memos), netted. Lines go by vendor no., then
    /// due date. Document numbers: one per line (BC with New Doc. No. per Line), from the starting document no. counting up (blank =
    /// the batch's number series). Oldest due first within the available amount (LCY) when one is given.
    public List<JournalLine> SuggestVendorPayments(string batch, SuggestReq r) => Atomic(() =>
    {
        var b = Batch(batch, create: true, template: "付款");
        if (b.Template != "付款") throw new ArgumentException($"日记账批 {batch} 不是付款日记账（模板 {b.Template}）");
        if (!InRange(r.PostingDate)) throw new UiFieldException("postingDate", $"过账日期 {r.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var bank = Bank(r.Bank);
        var already = AppliedInJournals();
        bool Free(CvEntry e) => e.OnHold == "" && !already.Contains((CvSide.Vendor, e.No)) && e.Date <= r.PostingDate;
        var due = CvEntries.Where(e => e.Side == CvSide.Vendor && e.Open && e.Remaining < 0 && Free(e)
                && (r.Vendors == null || r.Vendors.Count == 0 || r.Vendors.Contains(M.ContactById(e.ContactId)!.Name))
                && M.ContactById(e.ContactId)!.Vend.Blocked is not (PartyBlocked.All or PartyBlocked.Payment)
                && (bank.Currency == "" || bank.Currency == e.Currency)
                && (e.DueDate <= r.LastPaymentDate
                    || r.FindPaymentDiscounts && e.PmtDiscDate is { } dd && dd >= r.PostingDate && dd <= r.LastPaymentDate && e.RemPmtDiscPossible != 0))
            .OrderBy(e => e.DueDate).ThenBy(e => e.No).ToList();
        var left = r.AvailableAmount;
        var picked = new List<(CvEntry E, decimal Amount)>();
        foreach (var e in due)
        {
            var amt = DueOn(e, r.PostingDate);
            var lcy = ToLcy(amt, RateAt(e.Currency, r.PostingDate));
            if (left is { } l && lcy > l) continue;
            left -= lcy;
            picked.Add((e, amt));
        }
        var saved = b.Lines.ToList();
        var counters = Batches.Where(x => x.Template == b.Template).Select(x => (x, x.LastNo, x.LastLineNo)).ToList();
        OnUndo(() => { b.Lines.Clear(); b.Lines.AddRange(saved); foreach (var (x, no, line) in counters) { x.LastNo = no; x.LastLineNo = line; } });
        var added = new List<JournalLine>();
        string? docNo = null;
        string NextDoc() => docNo = docNo == null ? (string.IsNullOrWhiteSpace(r.StartingDocNo) ? NextJournalNo(b) : r.StartingDocNo.Trim())
            : string.IsNullOrWhiteSpace(r.StartingDocNo) ? NextJournalNo(b) : IncStr(docNo);
        var groups = picked.GroupBy(p => p.E.ContactId).OrderBy(g => M.ContactById(g.Key)!.Vend.No, StringComparer.Ordinal);
        foreach (var vg in groups)
        {
            var c = M.ContactById(vg.Key)!;
            var lines = r.SummarizePerVendor ? vg.GroupBy(p => p.E.Currency).Select(g => g.ToList()).ToList() : vg.Select(p => new List<(CvEntry E, decimal Amount)> { p }).ToList();
            foreach (var g in lines)
            {
                var e0 = g[0].E;
                var nos = g.Select(x => x.E.No).ToList();
                var amount = g.Sum(x => x.Amount);
                if (r.SummarizePerVendor)
                {
                    // Open credit entries (prepayments, credit memos) of the vendor in the currency are netted.
                    var credits = CvEntries.Where(e => e.Side == CvSide.Vendor && e.ContactId == c.Id && e.Open && e.Remaining > 0 && e.Currency == e0.Currency && Free(e)).ToList();
                    nos.AddRange(credits.Select(e => e.No));
                    amount -= credits.Sum(e => e.Remaining);
                    if (amount <= 0) continue;
                }
                var single = g.Count == 1 && !r.SummarizePerVendor;
                var l = AddJournalLine(batch, new JournalLineReq(r.PostingDate, CvDocType.Payment.Text(), NextDoc(), null, "vendor", c.Name,
                    g.Count == 1 ? $"付 {e0.DocNo}" : $"付 {c.Name} {g.Count} 张发票", amount, "bank", bank.Code, CurrencyCode: e0.Currency,
                    AppliesToDocNo: single ? e0.DocNo : null, AppliesToEntries: single ? null : nos));
                added.Add(l);
            }
        }
        return added;
    });

    /// 工作日期 (Work Date): today, kept inside the allowed posting period (the pages' default "as of" date).
    public DateTime WorkDate => DateTime.Today > AllowTo ? AllowTo : DateTime.Today < AllowFrom ? AllowFrom : DateTime.Today;
}
