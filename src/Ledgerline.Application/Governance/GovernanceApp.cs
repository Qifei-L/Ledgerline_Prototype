using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Governance;

/// The application-layer entry for numbering sequences and approval (rules, delegates, approval documents): caller authorization, locking and audit all go through the unified entry, and the API only forwards.
/// The data of numbering and approval lives outside the book, while the rules themselves are still in NumberingService / ApprovalService.
public sealed class GovernanceApp(
    BookCommandExecutor exec,
    NumberingService numbering,
    ApprovalService approvals,
    AccessControlService access)
{
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes number series or approval data only; nothing is posted")));

    // ---------- Numbering sequences ----------

    public IReadOnlyList<NoSeries> NoSeries(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, _ => numbering.List(c.BookId));

    public NoSeries CreateNoSeries(Caller c, CreateNoSeriesReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.GovernanceNoSeriesCreated,
            _ => numbering.Create(c.BookId, r), s => s.Code);

    public NoSeries UpdateNoSeries(Caller c, string code, UpdateNoSeriesReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.GovernanceNoSeriesUpdated,
            _ => numbering.Update(c.BookId, code, r), s => s.Code);

    public NoSeriesAllocationResult AllocateNextNo(Caller c, string code, DateTime? date) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceNoSeriesAllocated,
            _ => numbering.AllocateNext(c.BookId, code, date), a => $"{a.SeriesCode} {a.Number}");

    public NoSeriesAllocationResult PreviewNextNo(Caller c, string code, DateTime? date) =>
        exec.Read(c, Permissions.BooksRead, _ => numbering.PreviewNext(c.BookId, code, date));

    /// Manual number validation; when reserving, the number is taken, so it counts as a write.
    public ManualNoValidationResult ValidateManualNo(Caller c, string code, string number, bool reserve) =>
        reserve
            ? exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceNoSeriesReserved,
                _ => numbering.ValidateManual(c.BookId, code, number, true), v => $"{v.SeriesCode} {v.Number}")
            : exec.Read(c, Permissions.BooksRead, _ => numbering.ValidateManual(c.BookId, code, number, false));

    // ---------- Approval rules ----------

    public IReadOnlyList<ApprovalRule> ApprovalRules(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, _ => approvals.ListRules(c.BookId));

    public ApprovalRule CreateApprovalRule(Caller c, CreateApprovalRuleReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.GovernanceApprovalRuleCreated,
            _ => approvals.CreateRule(c.BookId, r), x => $"#{x.Id}");

    public ApprovalRule UpdateApprovalRule(Caller c, int id, UpdateApprovalRuleReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.GovernanceApprovalRuleUpdated,
            _ => approvals.UpdateRule(c.BookId, id, r), x => $"#{x.Id}");

    public int DeleteApprovalRule(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.GovernanceApprovalRuleDeleted, _ =>
        {
            approvals.DeleteRule(c.BookId, id);
            return id;
        }, x => $"#{x}");

    // ---------- Approval delegates ----------

    public IReadOnlyList<ApprovalDelegate> ApprovalDelegates(Caller c) =>
        exec.Read(c, Permissions.BooksRead, _ => approvals.ListDelegates(c.BookId));

    /// Setting a delegate for oneself needs only book read permission, for another person it needs setup management permission; this book must have the "approval delegate" feature on.
    public ApprovalDelegate CreateApprovalDelegate(Caller c, CreateApprovalDelegateReq r) =>
        exec.Write(c, r.UserId == c.UserId ? Permissions.BooksRead : Permissions.SettingsManage, NoPosting,
            AuditAction.GovernanceApprovalDelegateCreated, gl =>
            {
                gl.M.RequireModuleFeature(ModuleFeature.ApprovalDelegates);
                return approvals.CreateDelegate(c.BookId, r);
            }, x => $"#{x.Id}");

    /// Deleting one's own delegate needs only book read permission, deleting another person's needs setup management permission.
    public int DeleteApprovalDelegate(Caller c, int id) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceApprovalDelegateDeleted, _ =>
        {
            var existing = approvals.FindDelegate(c.BookId, id)
                ?? throw new NotFoundDomainException(L.T("Approval delegation does not exist: #{0}", id));
            if (existing.UserId != c.UserId)
                access.RequirePermission(c.UserId, c.BookId, Permissions.SettingsManage);
            approvals.DeleteDelegate(c.BookId, id);
            return id;
        }, x => $"#{x}");

    // ---------- Approval documents ----------

    public IReadOnlyList<ApprovalRequest> ApprovalRequests(Caller c, string? status) =>
        exec.Read(c, Permissions.BooksRead, _ =>
        {
            ApprovalStatus? parsed = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<ApprovalStatus>(status.Trim(), ignoreCase: true, out var s))
                    throw new ArgumentException(L.T("Invalid approval status: {0}", status));
                parsed = s;
            }
            return approvals.ListRequests(c.BookId, parsed);
        });

    public ApprovalRequest SubmitApproval(Caller c, SubmitApprovalReq r) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceApprovalSubmitted,
            _ => approvals.Submit(c.UserId, c.BookId, r), x => $"#{x.Id} {x.DocNo}");

    public IReadOnlyList<ApprovalRequest> PendingApprovals(Caller c) =>
        exec.Read(c, Permissions.BooksRead, _ => approvals.ListPendingForUser(c.UserId, c.BookId));

    public IReadOnlyList<OverdueApprovalView> OverdueApprovals(Caller c, DateTime? asOfUtc) =>
        exec.Read(c, Permissions.BooksRead, _ => approvals.ListOverdue(c.BookId, asOfUtc));

    public ApprovalRequest Approve(Caller c, int id, string? comment) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceApprovalApproved,
            _ => approvals.Approve(c.UserId, c.BookId, id, comment), x => $"#{x.Id} {x.DocNo}");

    public ApprovalRequest Reject(Caller c, int id, string? comment) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceApprovalRejected,
            _ => approvals.Reject(c.UserId, c.BookId, id, comment), x => $"#{x.Id} {x.DocNo}");

    public ApprovalRequest CancelApproval(Caller c, int id, string? comment) =>
        exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceApprovalCancelled,
            _ => approvals.Cancel(c.UserId, c.BookId, id, comment), x => $"#{x.Id} {x.DocNo}");
}
