using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for book-scoped Document Number Series and Multi-Level Approval Workflows.
public static class GovernanceApi
{
    public static void MapGovernanceApi(this WebApplication app)
    {
        // ============================================================
        // 1. Number Series (/api/books/{bookId:int}/no-series)
        // ============================================================
        var noSeries = app.MapGroup("/api/books/{bookId:int}/no-series");

        noSeries.MapGet("", (HttpContext http, AccessControlService access, NumberingService svc, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.List(bookId);
            }));

        noSeries.MapPost("", (HttpContext http, AccessControlService access, NumberingService svc, int bookId, CreateNoSeriesReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.Create(bookId, req);
            }, StatusCodes.Status201Created));

        noSeries.MapPut("/{code}", (HttpContext http, AccessControlService access, NumberingService svc, int bookId, string code, UpdateNoSeriesReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.Update(bookId, code, req);
            }));

        noSeries.MapPost("/{code}/next", (HttpContext http, AccessControlService access, NumberingService svc, int bookId, string code, AllocateNextNoReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.AllocateNext(bookId, code, req?.Date);
            }));

        noSeries.MapGet("/{code}/preview", (HttpContext http, AccessControlService access, NumberingService svc, int bookId, string code, DateTime? date) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.PreviewNext(bookId, code, date);
            }));

        noSeries.MapPost("/{code}/validate", (HttpContext http, AccessControlService access, NumberingService svc, int bookId, string code, ValidateManualNoReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ValidateManual(bookId, code, req.Number, req.Reserve);
            }));

        // ============================================================
        // 2. Approval Rules (/api/books/{bookId:int}/approvals/rules)
        // ============================================================
        var rules = app.MapGroup("/api/books/{bookId:int}/approvals/rules");

        rules.MapGet("", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListRules(bookId);
            }));

        rules.MapPost("", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, CreateApprovalRuleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.CreateRule(bookId, req);
            }, StatusCodes.Status201Created));

        rules.MapPut("/{id:int}", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id, UpdateApprovalRuleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpdateRule(bookId, id, req);
            }));

        rules.MapDelete("/{id:int}", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                svc.DeleteRule(bookId, id);
                return new { ok = true };
            }));

        // ============================================================
        // 3. Approval Delegates (/api/books/{bookId:int}/approvals/delegates)
        // ============================================================
        var delegates = app.MapGroup("/api/books/{bookId:int}/approvals/delegates");

        delegates.MapGet("", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ListDelegates(bookId);
            }));

        delegates.MapPost("", (HttpContext http, AccessControlService access, ApprovalService svc, MultiBookManager books, int bookId, CreateApprovalDelegateReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, req.UserId == uid ? Permissions.BooksRead : Permissions.SettingsManage);
                books.RequireModuleFeature(bookId, Prototypes.GeneralLedger.ModuleFeature.ApprovalDelegates);
                return svc.CreateDelegate(bookId, req);
            }, StatusCodes.Status201Created));

        delegates.MapDelete("/{id:int}", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                var existing = svc.FindDelegate(bookId, id)
                    ?? throw new NotFoundDomainException($"审批代理配置不存在：#{id}");
                if (existing.UserId != uid)
                    access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                svc.DeleteDelegate(bookId, id);
                return new { ok = true };
            }));

        // ============================================================
        // 4. Approval Requests (/api/books/{bookId:int}/approvals/requests)
        // ============================================================
        var requests = app.MapGroup("/api/books/{bookId:int}/approvals/requests");

        requests.MapGet("", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);

                ApprovalStatus? parsedStatus = null;
                if (!string.IsNullOrWhiteSpace(status))
                {
                    if (!Enum.TryParse<ApprovalStatus>(status.Trim(), ignoreCase: true, out var s))
                        throw new ArgumentException($"无效的审批状态：{status}");
                    parsedStatus = s;
                }

                return svc.ListRequests(bookId, parsedStatus);
            }));

        requests.MapPost("", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, SubmitApprovalReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.Submit(uid, bookId, req);
            }, StatusCodes.Status201Created));

        requests.MapGet("/pending", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ListPendingForUser(uid, bookId);
            }));

        requests.MapGet("/overdue", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, DateTime? asOfUtc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ListOverdue(bookId, asOfUtc);
            }));

        requests.MapPost("/{id:int}/approve", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id, ApprovalDecisionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.Approve(uid, bookId, id, req?.Comment);
            }));

        requests.MapPost("/{id:int}/reject", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id, ApprovalDecisionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.Reject(uid, bookId, id, req?.Comment);
            }));

        requests.MapPost("/{id:int}/cancel", (HttpContext http, AccessControlService access, ApprovalService svc, int bookId, int id, ApprovalDecisionReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.Cancel(uid, bookId, id, req?.Comment);
            }));
    }
}
