using Ledgerline.Application.Governance;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// Describes a pre-posting approval check enforced inside the unified command entry point.
public sealed record PostingApprovalCheck(
    ApprovalDocType DocType,
    string DocNo,
    decimal Amount,
    string? Currency = null);

/// Compile-time mandatory approval declaration for every BookCommandExecutor.Write call.
/// Callers MUST explicitly either supply a pre-posting approval check or declare why the write is exempt.
public sealed record ApprovalRequirement
{
    public Func<GlBook, PostingApprovalCheck?>? Resolver { get; }
    public string? ExemptReason { get; }

    ApprovalRequirement(Func<GlBook, PostingApprovalCheck?>? resolver, string? exemptReason)
    {
        Resolver = resolver;
        ExemptReason = exemptReason;
    }

    public static ApprovalRequirement Check(Func<GlBook, PostingApprovalCheck?> resolver) =>
        new(resolver ?? throw new ArgumentNullException(nameof(resolver)), null);

    public static ApprovalRequirement Exempt(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("必须注明豁免审批的业务原因", nameof(reason));
        return new(null, reason.Trim());
    }
}

/// Optional hook allowing BC User Setup to supply per-user posting date windows without circular dependencies.
public interface IUserPostingWindowProvider
{
    (DateTime? AllowFrom, DateTime? AllowTo)? GetWindow(int bookId, int userId);

    /// 用户设置 · 登记时间: this user's postings go into the time register (also when 总账设置 turns it on for everyone).
    bool RegisterTime(int bookId, int userId) => false;
}

/// Optional hook allowing BC Config (dimensions, variants) to validate every document prior to posting.
public interface IBookPrePostValidator
{
    void ValidateBeforePost(int bookId, GlBook gl, GlDoc doc);
}

/// Single unified entry point shared by all Minimal API endpoints and UI pages for reading/writing any book.
/// Enforces: (1) active user resolution, (2) RBAC permission check, (3) compile-time mandatory approval policy,
/// (4) per-book lock + IBookClock binding + per-user posting window + Money decimal scope, (5) Save() and optional audit logging.
public sealed class BookCommandExecutor(
    MultiBookManager books,
    AccessControlService access,
    ApprovalService approvals,
    IBookClock clock,
    IUserPostingWindowProvider? userPostingWindows = null,
    IBookPrePostValidator? prePostValidator = null)
{
    public DateTime TodayInBook(int bookId) => clock.TodayInBook(bookId);

    public int ResolveBookId(int? bookId, string? bookCode) =>
        books.ResolveBook(bookId, bookCode).Record.Id;

    public T Read<T>(int actorUserId, int bookId, string requiredPermission, Func<GlBook, T> query)
    {
        access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, requiredPermission);
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var prevClock = gl.M.Clock;
            gl.M.Clock = clock.NowInBook(bookId);
            try
            {
                using var _ = Money.Scope(gl.M.Company.AmountDecimals);
                return query(gl);
            }
            finally
            {
                gl.M.Clock = prevClock;
            }
        }
    }

    public T Write<T>(
        int actorUserId,
        int bookId,
        string requiredPermission,
        ApprovalRequirement approval,
        Func<GlBook, T> command,
        AuditAction? auditAction = null,
        string? auditTarget = null,
        string? ip = null)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, requiredPermission);
        var gl = books.GetLiveBook(bookId);
        var userWindow = userPostingWindows?.GetWindow(bookId, actorUserId);

        T result;
        lock (gl)
        {
            var prevClock = gl.M.Clock;
            gl.M.Clock = clock.NowInBook(bookId);
            try
            {
                using var _ = Money.Scope(gl.M.Company.AmountDecimals);
                using var __ = userWindow is { } uw
                    ? GlBook.UserPostingScope(uw.AllowFrom, uw.AllowTo, actor.Username)
                    : null;
                using var ___ = prePostValidator != null
                    ? GlBook.PrePostValidatorScope((b, doc) => prePostValidator.ValidateBeforePost(bookId, b, doc))
                    : null;
                using var ____ = GlBook.PostingUserScope(actor.Username, userPostingWindows?.RegisterTime(bookId, actorUserId) ?? false);

                var check = approval.Resolver?.Invoke(gl);
                if (check != null)
                    approvals.EnsureApprovedForPosting(bookId, check.DocType, check.DocNo, check.Amount, check.Currency);

                result = command(gl);
                gl.Save();
            }
            finally
            {
                gl.M.Clock = prevClock;
            }
        }

        if (auditAction is { } action && action != AuditAction.None)
            access.Log(actor, bookId, action, auditTarget ?? "", $"{action.Code()} {auditTarget}".Trim(), true, ip);

        return result;
    }

    /// 应用层的读：带着调用方授权。
    public T Read<T>(Caller c, string requiredPermission, Func<GlBook, T> query) =>
        Read(c.UserId, c.BookId, requiredPermission, query);

    /// 应用层的写：带着调用方授权，并且一定记审计——动作名固定，对象（单号、商品编号等）在写完后由 target 从结果里取。
    public T Write<T>(Caller c, string requiredPermission, ApprovalRequirement approval, AuditAction auditAction,
        Func<GlBook, T> command, Func<T, string>? target = null)
    {
        if (auditAction == AuditAction.None) throw new ArgumentException("写操作要给审计动作", nameof(auditAction));
        var result = Write(c.UserId, c.BookId, requiredPermission, approval, command, null, null, c.Ip);
        var actor = access.RequireActiveUser(c.UserId);
        var what = target?.Invoke(result) ?? "";
        access.Log(actor, c.BookId, auditAction, what, $"{auditAction.Code()} {what}".Trim(), true, c.Ip);
        return result;
    }
}
