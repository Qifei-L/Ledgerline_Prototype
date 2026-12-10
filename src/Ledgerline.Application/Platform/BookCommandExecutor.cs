using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// A note the caller hands to the entry on every write. The entry does not look at the content and passes it as is to each pre-write hook; the content is defined by the business feature that hooks in.
public abstract record PreWriteContext;

/// Optional hook run by the entry inside the book lock, before the command runs; throwing refuses the write and nothing is saved.
public interface IBookPreWriteHook
{
    void BeforeWrite(int bookId, GlBook gl, PreWriteContext context);
}

/// Optional hook allowing BC User Setup to supply per-user posting date windows without circular dependencies.
public interface IUserPostingWindowProvider
{
    (DateTime? AllowFrom, DateTime? AllowTo)? GetWindow(int bookId, int userId);

    /// User setup - registration time: this user's postings go into the time register (also when G/L setup turns it on for everyone).
    bool RegisterTime(int bookId, int userId) => false;
}

/// Optional hook allowing BC Config (dimensions, variants) to validate every document prior to posting.
public interface IBookPrePostValidator
{
    void ValidateBeforePost(int bookId, GlBook gl, GlDoc doc);
}

/// Single unified entry point shared by all Minimal API endpoints and UI pages for reading/writing any book.
/// Enforces: (1) active user resolution, (2) RBAC permission check, (3) compile-time mandatory pre-write context handed to the pre-write hooks,
/// (4) per-book lock + IBookClock binding + per-user posting window + Money decimal scope, (5) Save() and optional audit logging.
public sealed class BookCommandExecutor(
    MultiBookManager books,
    AccessControlService access,
    IBookClock clock,
    IEnumerable<IBookPreWriteHook> preWriteHooks,
    IUserPostingWindowProvider? userPostingWindows = null,
    IBookPrePostValidator? prePostValidator = null)
{
    readonly IBookPreWriteHook[] _preWriteHooks = preWriteHooks.ToArray();

    public DateTime TodayInBook(int bookId) => clock.TodayInBook(bookId);

    /// What time an UTC instant is in this book's time zone (used by pages to show change times and posting times).
    public DateTime ToBookTime(int bookId, DateTime utc)
    {
        var ctx = clock.GetContext(bookId);
        var u = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        try { return TimeZoneInfo.ConvertTimeFromUtc(u, TimeZoneInfo.FindSystemTimeZoneById(ctx.TimeZoneId)); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return DateTime.SpecifyKind(u.AddMinutes(ctx.UtcOffsetMinutes), DateTimeKind.Unspecified);
        }
    }

    public int ResolveBookId(int? bookId, string? bookCode) =>
        books.ResolveRecord(bookId, bookCode).Id;

    public T Read<T>(int actorUserId, int bookId, string requiredPermission, Func<GlBook, T> query)
    {
        access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, requiredPermission);
        return books.Read(bookId, gl =>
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
        });
    }

    public T Write<T>(
        int actorUserId,
        int bookId,
        string requiredPermission,
        PreWriteContext context,
        ActorChannel channel,
        Func<GlBook, T> command,
        AuditAction? auditAction = null,
        string? auditTarget = null,
        string? ip = null,
        string? jobName = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, requiredPermission);
        var userWindow = userPostingWindows?.GetWindow(bookId, actorUserId);
        // The operator handed to the ledger: for a write clicked by a person, the name at that time; background tasks record "System" plus the task name.
        var bookActor = channel == ActorChannel.Job
            ? new BookActor(null, string.IsNullOrWhiteSpace(jobName) ? L.T("System") : L.T("System · {0}", jobName), channel)
            : new BookActor(actor.Id, actor.DisplayName != "" ? actor.DisplayName : actor.Username, channel);

        // One write = one unit on one book: in json / postgres mode it locks the live ledger; in direct mode it is one database transaction (see MultiBookManager.Write).
        var result = books.Write(bookId, gl =>
        {
            var prevClock = gl.M.Clock;
            var prevActor = gl.M.Actor;
            gl.M.Clock = clock.NowInBook(bookId);
            gl.M.Actor = bookActor;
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

                foreach (var hook in _preWriteHooks)
                    hook.BeforeWrite(bookId, gl, context);

                var r = command(gl);
                books.Save(bookId, gl);
                return r;
            }
            finally
            {
                gl.M.Clock = prevClock;
                gl.M.Actor = prevActor;
            }
        });

        if (auditAction is { } action && action != AuditAction.None)
            access.Log(actor, bookId, action, auditTarget ?? "", $"{action.Code()} {auditTarget}".Trim(), true, ip);

        return result;
    }

    /// Application-layer read: carries the caller's authorization.
    public T Read<T>(Caller c, string requiredPermission, Func<GlBook, T> query) =>
        Read(c.UserId, c.BookId, requiredPermission, query);

    /// Application-layer write: carries the caller's authorization and is always audited - the action name is fixed, and the object (document number, item number etc.) is taken by target from the result after the write.
    public T Write<T>(Caller c, string requiredPermission, PreWriteContext context, AuditAction auditAction,
        Func<GlBook, T> command, Func<T, string>? target = null)
    {
        if (auditAction == AuditAction.None) throw new ArgumentException(L.T("A write operation needs an audit action"), nameof(auditAction));
        var result = Write(c.UserId, c.BookId, requiredPermission, context, c.Channel, command, null, null, c.Ip, c.JobName);
        var actor = access.RequireActiveUser(c.UserId);
        var what = target?.Invoke(result) ?? "";
        access.Log(actor, c.BookId, auditAction, what, $"{auditAction.Code()} {what}".Trim(), true, c.Ip);
        return result;
    }
}
