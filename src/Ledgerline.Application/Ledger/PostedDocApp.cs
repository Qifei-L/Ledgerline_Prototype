using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Ledger;

/// Result of a reversal: Status = Reversed / Reversal pending approval; Done = what each step did (reversal document number, applications reversed); ApprovalRequest = the number of the request pending approval.
public sealed record PostedReversalView(string No, string Status, IReadOnlyList<string> Done, int? ApprovalRequest);

/// The reversal / correction status of a posted document (read-only for the UI): whether it is itself a reversal document, who reversed it (number, document system id, 0 = no document),
/// the unposted correction document, the reversal approval (pending / approved / rejected, null if none).
public sealed record PostedDocState(string No, bool IsReversal, string? ReversedByNo, int ReversedByDocId,
    CorrectionDraftRef? OpenCorrection, string? ReversalApproval);

/// The two actions of a posted document: reversal and correction (docs/architecture-and-roadmap.md section 3.3).
/// Reversal uses the permission and approval of posting the original (the approval document number is "Reversal document number", by the approval type and amount of the original posting): when approval is needed it first becomes a pending request,
/// and after approval clicking reversal again executes it; when no approval is needed it executes directly after confirmation. Correction only creates a correction draft, the original is untouched, and the original is reversed only when the draft is posted.
public sealed class PostedDocApp(BookCommandExecutor exec, ApprovalService approvals)
{
    /// Reversal plan: the chain (from last to first, the document itself last), the default reversal date, whether the date can be picked, the reason it cannot be done, the entries that would post (trial posting, then rolled back).
    public ReversalPlan Plan(Caller c, string no, DateTime? date = null) =>
        exec.Read(c, Permissions.GlRead, gl => PostedDocOps.Plan(gl, no, date));

    /// Reversal: when approval is needed and not yet granted submit it for approval (pending approval); when approved or not needed, the chain and the document are reversed in one write.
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

    /// Correction: create a correction draft copied from the original (open the unposted one if there already is one), the original is untouched.
    public CorrectionDraftRef StartCorrection(Caller c, string no)
    {
        var source = exec.Read(c, Permissions.GlRead, gl => PostedDocOps.Plan(gl, PostedDocOps.CorrectionTarget(gl, no)).Source);
        return exec.Write(c, Permission(source), ApprovalRequirement.Exempt(L.T("Correction draft; approved when posted")), AuditAction.LedgerDocumentCorrectionStarted,
            gl => PostedDocOps.StartCorrection(gl, no), v => $"{v.CorrectsNo} → {v.No}");
    }

    /// The correction dialog: why this document has no correction document (can only be reversed and entered again); null when it can be corrected.
    public string? CorrectionBlocked(Caller c, string no) =>
        exec.Read(c, Permissions.GlRead, gl => PostedDocOps.CorrectionBlocked(gl, no));

    /// The reversal / correction status on the document card.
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

    /// The "Correction" mark on the draft list: draft number -> the number of the posted document it corrects.
    public IReadOnlyDictionary<string, string> CorrectionLinks(Caller c) =>
        exec.Read(c, Permissions.BooksRead, gl => PostedDocOps.CorrectionLinks(gl.M));

    /// Whether a draft is a correction document (which one it corrects, whether it is unposted).
    public CorrectionDraftRef? CorrectionOf(Caller c, string draftNo) =>
        exec.Read(c, Permissions.BooksRead, gl => PostedDocOps.CorrectionOf(gl.M, draftNo));

    ApprovalRequest? Latest(int bookId, PostingApprovalCheck check) =>
        approvals.ListRequests(bookId).Where(x => x.DocType == check.DocType && x.DocNo.Equals(check.DocNo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Id).FirstOrDefault();

    static PostedReversalView View(ReversalDone d) => new(d.No, L.T("Reversed"), d.Done, null);

    /// The permission for posting the original.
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

    /// The approval type of posting the original; for originals that need no approval to post (inventory documents, application documents) the reversal needs none either.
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
