using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Governance;

/// 编号序列和审批（规则、代理、审批单）的应用层入口：调用方授权、加锁、审计都经统一入口，API 只转发。
/// 编号和审批的数据存在账套外面，规则本身仍在 NumberingService / ApprovalService 里。
public sealed class GovernanceApp(
    BookCommandExecutor exec,
    NumberingService numbering,
    ApprovalService approvals,
    AccessControlService access)
{
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes number series or approval data only; nothing is posted")));

    // ---------- 编号序列 ----------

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

    /// 手工编号校验；reserve 时会占用这个号，算写。
    public ManualNoValidationResult ValidateManualNo(Caller c, string code, string number, bool reserve) =>
        reserve
            ? exec.Write(c, Permissions.BooksRead, NoPosting, AuditAction.GovernanceNoSeriesReserved,
                _ => numbering.ValidateManual(c.BookId, code, number, true), v => $"{v.SeriesCode} {v.Number}")
            : exec.Read(c, Permissions.BooksRead, _ => numbering.ValidateManual(c.BookId, code, number, false));

    // ---------- 审批规则 ----------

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

    // ---------- 审批代理 ----------

    public IReadOnlyList<ApprovalDelegate> ApprovalDelegates(Caller c) =>
        exec.Read(c, Permissions.BooksRead, _ => approvals.ListDelegates(c.BookId));

    /// 给自己设代理只要账套读权限，给别人设要设置管理权限；本账套要开着“审批代理”功能。
    public ApprovalDelegate CreateApprovalDelegate(Caller c, CreateApprovalDelegateReq r) =>
        exec.Write(c, r.UserId == c.UserId ? Permissions.BooksRead : Permissions.SettingsManage, NoPosting,
            AuditAction.GovernanceApprovalDelegateCreated, gl =>
            {
                gl.M.RequireModuleFeature(ModuleFeature.ApprovalDelegates);
                return approvals.CreateDelegate(c.BookId, r);
            }, x => $"#{x.Id}");

    /// 删自己的代理只要账套读权限，删别人的要设置管理权限。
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

    // ---------- 审批单 ----------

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
