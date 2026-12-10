using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Ledger;

/// 收款单 / 付款单：草稿或已过账。Direction 是「收款单」或「付款单」；PostedDocument 是过账出的普通凭证单号（未过账时为 null）；
/// Total 是各行金额合计；Summary 是各行的往来方 / 科目（列表用）。
public sealed record PaymentDocView(int Id, string No, string Direction, string Date, int BankAccountId, string? Bank, string? BankCurrency,
    string? Currency, string Description, string? ExtDocNo, string? ReasonCode, string Status, string? PostedDocument,
    IReadOnlyList<PaymentLineView> Lines, decimal Total, string Summary, string? DocumentDate = null, decimal? CurrencyRate = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}

/// 收付款单的一行。Type 是 customer / vendor / account，TypeText 是客户 / 供应商 / 科目；Contact 是往来方名称，Account 是科目编号，
/// AccountLabel 是「编号 名称」；PostedEntryNo 是过账时这行写下的客户 / 供应商分类账分录号（科目行、未过账时为 null）。
/// AppliesTo 是这行选的「核销到」；过账后 Entry 是这行写下的分录，Applied 是它现在核销到的分录和金额（含事后在核销单上核销的）。
/// Deferral 是科目行上选的递延模板代码（空 = 不递延），DeferralStart / DeferralPeriods 是行上改的开始日期、期数（空 = 按模板）。
public sealed record PaymentLineView(int LineNo, string Type, string TypeText, int ContactId, string? Contact, string? Account, string? AccountLabel,
    string Description, string? Dept, string? Project, decimal Amount, int? PostedEntryNo,
    IReadOnlyList<PaymentApplyView>? AppliesTo = null, CvEntry? Entry = null, IReadOnlyList<AppliedPart>? Applied = null,
    string? Deferral = null, string? DeferralStart = null, int? DeferralPeriods = null);

/// 收付款单一行的「核销到」：分录号、填的金额（null = 全部），Entry 是这条分录（找不到时为 null；已结清的也给出）。
public sealed record PaymentApplyView(int EntryNo, decimal? Amount, ApplicationEntryView? Entry);

/// 过账预览里会核销的一条：第几行、往来方、核销到的分录（凭证类型、单据号、币种），核销金额，付款折扣 / 容差（没有为 0）。
public sealed record PaymentApplyPreview(int LineNo, string? Contact, int EntryNo, string DocType, string DocNo, string? Currency,
    decimal Amount, decimal Discount);

/// 过账预览里一个往来行写下的收付款分录：第几行、往来方、金额、其中本次核销掉的（都按单据币种，正数）。
public sealed record PaymentLinePreview(int LineNo, string? Contact, string? Currency, decimal Amount, decimal Applied);

/// 收付款单的过账预览：会记的分录，每个往来行的收付款分录，和每行会核销的分录。
public sealed record PaymentPostPreview(PostingPreview Posting, IReadOnlyList<PaymentLinePreview> Lines, IReadOnlyList<PaymentApplyPreview> Applied);

/// 转账单：草稿或已过账。AmountIn 只在两个账户币种不同时有。
public sealed record TransferDocView(int Id, string No, string Date, int FromBankAccountId, string? FromBank, string? FromCurrency,
    int ToBankAccountId, string? ToBank, string? ToCurrency, decimal Amount, decimal? AmountIn, string Description, string? ReasonCode,
    string? Dept, string? Project, string Status, string? PostedDocument, string? DocumentDate = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}

/// 收付款单、转账单页（界面只读）：往来方（收款单为客户、付款单为供应商；转账单为空）、银行账户、币种代码、原因代码、本位币。
public sealed record BankDocsPageData(IReadOnlyList<Contact> Parties, IReadOnlyList<BankAccount> Banks, IReadOnlyList<string> Currencies,
    IReadOnlyList<GroupCode> ReasonCodes, string BaseCurrency);

