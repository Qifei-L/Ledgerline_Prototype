using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

// ---------- Request DTOs ----------

public sealed record SendNotificationReq(
    int? UserId,
    string? Category,
    string Title,
    string Message,
    string? Severity = null,
    int? BookId = null,
    string? ActionRoute = null,
    bool Force = false);

public sealed record UpdateNotificationSettingReq(
    string Category,
    bool Enabled,
    bool EmailDigest = false);

public sealed record UpsertRetentionPolicyReq(
    string Target,
    int RetentionDays,
    bool Enabled = true,
    int? BookId = null);

public sealed record CreateWebhookReq(
    string Name,
    string TargetUrl,
    IReadOnlyList<string> EventPatterns,
    string? Secret = null,
    bool Active = true);

public sealed record UpdateWebhookReq(
    string? Name = null,
    string? TargetUrl = null,
    IReadOnlyList<string>? EventPatterns = null,
    string? Secret = null,
    bool? Active = null);

/// Minimal APIs for Notifications (My Notifications), Retention Policies, Webhooks, and Telemetry.
public static class InfraGovernanceApi
{
    public static void MapInfraGovernanceApi(this WebApplication app)
    {
        // ============================================================
        // 1. Notifications / My Notifications (/api/notifications)
        // ============================================================
        var notifications = app.MapGroup("/api/notifications");

        notifications.MapGet("", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            bool? unreadOnly,
            bool? includeDismissed,
            string? category,
            int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return svc.ListForUser(
                    uid,
                    unreadOnly: unreadOnly ?? false,
                    includeDismissed: includeDismissed ?? false,
                    category: category,
                    limit: limit ?? 100);
            }));

        notifications.MapGet("/unread-count", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return new { unreadCount = svc.UnreadCount(uid) };
            }));

        notifications.MapPost("", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            SendNotificationReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);

                var targetUserId = req.UserId is int tid && tid > 0 ? tid : uid;
                var bookId = req.BookId ?? PlatformHttp.ReadBookId(http);
                if (targetUserId != uid)
                    access.RequirePermission(uid, bookId, Permissions.SettingsManage);

                var severity = NotificationSeverityLevel.Info;
                if (!string.IsNullOrWhiteSpace(req.Severity))
                {
                    if (!Enum.TryParse<NotificationSeverityLevel>(req.Severity.Trim(), ignoreCase: true, out severity))
                        throw new ArgumentException($"无效的通知级别：{req.Severity}（可选：Info / Success / Warning / Error）");
                }

                var created = svc.Send(
                    userId: targetUserId,
                    category: string.IsNullOrWhiteSpace(req.Category) ? "system" : req.Category,
                    title: req.Title,
                    message: req.Message,
                    severity: severity,
                    bookId: bookId,
                    actionRoute: req.ActionRoute,
                    force: req.Force);

                if (created == null)
                    return (object)new { suppressed = true, reason = "目标用户已关闭该分类的通知偏好" };

                return created;
            }, StatusCodes.Status201Created));

        notifications.MapPost("/{id:long}/read", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            long id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return svc.MarkRead(uid, id);
            }));

        notifications.MapPost("/read-all", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            string? category) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                var count = svc.MarkAllRead(uid, category);
                return new { ok = true, markedRead = count };
            }));

        notifications.MapDelete("/{id:long}", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            long id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                if (!svc.Dismiss(uid, id))
                    throw new NotFoundDomainException($"通知不存在：#{id}");
                return new { ok = true, dismissedId = id };
            }));

        notifications.MapGet("/settings", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return svc.GetSettings(uid);
            }));

        notifications.MapPut("/settings", (
            HttpContext http,
            AccessControlService access,
            INotificationService svc,
            UpdateNotificationSettingReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return svc.UpdateSetting(uid, req.Category, req.Enabled, req.EmailDigest);
            }));

        // ============================================================
        // 2. Retention Policies (/api/infra/retention)
        // ============================================================
        var retention = app.MapGroup("/api/infra/retention");

        retention.MapGet("", (
            HttpContext http,
            AccessControlService access,
            IRetentionPolicyService svc,
            int? bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scopeBookId = bookId ?? PlatformHttp.ReadBookId(http);
                access.RequirePermission(uid, scopeBookId, Permissions.SettingsRead);
                return svc.ListPolicies(bookId);
            }));

        retention.MapPost("", (
            HttpContext http,
            AccessControlService access,
            IRetentionPolicyService svc,
            UpsertRetentionPolicyReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scopeBookId = req.BookId ?? PlatformHttp.ReadBookId(http);
                access.RequirePermission(uid, scopeBookId, Permissions.SettingsManage);

                if (string.IsNullOrWhiteSpace(req.Target)
                    || !Enum.TryParse<RetentionTarget>(req.Target.Trim(), ignoreCase: true, out var target))
                {
                    throw new ArgumentException($"无效的保留目标：{req.Target}（可选：AuthAudit / RuntimeLogs / Notifications / BackgroundJobs / OutboxEmails / Backups）");
                }

                return svc.UpsertPolicy(uid, target, req.RetentionDays, req.Enabled, req.BookId);
            }));

        retention.MapPost("/{id:int}/run", (
            HttpContext http,
            AccessControlService access,
            IRetentionPolicyService svc,
            int id,
            bool? dryRun) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.SettingsManage);
                return svc.RunPolicy(uid, id, dryRun ?? true);
            }));

        retention.MapPost("/run-all", (
            HttpContext http,
            AccessControlService access,
            IRetentionPolicyService svc,
            bool? dryRun,
            int? bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var scopeBookId = bookId ?? PlatformHttp.ReadBookId(http);
                access.RequirePermission(uid, scopeBookId, Permissions.SettingsManage);
                return svc.RunAllDue(uid, dryRun ?? true, bookId);
            }));

        // ============================================================
        // 3. Webhooks (/api/books/{bookId:int}/webhooks)
        // ============================================================
        var webhooks = app.MapGroup("/api/books/{bookId:int}/webhooks");

        webhooks.MapGet("", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListSubscriptions(bookId);
            }));

        webhooks.MapPost("", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId,
            CreateWebhookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.CreateSubscription(
                    bookId,
                    uid,
                    req.Name,
                    req.TargetUrl,
                    req.EventPatterns ?? [],
                    req.Secret,
                    req.Active);
            }, StatusCodes.Status201Created));

        webhooks.MapPut("/{id:int}", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId,
            int id,
            UpdateWebhookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpdateSubscription(
                    bookId,
                    id,
                    req.Name,
                    req.TargetUrl,
                    req.EventPatterns,
                    req.Secret,
                    req.Active);
            }));

        webhooks.MapDelete("/{id:int}", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId,
            int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                if (!svc.DeleteSubscription(bookId, id))
                    throw new NotFoundDomainException($"Webhook 订阅不存在：#{id}");
                return new { ok = true, deletedId = id };
            }));

        webhooks.MapPost("/{id:int}/test", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId,
            int id,
            bool? dryRun) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return await svc.SendTestAsync(bookId, id, dryRun ?? false, http.RequestAborted);
            }));

        webhooks.MapGet("/deliveries", (
            HttpContext http,
            AccessControlService access,
            IWebhookService svc,
            int bookId,
            int? subscriptionId,
            int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListDeliveries(bookId, subscriptionId, limit ?? 100);
            }));

        // ============================================================
        // 4. Telemetry (/api/infra/telemetry)
        // ============================================================
        var telemetry = app.MapGroup("/api/infra/telemetry");

        telemetry.MapGet("", (
            HttpContext http,
            AccessControlService access,
            ITelemetryCollector collector) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                var scopeBookId = PlatformHttp.ReadBookId(http);
                if (!access.HasPermission(uid, scopeBookId, Permissions.SettingsRead)
                    && !access.HasPermission(uid, scopeBookId, Permissions.AuditRead))
                {
                    access.RequirePermission(uid, scopeBookId, Permissions.SettingsRead);
                }
                return collector.GetOverview();
            }));

        telemetry.MapPost("/reset", (
            HttpContext http,
            AccessControlService access,
            ITelemetryCollector collector) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.SettingsManage);
                collector.Reset();
                return new { ok = true, resetAtUtc = DateTime.UtcNow };
            }));
    }

    static async Task<IResult> RunAsync(Func<Task<object?>> action, int successStatus = StatusCodes.Status200OK)
    {
        try
        {
            var data = await action();
            return successStatus switch
            {
                StatusCodes.Status201Created => Results.Json(data, statusCode: StatusCodes.Status201Created),
                StatusCodes.Status204NoContent => Results.NoContent(),
                _ => Results.Ok(data)
            };
        }
        catch (UnauthorizedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (ForbiddenDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "forbidden", requiredPermission = e.RequiredPermission }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NotFoundDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConflictDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "conflict" }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (ArgumentException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
        catch (FormatException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
    }
}
