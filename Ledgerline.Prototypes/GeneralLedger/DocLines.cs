namespace Ledgerline.Prototypes.GeneralLedger;

/// One line of a posted journal-type document as it was entered (BC's posted journal line): 科目类型 + 编号 / 名称,
/// 借方 / 贷方 in LCY, the amount in the line's currency, 摘要, 核销到, 增值税组 and dimensions.
public record EnteredLine(JnlAccType Type, string No, string Name, string? Href, decimal Debit, decimal Credit, string Memo,
    string Currency, decimal Amount, string AppliesTo, string Vat, string? Dept, string? Project);

public partial class GlBook
{
    /// The lines of a posted journal document as entered. A document posted from a journal batch shows its posted journal lines
    /// (a line with a balancing account gives two rows); any other journal document shows its own lines, with the account type
    /// recorded at posting or, on an older book, worked out from what the line wrote (bank line → bank account; receivables /
    /// payables line with a customer / vendor ledger entry of the same amount → that customer / vendor; else the G/L account).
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
            rows.Add(Row(p.AccType, p.AccNo, lcyMain, p.Amount, main.Cv, p, vat));
            if (bal != null) rows.Add(Row(p.BalType!.Value, p.BalNo!, -lcyMain, -p.Amount, bal.Value.Cv, p, ""));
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
            var cv = cvs.FirstOrDefault(x => x.AccountId == l.AccountId && x.AmountLcy == dmc
                && (l.AccType == null || (l.AccType == JnlAccType.Customer) == (x.Side == CvSide.Customer)));
            var (t, no) = l.AccType is { } at ? (at, l.AccNo ?? "")
                : l.BankCode != null ? (JnlAccType.Bank, l.BankCode)
                : cv != null ? (cv.Side == CvSide.Customer ? JnlAccType.Customer : JnlAccType.Vendor, M.ContactById(cv.ContactId)?.Name ?? "")
                : (JnlAccType.GL, M.Code(l.AccountId) ?? "");
            if (t is not (JnlAccType.Customer or JnlAccType.Vendor)) cv = null;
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