/// 银行交易：收款单、付款单、转账单的草稿、过账和预览。每个方法经过 BookCommandExecutor（权限、锁、过账前审批），写操作记审计。
/// 收款单 / 付款单过账走 GlBook.PostPaymentVoucher（一张单据、一笔银行分录；审批检查和审计动作与直接收付款相同）；
/// 转账单过账走 GlBook.PostBankTransfer。
public sealed class BankDocsApp(BookCommandExecutor exec, AccessControlService access)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    static string ReadPerm(PaymentDirection d) => d == PaymentDirection.Receipt ? Permissions.ArRead : Permissions.ApRead;
    /// The permission the direct payment itself asks for (FinanceApp.DirectPayment).
    static string WritePerm(PaymentDirection d) => d == PaymentDirection.Receipt ? Permissions.ArWrite : Permissions.ApWrite;

    /// 有科目行的收付款单（存草稿、过账）还要有过账总账的权限。
    void RequireGlPost(Caller c, bool accountLines)
    {
        if (accountLines) access.RequirePermission(c.UserId, c.BookId, Permissions.GlPost);
    }

    static PaymentDirection DirectionOf(string no) =>
        BankDocOps.DirectionOf(no) ?? throw new ArgumentException(L.T("Receipt/payment document not found: {0}", no));

    // ---------- 收款单 / 付款单 ----------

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

    /// 过账：一张单据，往来行按选的「核销到」一起核销（核销不了整张不过账）；审批检查（直接收付款类型、单据合计、草稿编号）和审计动作与直接收付款相同。
    public PaymentDocView PostPaymentDoc(Caller c, string no) =>
        exec.Write(c, WritePerm(DirectionOf(no)), ApprovalRequirement.Check(gl => PaymentApproval(gl, no)),
            AuditAction.FinanceDirectPaymentPosted, gl =>
            {
                RequireGlPost(c, BankDocOps.HasAccountLines(gl.M, no));
                return Payment(gl, BankDocOps.PostPayment(gl, no));
            }, v => $"{v.No} → {v.PostedDocument}");

    /// 审批按直接收付款查：金额是单据合计，币种是单据的，单号是草稿编号。
    static PostingApprovalCheck PaymentApproval(GlBook gl, string no)
    {
        var r = BankDocOps.PaymentReq(gl.M, no);
        return FinanceApp.DirectPaymentApproval(gl, new DirectPaymentReq(r.Receipt ? "customer" : "vendor", "", r.Date,
            r.Lines.Sum(l => l.Amount), r.Bank, r.Description, DocNo: no, CurrencyCode: r.CurrencyCode));
    }

    /// 过账前的预览：按草稿试过账一遍（同一个过账），算完全部退回，不保存。
    public PostingPreview PaymentDocPreview(Caller c, string no) =>
        exec.Read(c, ReadPerm(DirectionOf(no)), gl =>
            gl.DryRun($"{BankDocOps.TableOf(DirectionOf(no))} {no}", () => BankDocOps.PostWithDeferrals(gl, no)));

    /// 过账前的预览（界面用）：同上，再从试过账写下的明细分录里列出每行会核销哪些分录、各多少。
    public PaymentPostPreview PaymentDocPostPreview(Caller c, string no) =>
        exec.Read(c, ReadPerm(DirectionOf(no)), gl =>
        {
            // 和过账同一个函数：选了递延的科目行，递延分录也在预览里。
            var p = gl.DryRun($"{BankDocOps.TableOf(DirectionOf(no))} {no}", () => BankDocOps.PostWithDeferrals(gl, no));
            if (p.Error != null) return new PaymentPostPreview(p, [], []);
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
            return new PaymentPostPreview(p, lines, rows);
        });

    public BankDocsPageData PaymentPage(Caller c, PaymentDirection dir) =>
        exec.Read(c, ReadPerm(dir), gl => Page(gl, (dir == PaymentDirection.Receipt ? gl.M.Contacts.Customers() : gl.M.Contacts.Vendors()).ToList()));

    // ---------- 转账单 ----------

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

    /// 过账：一张普通凭证；审批按「直接收付款」类型、转出金额和转出账户的币种查。
    public TransferDocView PostTransferDoc(Caller c, string no) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => TransferApproval(gl, no)),
            AuditAction.FinanceBankTransferPosted, gl => Transfer(gl, BankDocOps.PostTransfer(gl, no)), v => $"{v.No} → {v.PostedDocument}");

    public PostingPreview TransferDocPreview(Caller c, string no) =>
        exec.Read(c, Permissions.BankRead, gl =>
            gl.DryRun(L.T("Transfer voucher {0}", no), () => gl.PostBankTransfer(BankDocOps.TransferReq(gl.M, no))));

    public BankDocsPageData TransferPage(Caller c) =>
        exec.Read(c, Permissions.BankRead, gl => Page(gl, []));

    static PostingApprovalCheck TransferApproval(GlBook gl, string no)
    {
        var r = BankDocOps.TransferReq(gl.M, no);
        var cur = gl.Bank(r.FromBank).Currency;
        return new PostingApprovalCheck(ApprovalDocType.DirectPayment, no, r.Amount, cur == "" ? gl.M.Company.Currency : cur);
    }

    // ---------- 抄出只读数据 ----------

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
