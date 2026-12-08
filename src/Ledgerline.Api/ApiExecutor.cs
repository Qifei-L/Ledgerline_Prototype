using Ledgerline.Application.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Api;

/// Unified permission-checked, approval-gated, book-locked execution wrapper for all Minimal API endpoints.
public static class ApiExecutor
{
    /// API 只转发：取出调用方，交给应用层的方法，按统一的错误映射返回。
    public static IResult App(HttpContext http, Func<Caller, object?> call, int successStatus = StatusCodes.Status200OK) =>
        PlatformHttp.Run(() => call(PlatformHttp.CallerOf(http)), successStatus);

    public static IResult Read(HttpContext http, string requiredPermission, Func<GlBook, object?> query) =>
        PlatformHttp.Run(() =>
        {
            var exec = http.RequestServices.GetRequiredService<BookCommandExecutor>();
            var userId = PlatformHttp.RequireUserId(http);
            var bookId = exec.ResolveBookId(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http));
            return exec.Read(userId, bookId, requiredPermission, query);
        });

    public static IResult Write(
        HttpContext http,
        string requiredPermission,
        ApprovalRequirement approval,
        Func<GlBook, object?> command,
        Ledgerline.Domain.Platform.AuditAction? auditAction = null,
        string? auditTarget = null) =>
        PlatformHttp.Run(() =>
        {
            var exec = http.RequestServices.GetRequiredService<BookCommandExecutor>();
            var userId = PlatformHttp.RequireUserId(http);
            var bookId = exec.ResolveBookId(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http));
            return exec.Write(userId, bookId, requiredPermission, approval, command, auditAction, auditTarget, PlatformHttp.ClientIp(http));
        });

    /// Legacy fallback for endpoints that still pass GlBook directly — routes through unified error mapping & per-book decimal scope.
    public static IResult Read(GlBook gl, Func<object> query) =>
        PlatformHttp.Run(() =>
        {
            lock (gl)
            {
                using var _ = Money.Scope(gl.M.Company.AmountDecimals);
                return query();
            }
        });

    /// Legacy fallback for endpoints that still pass GlBook directly — routes through unified error mapping & per-book decimal scope.
    public static IResult Write(GlBook gl, Func<object> command) =>
        PlatformHttp.Run(() =>
        {
            lock (gl)
            {
                using var _ = Money.Scope(gl.M.Company.AmountDecimals);
                var result = command();
                gl.Save();
                return result;
            }
        });
}
