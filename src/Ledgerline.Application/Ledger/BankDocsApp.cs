using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Ledger;

/// Receipt document / payment document: draft or posted. Direction is "receipt document" or "payment document"; PostedDocument is the number of the ordinary voucher it posted (null when unposted);
/// Total is the total of the line amounts; Summary is each line's party / account (for lists).
public sealed record PaymentDocView(int Id, string No, string Direction, string Date, int BankAccountId, string? Bank, string? BankCurrency,
    string? Currency, string Description, string? ExtDocNo, string? ReasonCode, string Status, string? PostedDocument,
    IReadOnlyList<PaymentLineView> Lines, decimal Total, string Summary, string? DocumentDate = null, decimal? CurrencyRate = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}

/// One line of a receipt / payment document. Type is customer / vendor / account, TypeText is customer / vendor / account (display text); Contact is the party name, Account is the account number,
/// AccountLabel is "number name"; PostedEntryNo is the customer / vendor ledger entry number this line wrote when posting (null for account lines and when unposted).
/// AppliesTo is the "apply to" this line picked; after posting, Entry is the entry this line wrote and Applied is the entries and amounts it is now applied to (including applications made later on an application document).
/// Deferral is the deferral template code picked on an account line (empty = no deferral), DeferralStart / DeferralPeriods are the start date and number of periods changed on the line (empty = per template).
public sealed record PaymentLineView(int LineNo, string Type, string TypeText, int ContactId, string? Contact, string? Account, string? AccountLabel,
    string Description, string? Dept, string? Project, decimal Amount, int? PostedEntryNo,
    IReadOnlyList<PaymentApplyView>? AppliesTo = null, CvEntry? Entry = null, IReadOnlyList<AppliedPart>? Applied = null,
    string? Deferral = null, string? DeferralStart = null, int? DeferralPeriods = null);

/// The "apply to" of one line of a receipt / payment document: the entry number, the amount filled in (null = all), and Entry is that entry (null when not found; settled ones are given too).
public sealed record PaymentApplyView(int EntryNo, decimal? Amount, ApplicationEntryView? Entry);

/// One application in the posting preview: which line, the party, the entry applied to (document type, document number, currency), the amount applied, the payment discount / tolerance (0 when none).
public sealed record PaymentApplyPreview(int LineNo, string? Contact, int EntryNo, string DocType, string DocNo, string? Currency,
    decimal Amount, decimal Discount);

/// The receipt / payment entry written by one party line in the posting preview: which line, the party, the amount, and how much of it is applied this time (all in the document currency, positive).
public sealed record PaymentLinePreview(int LineNo, string? Contact, string? Currency, decimal Amount, decimal Applied);

/// Posting preview of a receipt / payment document: the entries that will be recorded, the receipt / payment entry of each party line, and the entries each line will apply.
public sealed record PaymentPostPreview(PostingPreview Posting, IReadOnlyList<PaymentLinePreview> Lines, IReadOnlyList<PaymentApplyPreview> Applied,
    PostPreviewView View);

/// Transfer voucher: draft or posted. AmountIn only exists when the two accounts have different currencies.
public sealed record TransferDocView(int Id, string No, string Date, int FromBankAccountId, string? FromBank, string? FromCurrency,
    int ToBankAccountId, string? ToBank, string? ToCurrency, decimal Amount, decimal? AmountIn, string Description, string? ReasonCode,
    string? Dept, string? Project, string Status, string? PostedDocument, string? DocumentDate = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}

/// The receipt / payment document and transfer voucher pages (read-only for the UI): parties (customers for a receipt document, vendors for a payment document; empty for a transfer voucher), bank accounts, currency codes, reason codes, local currency.
public sealed record BankDocsPageData(IReadOnlyList<Contact> Parties, IReadOnlyList<BankAccount> Banks, IReadOnlyList<string> Currencies,
    IReadOnlyList<GroupCode> ReasonCodes, string BaseCurrency);

