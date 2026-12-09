using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// One line of a posted voucher / payment document as it was entered: 科目类型 + 编号 / 名称,
/// 借方 / 贷方 in LCY, the amount in the line's currency, 摘要, 核销到, 增值税组 and dimensions.
public record EnteredLine(LineAccountType Type, string No, string Name, string? Href, decimal Debit, decimal Credit, string Memo,
    string Currency, decimal Amount, string AppliesTo, string Vat, string? Dept, string? Project);

public partial class GlBook
{
    /// The lines of a posted voucher / payment document as entered.
    public List<EnteredLine> EnteredLines(GlDoc d)
    {
        if (d.Kind != GlKind.Journal) return [];
        var cvs = CvEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No).ToList();
        return FromDocLines(d, cvs);
    }

    List<EnteredLine> FromDocLines(GlDoc d, List<CvEntry> cvs)
    {
        var rows = new List<EnteredLine>();
        foreach (var l in d.Lines)
        {
            var dmc = l.Debit - l.Credit;
            var cv = cvs.FirstOrDefault(x => x.AccountId == l.AccountId && x.AmountLcy == dmc
                && (l.AccType == null || (l.AccType == LineAccountType.Customer) == (x.Side == CvSide.Customer)));
            var bankAcc = l.BankAccountId != 0 ? M.BankById(l.BankAccountId) : l.BankCode != null ? M.BankAccounts.FirstOrDefault(b => b.Code == l.BankCode) : null;
            var (t, no) = l.AccType is { } at ? (at, at == LineAccountType.Bank && bankAcc != null ? bankAcc.Code : l.AccNo ?? "")
                : bankAcc != null ? (LineAccountType.Bank, bankAcc.Code)
                : cv != null ? (cv.Side == CvSide.Customer ? LineAccountType.Customer : LineAccountType.Vendor, M.ContactById(cv.ContactId)?.Name ?? "")
                : (LineAccountType.GL, M.Code(l.AccountId) ?? "");
            if (t is not (LineAccountType.Customer or LineAccountType.Vendor)) cv = null;
            if (cv != null) cvs.Remove(cv);
            var (currency, amount) = t == LineAccountType.Bank && bankAcc != null && bankAcc.Currency is { Length: > 0 } bc ? (bc, l.BankAmount)
                : cv is { Currency.Length: > 0 } ? (cv.Currency, cv.Amount) : ("", dmc);
            var vat = l.VatPostingType is { } pt ? $"{pt.Text()} {M.TaxLabels(l.TaxIds)}" : "";
            rows.Add(Entered(t, no, dmc, currency, amount, l.Memo, cv == null ? "" : AppliedBy(cv, d.No), vat, l.Dept, l.Project, l.AccountId, bankAcc));
        }
        return rows;
    }

    EnteredLine Entered(LineAccountType t, string no, decimal lcy, string currency, decimal amount, string memo, string applies, string vat, string? dept, string? project,
        int accountId, BankAccount? bankAcc)
    {
        var c = t is LineAccountType.Customer or LineAccountType.Vendor ? M.Contacts.FirstOrDefault(x => x.Name == no) : null;
        var b = t == LineAccountType.Bank ? (bankAcc ?? M.BankAccounts.FirstOrDefault(x => x.Code == no)) : null;
        var a = t == LineAccountType.GL ? (M.Acc(accountId) ?? M.Accounts.FirstOrDefault(x => x.Code == no)) : null;
        var resolvedNo = t == LineAccountType.GL && a != null ? a.Code : t == LineAccountType.Bank && b != null ? b.Code : no;
        var (name, href) = t switch
        {
            LineAccountType.Customer => (no, c == null ? null : $"/ar/customers/{c.Id}"),
            LineAccountType.Vendor => (no, c == null ? null : $"/ap/vendors/{c.Id}"),
            LineAccountType.Bank => (b?.Name ?? "", b == null ? $"/bank/accounts/{Uri.EscapeDataString(resolvedNo)}" : $"/bank/accounts/{b.Id}"),
            _ => (a?.Name ?? "", (string?)null)
        };
        return new EnteredLine(t, resolvedNo, name, href, lcy > 0 ? lcy : 0, lcy < 0 ? -lcy : 0, memo, currency, amount, applies, vat, dept, project);
    }

    /// The documents a customer / vendor entry was applied to by the document that posted it (applications still in force).
    string AppliedBy(CvEntry e, string docNo) => string.Join("、", DtlOf(e)
        .Where(x => x.Type == DtlType.Application && !x.Unapplied && x.DocNo == docNo && x.AppliedEntryNo != 0)
        .Select(x => Cv(e.Side, x.AppliedEntryNo).DocNo).Distinct());
}
