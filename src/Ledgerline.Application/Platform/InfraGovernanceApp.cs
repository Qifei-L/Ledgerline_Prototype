using Ledgerline.Application.Governance;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

// ---------- Request DTOs（原在 API 里，挪到应用层，API 只转发） ----------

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

/// 通知、数据保留、Webhook、运行指标的应用层入口：授权在这里做，API 只转发。
/// 通知、保留策略、运行指标不属于某一个账套（账套可选），在这里直接查用户和权限；Webhook 按账套，经统一入口。
public sealed class InfraGovernanceApp(
    AccessControlService access,
    BookCommandExecutor exec,
    INotificationService notifications,
    IRetentionPolicyService retention,
    IWebhookService webhooks,
    ITelemetryCollector telemetry)
{
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes webhook subscriptions only; nothing is posted")));

    // ---------- 我的通知（只看自己的） ----------

    public IReadOnlyList<UserNotification> Notifications(int userId, bool unreadOnly, bool includeDismissed, string? category, int limit)
    {
        access.RequireActiveUser(userId);
        return notifications.ListForUser(userId, unreadOnly: unreadOnly, includeDismissed: includeDismissed, category: category, limit: limit);
    }

    public int UnreadNotificationCount(int userId)
    {
        access.RequireActiveUser(userId);
        return notifications.UnreadCount(userId);
    }

    /// 发给自己不用额外权限；发给别人要设置管理权限。被对方的通知偏好挡掉时返回 null。
    public UserNotification? SendNotification(int userId, int? requestBookId, SendNotificationReq r)
    {
        access.RequireActiveUser(userId);

        var targetUserId = r.UserId is int tid && tid > 0 ? tid : userId;
        var bookId = r.BookId ?? requestBookId;
        if (targetUserId != userId)
            access.RequirePermission(userId, bookId, Permissions.SettingsManage);

        var severity = NotificationSeverityLevel.Info;
        if (!string.IsNullOrWhiteSpace(r.Severity))
        {
            if (!Enum.TryParse<NotificationSeverityLevel>(r.Severity.Trim(), ignoreCase: true, out severity))
                throw new ArgumentException(L.T("Invalid notification level: {0} (available: Info / Success / Warning / Error)", r.Severity));
        }

        return notifications.Send(
            userId: targetUserId,
            category: string.IsNullOrWhiteSpace(r.Category) ? "system" : r.Category,
            title: r.Title,
            message: r.Message,
            severity: severity,
            bookId: bookId,
            actionRoute: r.ActionRoute,
            force: r.Force);
    }

    public UserNotification MarkNotificationRead(int userId, long id)
    {
        access.RequireActiveUser(userId);
        return notifications.MarkRead(userId, id);
    }

    public int MarkAllNotificationsRead(int userId, string? category)
    {
        access.RequireActiveUser(userId);
        return notifications.MarkAllRead(userId, category);
    }

    public void DismissNotification(int userId, long id)
    {
        access.RequireActiveUser(userId);
        if (!notifications.Dismiss(userId, id))
            throw new NotFoundDomainException(L.T("Notification does not exist: #{0}", id));
    }

    public IReadOnlyList<MyNotificationSetting> NotificationSettings(int userId)
    {
        access.RequireActiveUser(userId);
        return notifications.GetSettings(userId);
    }

    public MyNotificationSetting UpdateNotificationSetting(int userId, UpdateNotificationSettingReq r)
    {
        access.RequireActiveUser(userId);
        return notifications.UpdateSetting(userId, r.Category, r.Enabled, r.EmailDigest);
    }

    // ---------- 数据保留策略（账套可选：不给账套就是平台级） ----------

    public IReadOnlyList<RetentionPolicy> RetentionPolicies(int userId, int? bookId, int? requestBookId)
    {
        access.RequirePermission(userId, bookId ?? requestBookId, Permissions.SettingsRead);
        return retention.ListPolicies(bookId);
    }

    public RetentionPolicy UpsertRetentionPolicy(int userId, int? requestBookId, UpsertRetentionPolicyReq r)
    {
        access.RequirePermission(userId, r.BookId ?? requestBookId, Permissions.SettingsManage);

        if (string.IsNullOrWhiteSpace(r.Target)
            || !Enum.TryParse<RetentionTarget>(r.Target.Trim(), ignoreCase: true, out var target))
        {
            throw new ArgumentException(L.T("Invalid retention target: {0} (available: AuthAudit / RuntimeLogs / Notifications / BackgroundJobs / OutboxEmails / Backups)", r.Target));
        }

        return retention.UpsertPolicy(userId, target, r.RetentionDays, r.Enabled, r.BookId);
    }

    public RetentionRunResult RunRetentionPolicy(int userId, int? requestBookId, int id, bool dryRun)
    {
        access.RequirePermission(userId, requestBookId, Permissions.SettingsManage);
        return retention.RunPolicy(userId, id, dryRun);
    }

    public IReadOnlyList<RetentionRunResult> RunAllRetentionPolicies(int userId, int? bookId, int? requestBookId, bool dryRun)
    {
        access.RequirePermission(userId, bookId ?? requestBookId, Permissions.SettingsManage);
        return retention.RunAllDue(userId, dryRun, bookId);
    }

    // ---------- Webhook（按账套） ----------

    public IReadOnlyList<WebhookSubscription> Webhooks(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, _ => webhooks.ListSubscriptions(c.BookId));

    public WebhookSubscription CreateWebhook(Caller c, CreateWebhookReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.WebhookCreated,
            _ => webhooks.CreateSubscription(c.BookId, c.UserId, r.Name, r.TargetUrl, r.EventPatterns ?? [], r.Secret, r.Active),
            w => $"#{w.Id} {w.Name}");

    public WebhookSubscription UpdateWebhook(Caller c, int id, UpdateWebhookReq r) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.WebhookUpdated,
            _ => webhooks.UpdateSubscription(c.BookId, id, r.Name, r.TargetUrl, r.EventPatterns, r.Secret, r.Active),
            w => $"#{w.Id} {w.Name}");

    public int DeleteWebhook(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, NoPosting, AuditAction.WebhookDeleted, _ =>
        {
            if (!webhooks.DeleteSubscription(c.BookId, id))
                throw new NotFoundDomainException(L.T("Webhook subscription does not exist: #{0}", id));
            return id;
        }, x => $"#{x}");

    /// 测试发送是异步的外部请求，不能放进账套锁里：先经统一入口查权限，再发。
    public async Task<WebhookDeliveryLog> TestWebhookAsync(Caller c, int id, bool dryRun, CancellationToken ct)
    {
        exec.Read(c, Permissions.SettingsManage, _ => 0);
        return await webhooks.SendTestAsync(c.BookId, id, dryRun, ct);
    }

    public IReadOnlyList<WebhookDeliveryLog> WebhookDeliveries(Caller c, int? subscriptionId, int limit) =>
        exec.Read(c, Permissions.SettingsRead, _ => webhooks.ListDeliveries(c.BookId, subscriptionId, limit));

    // ---------- 运行指标 ----------

    /// 设置读或审计读二选一；都没有时按设置读报错。
    public TelemetryOverview TelemetryOverview(int userId, int? requestBookId)
    {
        access.RequireActiveUser(userId);
        if (!access.HasPermission(userId, requestBookId, Permissions.SettingsRead)
            && !access.HasPermission(userId, requestBookId, Permissions.AuditRead))
        {
            access.RequirePermission(userId, requestBookId, Permissions.SettingsRead);
        }
        return telemetry.GetOverview();
    }

    public void ResetTelemetry(int userId, int? requestBookId)
    {
        access.RequirePermission(userId, requestBookId, Permissions.SettingsManage);
        telemetry.Reset();
    }
}
