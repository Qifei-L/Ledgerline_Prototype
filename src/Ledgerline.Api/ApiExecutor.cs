using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.GeneralLedger;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Api;

/// Unified permission-checked, approval-gated, book-locked execution wrapper for all Minimal API endpoints.
public static class ApiExecutor
{
    /// The API only forwards: takes out the caller, hands it to the application-layer method, and returns by the unified error mapping.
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
            return exec.Write(userId, bookId, requiredPermission, approval, Ledgerline.Domain.GeneralLedger.ActorChannel.Api, command, auditAction, auditTarget,
                PlatformHttp.ClientIp(http));
        });
}