/// Bank transactions: drafts, posting and preview of receipt documents, payment documents and transfer vouchers. Every method goes through BookCommandExecutor (permissions, lock, approval before posting), and writes are audited.
/// Receipt / payment documents post through GlBook.PostPaymentVoucher (one document, one bank entry; approval check and audit action are the same as a direct receipt / payment);
/// transfer vouchers post through GlBook.PostBankTransfer.
public sealed class BankDocsApp(BookCommandExecutor exec, AccessControlService access)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    static string ReadPerm(PaymentDirection d) => d == PaymentDirection.Receipt ? Permissions.ArRead : Permissions.ApRead;
    /// The permission the direct payment itself asks for (FinanceApp.DirectPayment).
    static string WritePerm(PaymentDirection d) => d == PaymentDirection.Receipt ? Permissions.ArWrite : Permissions.ApWrite;

    /// A receipt / payment document with account lines (saving the draft, posting) also needs permission to post to the G/L.
    void RequireGlPost(Caller c, bool accountLines)
    {
        if (accountLines) access.RequirePermission(c.UserId, c.BookId, Permissions.GlPost);
    }

    static PaymentDirection DirectionOf(string no) =>
        BankDocOps.DirectionOf(no) ?? throw new ArgumentException(L.T("Receipt/payment document not found: {0}", no));

    // ---------- Receipt documents / Payment documents ----------

    public IReadOnlyList<PaymentDocView> PaymentDocs(Caller c, PaymentDirection dir) =>
        exec.Read(c, ReadPerm(dir), gl => gl.M.PaymentDocs.ScanAll().Where(d => d.Direction == dir).Select(d => Payment(gl, d)).ToList());

    public PaymentDocView PaymentDoc(Caller c, string no) =>
        exec.Read(c, ReadPerm(DirectionOf(no)), gl =>
            Payment(gl, gl.M.PaymentDocs.ByNo(no) ?? throw new ArgumentException(L.T("Receipt/payment document not found: {0}", no))));

    public PaymentDocView SavePaymentDoc(Caller c, PaymentDirection dir, string? no, PaymentDocReq r) =>
        exec.Write(c, WritePerm(dir), ApprovalRequirement.Exempt(L.T("Receipt/payment draft")), AuditAction.FinancePaymentDocSaved, gl =>
        {
            RequireGlPost(c, (r.Lines ?? []).Any(l => BankDocOps.KindOf(l, dir) == PaymentLineKind.Account));
            return Payment(gl, BankDocOps.SavePayment(gl.M, dir, no, r));
        }, v => v.No);

    public DeletedView<string> DeletePaymentDoc(Caller c, string no) =>
        exec.Write(c, WritePerm(DirectionOf(no)), ApprovalRequirement.Exempt(L.T("Receipt/payment draft")), AuditAction.FinancePaymentDocDeleted,
            gl => new DeletedView<string>(BankDocOps.DeletePayment(gl.M, no).No), v => v.Deleted);

    /// Post: one document, with party lines applied together by the picked "apply to" (if they cannot be applied the whole document is not posted); the approval check (direct receipt / payment type, document total, draft number) and audit action are the same as a direct receipt / payment.
    public PaymentDocView PostPaymentDoc(Caller c, string no) =>
        exec.Write(c, WritePerm(DirectionOf(no)), ApprovalRequirement.Check(gl => PaymentApproval(gl, no)),
            AuditAction.FinanceDirectPaymentPosted, gl =>
            {
                RequireGlPost(c, BankDocOps.HasAccountLines(gl.M, no));
                return Payment(gl, BankDocOps.PostPayment(gl, no));
            }, v => $"{v.No} → {v.PostedDocument}");

    /// Approval is checked as a direct receipt / payment: the amount is the document total, the currency is the document's, and the number is the draft number.
    static PostingApprovalCheck PaymentApproval(GlBook gl, string no)
    {
        var r = BankDocOps.PaymentReq(gl.M, no);
        return FinanceApp.DirectPaymentApproval(gl, new DirectPaymentReq(r.Receipt ? "customer" : "vendor", "", r.Date,
            r.Lines.Sum(l => l.Amount), r.Bank, r.Description, DocNo: no, CurrencyCode: r.CurrencyCode));
    }

    /// Preview before posting: try posting once from the draft (the same posting), everything is rolled back after working it out, nothing is saved.
    public PostingPreview PaymentDocPreview(Caller c, string no) =>
        exec.Read(c, ReadPerm(DirectionOf(no)), gl =>
            gl.DryRun($"{BankDocOps.TableOf(DirectionOf(no))} {no}", () => BankDocOps.PostWithDeferrals(gl, no)));

    /// Preview before posting (for the UI): same as above, and from the detail entries written by the trial posting it lists which entries each line will apply and how much each.
    public PaymentPostPreview PaymentDocPostPreview(Caller c, string no) =>
        exec.Read(c, ReadPerm(DirectionOf(no)), gl =>
        {
            // The same function as posting: for account lines with a deferral picked, the deferral entries are also in the preview.
            var p = gl.DryRun($"{BankDocOps.TableOf(DirectionOf(no))} {no}", () => BankDocOps.PostWithDeferrals(gl, no));
            if (p.Error != null) return new PaymentPostPreview(p, [], [], PostPreviewView.Of(gl, p));
            var d = gl.M.PaymentDocs.ByNo(no) ?? throw new InvalidOperationException("Sequence contains no matching element");
            // The posting writes one payment entry per party line, in line order.
            var partyLines = BankDocOps.LinesOf(d).Where(l => l.Kind != PaymentLineKind.Account).ToList();
            var paid = p.Cv.Where(e => e.DocType == CvDocType.Payment).ToList();
            var lines = new List<PaymentLinePreview>();
            var rows = new List<PaymentApplyPreview>();
            for (var i = 0; i < Math.Min(partyLines.Count, paid.Count); i++)
            {
                var n = paid[i];
                var own = p.Dtl.Where(x => x.Side == n.Side && x.EntryNo == n.No && x.Type == DtlType.Application).ToList();
                lines.Add(new PaymentLinePreview(partyLines[i].LineNo, gl.M.ContactById(n.ContactId)?.Name, n.Currency == "" ? null : n.Currency,
                    Math.Abs(n.Amount), Math.Abs(own.Sum(x => x.Amount))));
                // Its applications, and every other entry they touched (the entries chosen, and their own counterparts).
                var apps = own.Select(x => x.ApplicationNo).ToHashSet();
                foreach (var g in p.Dtl.Where(x => x.Side == n.Side && apps.Contains(x.ApplicationNo) && x.EntryNo != n.No).GroupBy(x => x.EntryNo))
                {
                    var e = gl.CvOrNull(n.Side, g.Key);
                    rows.Add(new PaymentApplyPreview(partyLines[i].LineNo, gl.M.ContactById(n.ContactId)?.Name, g.Key, e?.DocType.Text() ?? "",
                        e?.DocNo ?? "", n.Currency == "" ? null : n.Currency,
                        Math.Abs(g.Where(x => x.Type == DtlType.Application).Sum(x => x.Amount)),
                        Math.Abs(g.Where(x => x.Type is DtlType.PaymentDiscount or DtlType.PaymentTolerance).Sum(x => x.Amount))));
                }
            }
            return new PaymentPostPreview(p, lines, rows, PostPreviewView.Of(gl, p));
        });

    public BankDocsPageData PaymentPage(Caller c, PaymentDirection dir) =>
        exec.Read(c, ReadPerm(dir), gl => Page(gl, (dir == PaymentDirection.Receipt ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList()));

    // ---------- Transfer vouchers ----------

    public IReadOnlyList<TransferDocView> TransferDocs(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => gl.M.TransferDocs.ScanAll().Select(d => Transfer(gl, d)).ToList());

    public TransferDocView TransferDoc(Caller c, string no) =>
        exec.Read(c, Permissions.BankRead, gl =>
            Transfer(gl, gl.M.TransferDocs.ByNo(no) ?? throw new ArgumentException(L.T("Transfer document not found: {0}", no))));

    public TransferDocView SaveTransferDoc(Caller c, string? no, TransferDocReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Transfer draft")), AuditAction.FinanceBankTransferSaved,
            gl => Transfer(gl, BankDocOps.SaveTransfer(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteTransferDoc(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Transfer draft")), AuditAction.FinanceBankTransferDeleted,
            gl => new DeletedView<string>(BankDocOps.DeleteTransfer(gl.M, no).No), v => v.Deleted);

    /// Post: one ordinary voucher; approval is checked by the "direct receipt / payment" type, the transfer-out amount and the currency of the transfer-out account.
    public TransferDocView PostTransferDoc(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => TransferApproval(gl, no)),
            AuditAction.FinanceBankTransferPosted, gl => Transfer(gl, BankDocOps.PostTransfer(gl, no)), v => $"{v.No} → {v.PostedDocument}");

    public PostingPreview TransferDocPreview(Caller c, string no) =>
        exec.Read(c, Permissions.BankRead, gl => TransferDryRun(gl, no));

    /// The same preview in the shape of the posting confirmation (PostPreviewDialog): the entries of each ledger table, as Find entries shows them.
    public PostPreviewView TransferDocPostPreview(Caller c, string no) =>
        exec.Read(c, Permissions.BankRead, gl => PostPreviewView.Of(gl, TransferDryRun(gl, no)));

    static PostingPreview TransferDryRun(GlBook gl, string no) =>
        gl.DryRun(L.T("Transfer voucher {0}", no), () => gl.PostBankTransfer(BankDocOps.TransferReq(gl.M, no)));

    public BankDocsPageData TransferPage(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => Page(gl, []));

    static PostingApprovalCheck TransferApproval(GlBook gl, string no)
    {
        var r = BankDocOps.TransferReq(gl.M, no);
        var cur = gl.Bank(r.FromBank).Currency;
        return new PostingApprovalCheck(ApprovalDocType.DirectPayment, no, r.Amount, cur == "" ? gl.M.Company.Currency : cur);
    }

    // ---------- Copying out read-only data ----------

    static BankDocsPageData Page(GlBook gl, IReadOnlyList<Contact> parties) =>
        new(parties, gl.M.BankAccounts.ToList(), gl.M.Currencies.Select(x => x.Code).ToList(), gl.M.ReasonCodes.ToList(), gl.M.Company.Currency);

    static PaymentDocView Payment(GlBook gl, PaymentDoc d)
    {
        var m = gl.M;
        var bank = d.BankAccountId == 0 ? null : m.BankById(d.BankAccountId);
        var side = BankDocOps.SideOf(d.Direction);
        var lines = BankDocOps.LinesOf(d).Select(l =>
        {
            var entry = l.PostedEntryNo == 0 ? null : gl.CvOrNull(side, l.PostedEntryNo);
            return new PaymentLineView(l.LineNo, l.Kind.KindCode(), l.Kind.KindText(), l.ContactId,
                l.ContactId == 0 ? null : m.ContactById(l.ContactId)?.Name,
                l.AccountId == 0 ? null : m.Code(l.AccountId), l.AccountId == 0 ? null : m.AccLabel(l.AccountId),
                l.Description, l.Dept, l.Project, l.Amount, l.PostedEntryNo == 0 ? null : l.PostedEntryNo,
                l.Applies.Select(a => new PaymentApplyView(a.EntryNo, a.Amount,
                    gl.CvOrNull(side, a.EntryNo) is { } x ? FinanceApp.AppEntry(x) : null)).ToList(),
                entry, entry == null ? null : gl.AppliedOf(entry).ToList(),
                l.DeferralCode, l.DeferralStart?.ToString("yyyy-MM-dd"), l.DeferralPeriods);
        }).ToList();
        var names = lines.Select(l => l.Contact ?? l.AccountLabel).Where(x => x != null).Distinct().ToList();
        var summary = string.Join(L.T(" · "), names.Take(3)) + (names.Count > 3 ? L.T(" and {0} more", names.Count) : "");
        return new PaymentDocView(d.Id, d.No, BankDocOps.TableOf(d.Direction), D(d.Date), d.BankAccountId, bank?.Code,
            bank == null || bank.Currency == "" ? null : bank.Currency, d.Currency == "" ? null : d.Currency,
            d.Description, d.ExtDocNo == "" ? null : d.ExtDocNo, d.ReasonCode, d.Status.StatusText(),
            d.PostedDocNo == "" ? null : d.PostedDocNo, lines, lines.Sum(l => l.Amount), summary,
            d.DocumentDate == null ? null : D(d.DocumentDate.Value), d.CurrencyRate) with { Version = d.Version };
    }

    static TransferDocView Transfer(GlBook gl, BankTransferDoc d)
    {
        var from = d.FromBankAccountId == 0 ? null : gl.M.BankById(d.FromBankAccountId);
        var to = d.ToBankAccountId == 0 ? null : gl.M.BankById(d.ToBankAccountId);
        return new TransferDocView(d.Id, d.No, D(d.Date), d.FromBankAccountId, from?.Code, from == null || from.Currency == "" ? null : from.Currency,
            d.ToBankAccountId, to?.Code, to == null || to.Currency == "" ? null : to.Currency, d.Amount, d.AmountIn,
            d.Description, d.ReasonCode, d.Dept, d.Project, d.Status.StatusText(), d.PostedDocNo == "" ? null : d.PostedDocNo,
            d.DocumentDate == null ? null : D(d.DocumentDate.Value)) with { Version = d.Version };
    }
}
