namespace Ledgerline.Domain.GeneralLedger;

// Voucher document (in place of BC's General Journal): saved as a draft (Unposted) first, edited, then posted through GlOps.Post as one
// ordinary voucher (GlKind.Journal) - the same posting the MCP accounting voucher uses, so periods, balance, posting accounts, approval and
// posted-by stay one pipeline. Like the inventory documents, the draft keeps its own number; the posted voucher gets JV-.

public enum VoucherStatus { Open, Posted }

/// Voucher document: date, description, optional reason code, and lines the accountant enters (account, description, debit or credit, department, project).
public class VoucherDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; }
    /// Document date (blank = the posting date).
    public DateTime? DocumentDate { get; set; }
    public string? ReasonCode { get; set; }
    /// Description; a line without its own description posts with it.
    public string Memo { get; set; } = "";
    public VoucherStatus Status { get; set; }
    /// The ordinary voucher it posted (blank while open).
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted document this draft corrects (its posting first reverses it); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    /// VAT date (blank = the posting date); department / project of the voucher: a line without its own takes them when it posts.
    public DateTime? VatDate { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public List<VoucherLine> Lines { get; set; } = new();
}

/// One line of a voucher document: an account line (AccountId) or a bank account line (BankAccountId, the account is set by the bank account posting group); an account line can carry tax (input / output, tax codes, tax base)
/// or be allocated to several accounts (Allocations, when the module feature switch "Allocations" is on).
public class VoucherLine
{
    public int LineNo { get; set; }
    public int AccountId { get; set; }
    /// Bank account line: bank account system id (0 = account line).
    public int BankAccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Line with tax: input (Purchase) / output (Sale); null = no tax.
    public VatEntryType? TaxType { get; set; }
    public List<int> TaxIds { get; set; } = new();
    /// Tax base of a full-amount tax line (empty = not given separately).
    public decimal? VatBaseAmount { get; set; }
    public List<VoucherAlloc> Allocations { get; set; } = new();
}

/// One share of an allocation: account, percentage, department, project.
public class VoucherAlloc
{
    public int AccountId { get; set; }
    public decimal Percent { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public override string ToString() => $"#{AccountId} {Percent:0.##}%{(Dept == null ? "" : " " + Dept)}{(Project == null ? "" : " " + Project)}";
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IVoucherTable Vouchers { get; set; } = new Ledgerline.Domain.Tables.MemVoucherTable();
}

/// Bank = bank account code (if filled in it is a bank account line, and Account is not used); TaxType = purchase / sale (input / output) carries tax; Taxes = tax codes;
/// VatBaseAmount = tax base of a full-amount tax line; Allocations = allocation (account, %, department, project).
public record VoucherLineReq(string Account, decimal Debit, decimal Credit, string? Description = null, string? Dept = null, string? Project = null,
    string? Bank = null, string? TaxType = null, List<string>? Taxes = null, decimal? VatBaseAmount = null, List<AllocReq>? Allocations = null);
public record VoucherReq(DateTime Date, string? Memo = null, string? ReasonCode = null, List<VoucherLineReq>? Lines = null,
    DateTime? VatDate = null, string? Dept = null, string? Project = null, DateTime? DocumentDate = null, int? Version = null);

public static class VoucherOps
{
    static string Table => L.T("Voucher document");
    const string Prefix = "GV";

    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string StatusText(this VoucherStatus s) => s == VoucherStatus.Open ? L.T("Not posted") : L.T("Posted");

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines. Debits and credits
    /// need not agree yet, and a line may still lack its account or amount (the page saves while the accountant types);
    /// all of that is checked when it posts.
    public static VoucherDoc SaveVoucher(BcMaster m, string? no, VoucherReq r)
    {
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var lines = Lines(m, r.Lines ?? []);

        VoucherDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            d = new VoucherDoc { Id = m.NextId(), No = $"{Prefix}-{m.Vouchers.NextSeq(Prefix):000}" };
            m.Vouchers.Add(d);
        }
        else
        {
            d = OpenVoucher(m, no);
            DraftVersion.Check(d.Version, r.Version);
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.ReasonCode = r.ReasonCode;
        d.Memo = r.Memo?.Trim() ?? "";
        d.VatDate = r.VatDate?.Date;
        d.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        d.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, Table, d.No);
        else { d.Version++; DraftLog.Changed(m, Table, d.No, before, d); }
        return d;
    }

