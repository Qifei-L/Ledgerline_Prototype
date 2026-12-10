using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Ledger;

/// 冲销 的结果：Status = 已冲销 / 冲销待审批；Done = 每一步过了什么（冲销单号、冲销的核销）；ApprovalRequest = 待审批的申请号。
public sealed record PostedReversalView(string No, string Status, IReadOnlyList<string> Done, int? ApprovalRequest);

/// 已过账单据上的 冲销 / 更正 状态（界面只读）：本身是不是冲销单、被谁冲销（单号、单据系统号，0 = 没有单据）、
/// 未过账的更正单、冲销审批（待审批 / 已批准 / 已驳回，没有为 null）。
public sealed record PostedDocState(string No, bool IsReversal, string? ReversedByNo, int ReversedByDocId,
    CorrectionDraftRef? OpenCorrection, string? ReversalApproval);

/// 已过账单据的两个动作：冲销、更正（docs/architecture-and-roadmap.md §3.3）。
/// 冲销用原单过账的权限和审批（审批单号「冲销 单号」，按原单过账的审批类型和金额）：要审批时先成为待审批的申请，
/// 批准后再点一次冲销就执行；不用审批时确认后直接执行。更正只建一张更正草稿，原单不动，草稿过账时才冲销原单。
public sealed class PostedDocApp(BookCommandExecutor exec, ApprovalService approvals)
{
    /// 冲销计划：连锁（从后往前，单据本身最后）、默认冲销日期、能不能选日期、做不了的原因、会过的分录（试过账再退回）。
    public ReversalPlan Plan(Caller c, string no, DateTime? date = null) =>
        exec.Read(c, Permissions.GlRead, gl => PostedDocOps.Plan(gl, no, date));

    /// 冲销：要审批而还没批准时提交审批（待审批），批准了或不用审批时，连锁和单据在一次写入里冲销。
    public PostedReversalView Reverse(Caller c, string no, PostedReverseReq? r)
    {
        var (source, amount, currency) = exec.Read(c, Permissions.GlRead, gl =>
        {
            var p = PostedDocOps.Plan(gl, no);
            if (p.Blocked is { } why) throw new ArgumentException(why);
            return (p.Source, p.Amount, p.Currency);
        });
        var check = Approval(no, source, amount, currency);
        try
        {
            return exec.Write(c, Permission(source),
                check == null ? ApprovalRequirement.Exempt(L.T("Posting the original document needs no approval")) : ApprovalRequirement.Check(_ => check),
                AuditAction.LedgerDocumentChainReversed,
                gl => View(PostedDocOps.Reverse(gl, no, r)), v => v.No);
        }
        catch (ApprovalRequiredDomainException) when (check != null)
        {
            var latest = Latest(c.BookId, check);
            if (latest is { Status: ApprovalStatus.Pending })
                return new PostedReversalView(no, L.T("Reversal awaiting approval"), [], latest.Id);
            if (latest is { Status: ApprovalStatus.Rejected }) throw;
            var req = exec.Write(c, Permission(source), ApprovalRequirement.Exempt(L.T("Submit the reversal for approval; nothing is posted")), AuditAction.LedgerDocumentReversalSubmitted,
                _ => approvals.Submit(c.UserId, c.BookId, new SubmitApprovalReq(check.DocType, check.DocNo, check.Amount, check.Currency, L.T("Reversal of {0}", no))),
                x => $"{no} #{x.Id}");
            return new PostedReversalView(no, L.T("Reversal awaiting approval"), [], req.Id);
        }
    }

    /// 更正：建一张照原单复制的更正草稿（已经有未过账的就打开那张），原单不动。
    public CorrectionDraftRef StartCorrection(Caller c, string no)
    {
        var source = exec.Read(c, Permissions.GlRead, gl => PostedDocOps.Plan(gl, PostedDocOps.CorrectionTarget(gl, no)).Source);
        return exec.Write(c, Permission(source), ApprovalRequirement.Exempt(L.T("Correction draft; approved when posted")), AuditAction.LedgerDocumentCorrectionStarted,
            gl => PostedDocOps.StartCorrection(gl, no), v => $"{v.CorrectsNo} → {v.No}");
    }

    /// 更正对话框：这张单据为什么没有更正单（只能冲销后重新录），能更正时为 null。
    public string? CorrectionBlocked(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl => PostedDocOps.CorrectionBlocked(gl, no));

