using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Notifications (My Notifications), Retention Policies, Webhooks, and Telemetry — forward to InfraGovernanceApp.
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
            InfraGovernanceApp gov,
            bool? unreadOnly,
            bool? includeDismissed,
            string? category,
            int? limit) =>
            PlatformHttp.Run(() => gov.Notifications(
                PlatformHttp.RequireUserId(http),
                unreadOnly ?? false,
                includeDismissed ?? false,
                category,
                limit ?? 100)));

        notifications.MapGet("/unread-count", (HttpContext http, InfraGovernanceApp gov) =>
            PlatformHttp.Run(() => new { unreadCount = gov.UnreadNotificationCount(PlatformHttp.RequireUserId(http)) }));

        notifications.MapPost("", (HttpContext http, InfraGovernanceApp gov, SendNotificationReq req) =>
            PlatformHttp.Run(() =>
            {
                var created = gov.SendNotification(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http), req);
                if (created == null)
                    return (object)new { suppressed = true, reason = L.T("The target user has turned off notifications for this category") };
                return created;
            }, StatusCodes.Status201Created));

        notifications.MapPost("/{id:long}/read", (HttpContext http, InfraGovernanceApp gov, long id) =>
            PlatformHttp.Run(() => gov.MarkNotificationRead(PlatformHttp.RequireUserId(http), id)));

        notifications.MapPost("/read-all", (HttpContext http, InfraGovernanceApp gov, string? category) =>
            PlatformHttp.Run(() => new { ok = true, markedRead = gov.MarkAllNotificationsRead(PlatformHttp.RequireUserId(http), category) }));

        notifications.MapDelete("/{id:long}", (HttpContext http, InfraGovernanceApp gov, long id) =>
            PlatformHttp.Run(() =>
            {
                gov.DismissNotification(PlatformHttp.RequireUserId(http), id);
                return new { ok = true, dismissedId = id };
            }));

        notifications.MapGet("/settings", (HttpContext http, InfraGovernanceApp gov) =>
            PlatformHttp.Run(() => gov.NotificationSettings(PlatformHttp.RequireUserId(http))));

        notifications.MapPut("/settings", (HttpContext http, InfraGovernanceApp gov, UpdateNotificationSettingReq req) =>
            PlatformHttp.Run(() => gov.UpdateNotificationSetting(PlatformHttp.RequireUserId(http), req)));

        // ============================================================
        // 2. Retention Policies (/api/infra/retention)
        // ============================================================
        var retention = app.MapGroup("/api/infra/retention");

        retention.MapGet("", (HttpContext http, InfraGovernanceApp gov, int? bookId) =>
            PlatformHttp.Run(() => gov.RetentionPolicies(PlatformHttp.RequireUserId(http), bookId, PlatformHttp.ReadBookId(http))));

        retention.MapPost("", (HttpContext http, InfraGovernanceApp gov, UpsertRetentionPolicyReq req) =>
            PlatformHttp.Run(() => gov.UpsertRetentionPolicy(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http), req)));

        retention.MapPost("/{id:int}/run", (HttpContext http, InfraGovernanceApp gov, int id, bool? dryRun) =>
            PlatformHttp.Run(() => gov.RunRetentionPolicy(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http), id, dryRun ?? true)));

        retention.MapPost("/run-all", (HttpContext http, InfraGovernanceApp gov, bool? dryRun, int? bookId) =>
            PlatformHttp.Run(() => gov.RunAllRetentionPolicies(PlatformHttp.RequireUserId(http), bookId, PlatformHttp.ReadBookId(http), dryRun ?? true)));

        // ============================================================
        // 3. Webhooks (/api/books/{bookId:int}/webhooks)
        // ============================================================
        var webhooks = app.MapGroup("/api/books/{bookId:int}/webhooks");

        webhooks.MapGet("", (HttpContext http, InfraGovernanceApp gov) =>
            ApiExecutor.App(http, c => gov.Webhooks(c)));

        webhooks.MapPost("", (HttpContext http, InfraGovernanceApp gov, CreateWebhookReq req) =>
            ApiExecutor.App(http, c => gov.CreateWebhook(c, req), StatusCodes.Status201Created));

        webhooks.MapPut("/{id:int}", (HttpContext http, InfraGovernanceApp gov, int id, UpdateWebhookReq req) =>
            ApiExecutor.App(http, c => gov.UpdateWebhook(c, id, req)));

        webhooks.MapDelete("/{id:int}", (HttpContext http, InfraGovernanceApp gov, int id) =>
            ApiExecutor.App(http, c =>
            {
                gov.DeleteWebhook(c, id);
                return new { ok = true, deletedId = id };
            }));

        webhooks.MapPost("/{id:int}/test", (HttpContext http, InfraGovernanceApp gov, int id, bool? dryRun) =>
            RunAsync(async () => await gov.TestWebhookAsync(PlatformHttp.CallerOf(http), id, dryRun ?? false, http.RequestAborted)));

        webhooks.MapGet("/deliveries", (HttpContext http, InfraGovernanceApp gov, int? subscriptionId, int? limit) =>
            ApiExecutor.App(http, c => gov.WebhookDeliveries(c, subscriptionId, limit ?? 100)));

        // ============================================================
        // 4. Telemetry (/api/infra/telemetry)
        // ============================================================
        var telemetry = app.MapGroup("/api/infra/telemetry");

        telemetry.MapGet("", (HttpContext http, InfraGovernanceApp gov) =>
            PlatformHttp.Run(() => gov.TelemetryOverview(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http))));

        telemetry.MapPost("/reset", (HttpContext http, InfraGovernanceApp gov) =>
            PlatformHttp.Run(() =>
            {
                gov.ResetTelemetry(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http));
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