    static List<VoucherLine> Lines(BcMaster m, List<VoucherLineReq> req)
    {
        var lines = new List<VoucherLine>();
        foreach (var (l, n) in req.Select((l, i) => (l, i + 1)))
        {
            // A draft may leave the account unpicked (0) and the amount unfilled; they are checked at posting (PostReq).
            // Bank account line: records the bank account, not an account (the account is set by the bank account posting group).
            var bank = string.IsNullOrWhiteSpace(l.Bank) ? null
                : m.BankAccounts.FirstOrDefault(b => b.Code == l.Bank.Trim()) ?? throw new ArgumentException(L.T("Line {0}: bank account not found: {1}", n, l.Bank));
            var acc = bank != null || string.IsNullOrWhiteSpace(l.Account) ? 0 : m.AccByCode(l.Account.Trim());
            if (l.Debit < 0 || l.Credit < 0) throw new ArgumentException(L.T("Line {0}: debit and credit cannot be negative", n));
            if (l.Debit > 0 && l.Credit > 0) throw new ArgumentException(L.T("Line {0}: enter either debit or credit, not both", n));
            var taxIds = new List<int>();
            foreach (var code in (l.Taxes ?? []).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var t = m.TaxByCode(code.Trim());
                if (!taxIds.Contains(t.Id)) taxIds.Add(t.Id);
            }
            static string? Dim(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            lines.Add(new VoucherLine
            {
                LineNo = n, AccountId = acc, BankAccountId = bank?.Id ?? 0, Debit = l.Debit, Credit = l.Credit,
                Description = l.Description?.Trim() ?? "",
                Dept = Dim(l.Dept), Project = Dim(l.Project),
                TaxType = VatText.ParsePostingType(string.IsNullOrWhiteSpace(l.TaxType) ? null : l.TaxType.Trim()),
                TaxIds = taxIds, VatBaseAmount = l.VatBaseAmount,
                Allocations = (l.Allocations ?? []).Select(a => new VoucherAlloc
                {
                    AccountId = string.IsNullOrWhiteSpace(a.Account) ? 0 : m.AccByCode(a.Account.Trim()), Percent = a.Percent,
                    Dept = Dim(a.Dept), Project = Dim(a.Project)
                }).ToList()
            });
        }
        return lines;
    }

    static VoucherDoc OpenVoucher(BcMaster m, string no)
    {
        var d = m.Vouchers.ByNo(no) ?? throw new ArgumentException(L.T("Voucher not found: {0}", no));
        if (d.Status != VoucherStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    public static VoucherDoc DeleteVoucher(BcMaster m, string no)
    {
        var d = OpenVoucher(m, no);
        m.Vouchers.Remove(d);
        DraftLog.Deleted(m, Table, d.No);
        return d;
    }

    /// The ordinary voucher an open draft posts as ("manual", the same request the MCP accounting voucher builds). Used for the approval
    /// check before posting and for the posting itself. Balance, posting accounts and the posting window are checked
    /// by GlOps.Post / GlBook.Post.
    public static DocReq PostReq(BcMaster m, string no)
    {
        var d = OpenVoucher(m, no);
        if (d.Lines.Count < 2) throw new ArgumentException(L.T("A journal voucher needs at least 2 entry lines"));
        // Not checked when saving a draft, but must be checked before posting: every line has an account, and only one of debit or credit is filled in, above 0.
        foreach (var l in d.Lines)
        {
            if (l.AccountId == 0 && l.BankAccountId == 0) throw new ArgumentException(L.T("Line {0}: select an account or a bank account", l.LineNo));
            if (l.Debit < 0 || l.Credit < 0) throw new ArgumentException(L.T("Line {0}: debit and credit cannot be negative", l.LineNo));
            if (l.Debit > 0 && l.Credit > 0) throw new ArgumentException(L.T("Line {0}: enter either debit or credit, not both", l.LineNo));
            if (l.Debit == 0 && l.Credit == 0) throw new ArgumentException(L.T("Line {0}: enter a debit or credit amount greater than 0", l.LineNo));
            // A bank account line only records the bank account when posting: tax and allocation on it have no effect, so they are not accepted.
            if (l.BankAccountId != 0 && (l.TaxType != null || l.TaxIds.Count > 0 || l.Allocations.Count > 0))
                throw new ArgumentException(L.T("Line {0} is a bank account line: it cannot carry tax or allocation", l.LineNo));
            if (l.TaxType == null && l.TaxIds.Count > 0) throw new ArgumentException(L.T("Line {0} has a tax type: choose input or output", l.LineNo));
            if (l.TaxType != null && l.TaxIds.Count == 0) throw new ArgumentException(L.T("Line {0} is a tax line: select a tax type", l.LineNo));
            if (l.TaxType != null && l.Allocations.Count > 0) throw new ArgumentException(L.T("Line {0}: a tax line cannot be allocated", l.LineNo));
            if (l.Allocations.FirstOrDefault(a => a.AccountId == 0) != null) throw new ArgumentException(L.T("Line {0}: every allocation share needs an account", l.LineNo));
        }
        var memo = d.Memo == "" ? null : d.Memo;
        var lines = d.Lines.Select(l => l.BankAccountId != 0
            ? new LineReq(null, 0, 0, null, null, l.Debit, l.Credit, l.Description == "" ? memo : l.Description, Dept: l.Dept, Project: l.Project,
                Bank: m.BankById(l.BankAccountId)?.Code ?? throw new ArgumentException(L.T("Line {0}: the bank account no longer exists", l.LineNo)))
            : new LineReq(null, 0, 0, null, m.Code(l.AccountId), l.Debit, l.Credit,
                l.Description == "" ? memo : l.Description, Dept: l.Dept, Project: l.Project,
                Allocations: l.Allocations.Count == 0 ? null
                    : l.Allocations.Select(a => new AllocReq(m.Code(a.AccountId) ?? throw new ArgumentException(L.T("Line {0}: the allocation account no longer exists", l.LineNo)),
                        a.Percent, a.Dept, a.Project)).ToList(),
                Taxes: l.TaxType == null ? null
                    : l.TaxIds.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))).ToList(),
                VatBaseAmount: l.TaxType == null ? null : l.VatBaseAmount,
                GenPostingType: l.TaxType switch { VatEntryType.Purchase => "purchase", VatEntryType.Sale => "sale", _ => null })).ToList();
        return new DocReq("manual", d.Date, null, null, null, lines, Dept: d.Dept, Project: d.Project, ReasonCode: d.ReasonCode, VatDate: d.VatDate,
            DocumentDate: d.DocumentDate);
    }

    /// Post as one ordinary voucher through GlOps.Post.
    public static VoucherDoc PostVoucher(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenVoucher(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostVoucher(gl, no));
        var posted = GlOps.Post(gl, PostReq(m, no));
        posted.Origin = $"{Table} {d.No}";
        d.PostedDocNo = posted.No;
        d.Status = VoucherStatus.Posted;
        return d;
    }
}