    /// 单据卡片上的 冲销 / 更正 状态。
    public PostedDocState State(Caller c, string no)
    {
        var (state, source, amount, currency) = exec.Read(c, Permissions.GlRead, gl =>
        {
            var m = gl.M;
            var open = PostedDocOps.OpenCorrection(m, PostedDocOps.CorrectionTarget(gl, no));
            if (gl.Doc(no) is { } d)
            {
                var by = PostedDocOps.ReversedBy(gl, d);
                var amt = gl.Entries.OfDoc(d.Id).Where(e => e.ReversalOfNo == 0).Sum(e => e.Debit);
                return (new PostedDocState(no, PostedDocOps.IsReversal(d, m), by?.No, by?.DocId ?? 0, open, null),
                    PostedDocOps.SourceOf(d), amt, m.Company.Currency);
            }
            var ad = m.ApplicationDocs.ByNo(no);
            var side = ad?.Side == CvSide.Vendor ? PostedSource.VendorApplication : PostedSource.CustomerApplication;
            return (new PostedDocState(no, false, ad?.Status == ApplicationDocStatus.Unapplied ? ad.UnappliedDate?.ToString("yyyy-MM-dd") ?? "" : null, 0, open, null),
                side, 0m, m.Company.Currency);
        });
        if (Approval(no, source, amount, currency) is { } check && Latest(c.BookId, check) is { } latest)
            state = state with
            {
                ReversalApproval = latest.Status switch
                {
                    ApprovalStatus.Pending => L.T("Reversal awaiting approval"),
                    ApprovalStatus.Approved => L.T("Reversal approved"),
                    ApprovalStatus.Rejected => L.T("Reversal approval rejected"),
                    _ => null
                }
            };
        return state;
    }

    /// 草稿列表上的「更正」标记：草稿号 → 它更正的已过账单据号。
    public IReadOnlyDictionary<string, string> CorrectionLinks(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => PostedDocOps.CorrectionLinks(gl.M));

    /// 一张草稿是不是更正单（更正自哪张、是否未过账）。
    public CorrectionDraftRef? CorrectionOf(Caller c, string draftNo) =>
        exec.Read(c, Permissions.BooksRead, gl => PostedDocOps.CorrectionOf(gl.M, draftNo));

    ApprovalRequest? Latest(int bookId, PostingApprovalCheck check) =>
        approvals.ListRequests(bookId).Where(x => x.DocType == check.DocType && x.DocNo.Equals(check.DocNo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Id).FirstOrDefault();

    static PostedReversalView View(ReversalDone d) => new(d.No, L.T("Reversed"), d.Done, null);

    /// 原单过账用的权限。
    static string Permission(PostedSource s) => s switch
    {
        PostedSource.SalesInvoice or PostedSource.CustomerBill or PostedSource.Receipt => Permissions.ArWrite,
        PostedSource.PurchaseInvoice or PostedSource.VendorBill or PostedSource.Payment => Permissions.ApWrite,
        PostedSource.PurchaseReceipt or PostedSource.SalesShipment or PostedSource.ReturnDoc => Permissions.TradeWrite,
        PostedSource.Inventory => Permissions.InventoryWrite,
        PostedSource.CustomerApplication => Permissions.ArApply,
        PostedSource.VendorApplication => Permissions.ApApply,
        _ => Permissions.GlPost
    };

    /// 原单过账的审批类型；原单过账不用审批的（库存单据、核销单）冲销也不用。
    static PostingApprovalCheck? Approval(string no, PostedSource s, decimal amount, string currency)
    {
        ApprovalDocType? t = s switch
        {
            PostedSource.SalesInvoice or PostedSource.CustomerBill => ApprovalDocType.SalesInvoice,
            PostedSource.PurchaseInvoice or PostedSource.VendorBill => ApprovalDocType.PurchaseInvoice,
            PostedSource.Receipt or PostedSource.Payment or PostedSource.BankTransfer => ApprovalDocType.DirectPayment,
            PostedSource.Voucher => ApprovalDocType.Voucher,
            PostedSource.PurchaseReceipt => ApprovalDocType.PurchaseOrder,
            PostedSource.SalesShipment => ApprovalDocType.SalesOrder,
            PostedSource.ReturnDoc => ApprovalDocType.ReturnOrder,
            _ => null
        };
        return t is { } dt ? new PostingApprovalCheck(dt, L.T("Reversal of {0}", no), amount, currency) : null;
    }
}
