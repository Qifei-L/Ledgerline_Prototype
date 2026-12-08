using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.Abstractions;

// ============================================================
// 1. Notifications / My Notifications
// ============================================================

/// Severity level for in-app user notifications.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NotificationSeverityLevel
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

/// In-app notification item delivered to a specific platform user.
public sealed class UserNotification
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public int? BookId { get; set; }
    public string Category { get; set; } = "system";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? ActionRoute { get; set; }
    public NotificationSeverityLevel Severity { get; set; } = NotificationSeverityLevel.Info;
    public bool IsRead { get; set; }
    public bool Dismissed { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAtUtc { get; set; }

    public UserNotification Clone() => new()
    {
        Id = Id,
        UserId = UserId,
        BookId = BookId,
        Category = Category,
        Title = Title,
        Message = Message,
        ActionRoute = ActionRoute,
        Severity = Severity,
        IsRead = IsRead,
        Dismissed = Dismissed,
        CreatedAtUtc = CreatedAtUtc,
        ReadAtUtc = ReadAtUtc
    };
}

/// Per-user notification opt-in and digest preference for a notification category.
public sealed class MyNotificationSetting
{
    public int UserId { get; set; }
    public string Category { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool EmailDigest { get; set; }

    public MyNotificationSetting Clone() => new()
    {
        UserId = UserId,
        Category = Category,
        Enabled = Enabled,
        EmailDigest = EmailDigest
    };
}

/// Port for in-app user notifications, unread counts, and My Notifications opt-in preferences.
public interface INotificationService
{
    UserNotification? Send(
        int userId,
        string category,
        string title,
        string message,
        NotificationSeverityLevel severity = NotificationSeverityLevel.Info,
        int? bookId = null,
        string? actionRoute = null,
        bool force = false);

    IReadOnlyList<UserNotification> ListForUser(
        int userId,
        bool unreadOnly = false,
        bool includeDismissed = false,
        string? category = null,
        int limit = 100);

    int UnreadCount(int userId);
    UserNotification MarkRead(int userId, long notificationId);
    int MarkAllRead(int userId, string? category = null);
    bool Dismiss(int userId, long notificationId);
    IReadOnlyList<MyNotificationSetting> GetSettings(int userId);
    MyNotificationSetting UpdateSetting(int userId, string category, bool enabled, bool emailDigest = false);
    int PurgeOlderThan(DateTime cutoffUtc, bool dryRun = false, int? bookId = null);
}

// ============================================================
// 2. Retention Policies
// ============================================================

/// Data category managed by automated or on-demand retention policies.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RetentionTarget
{
    AuthAudit = 0,
    RuntimeLogs = 1,
    Notifications = 2,
    BackgroundJobs = 3,
    OutboxEmails = 4,
    Backups = 5
}

/// Retention schedule configuration for a specific data target (global or book-scoped).
public sealed class RetentionPolicy
{
    public int Id { get; set; }
    public int? BookId { get; set; }
    public RetentionTarget Target { get; set; }
    public int RetentionDays { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTime? LastRunAtUtc { get; set; }
    public int LastPurgedCount { get; set; }

    public RetentionPolicy Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Target = Target,
        RetentionDays = RetentionDays,
        Enabled = Enabled,
        LastRunAtUtc = LastRunAtUtc,
        LastPurgedCount = LastPurgedCount
    };
}

/// Execution summary produced by running a retention policy in dry-run or live cleanup mode.
public sealed record RetentionRunResult(
    int PolicyId,
    RetentionTarget Target,
    bool DryRun,
    int CandidateCount,
    int PurgedCount,
    DateTime CutoffUtc,
    DateTime ExecutedAtUtc);

/// Port for configuring and running data retention policies with dry-run preview support.
public interface IRetentionPolicyService
{
    IReadOnlyList<RetentionPolicy> ListPolicies(int? bookId = null);

    RetentionPolicy UpsertPolicy(
        int actorUserId,
        RetentionTarget target,
        int retentionDays,
        bool enabled = true,
        int? bookId = null);

    RetentionRunResult RunPolicy(int actorUserId, int policyId, bool dryRun = true);
    IReadOnlyList<RetentionRunResult> RunAllDue(int actorUserId, bool dryRun = true, int? bookId = null);
}

// ============================================================
// 3. Webhooks
// ============================================================

/// Outbound HTTP webhook subscription registered for a book and one or more event patterns.
public sealed class WebhookSubscription
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Name { get; set; } = "";
    public string TargetUrl { get; set; } = "";
    public List<string> EventPatterns { get; set; } = [];
    public string SecretMasked { get; set; } = "";
    public bool Active { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int? CreatedByUserId { get; set; }

    public WebhookSubscription Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Name = Name,
        TargetUrl = TargetUrl,
        EventPatterns = [.. EventPatterns],
        SecretMasked = SecretMasked,
        Active = Active,
        CreatedAtUtc = CreatedAtUtc,
        CreatedByUserId = CreatedByUserId
    };
}

/// Recorded delivery attempt for a webhook dispatch or test ping.
public sealed class WebhookDeliveryLog
{
    public long Id { get; set; }
    public int SubscriptionId { get; set; }
    public int BookId { get; set; }
    public long EventId { get; set; }
    public string EventType { get; set; } = "";
    public string TargetUrl { get; set; } = "";
    public string RequestSignature { get; set; } = "";
    public int? StatusCode { get; set; }
    public bool Success { get; set; }
    public double DurationMs { get; set; }
    public string? Error { get; set; }
    public DateTime AttemptedAtUtc { get; set; } = DateTime.UtcNow;

    public WebhookDeliveryLog Clone() => new()
    {
        Id = Id,
        SubscriptionId = SubscriptionId,
        BookId = BookId,
        EventId = EventId,
        EventType = EventType,
        TargetUrl = TargetUrl,
        RequestSignature = RequestSignature,
        StatusCode = StatusCode,
        Success = Success,
        DurationMs = DurationMs,
        Error = Error,
        AttemptedAtUtc = AttemptedAtUtc
    };
}

/// Port for managing book-scoped webhook subscriptions, HMAC-signed dispatch, and delivery logs.
public interface IWebhookService
{
    IReadOnlyList<WebhookSubscription> ListSubscriptions(int bookId);

    WebhookSubscription CreateSubscription(
        int bookId,
        int actorUserId,
        string name,
        string targetUrl,
        IEnumerable<string> eventPatterns,
        string? secret = null,
        bool active = true);

    WebhookSubscription UpdateSubscription(
        int bookId,
        int subscriptionId,
        string? name = null,
        string? targetUrl = null,
        IEnumerable<string>? eventPatterns = null,
        string? secret = null,
        bool? active = null);

    bool DeleteSubscription(int bookId, int subscriptionId);
    Task<IReadOnlyList<WebhookDeliveryLog>> DispatchEventAsync(DomainEvent domainEvent, CancellationToken ct = default);
    Task<WebhookDeliveryLog> SendTestAsync(int bookId, int subscriptionId, bool dryRun = false, CancellationToken ct = default);
    IReadOnlyList<WebhookDeliveryLog> ListDeliveries(int bookId, int? subscriptionId = null, int limit = 100);
}

// ============================================================
// 4. Telemetry
// ============================================================

/// Aggregated latency and error statistics for a single HTTP route or tracked operation.
public sealed record EndpointMetricSnapshot(
    string RouteKey,
    long TotalCount,
    long ErrorCount,
    double AvgMs,
    double P95Ms,
    double MaxMs,
    DateTime LastSeenUtc);

/// Individual slow operation (>= 500ms) or server error captured for diagnostics.
public sealed record SlowOperationEntry(
    long Id,
    string Operation,
    string? Route,
    int? StatusCode,
    double DurationMs,
    bool IsError,
    string? Detail,
    DateTime TimestampUtc);

/// Process-wide telemetry summary covering request throughput, latency distribution, and slow/failing operations.
public sealed record TelemetryOverview(
    DateTime StartedAtUtc,
    long TotalRequests,
    long TotalErrors,
    int InFlightRequests,
    double OverallAvgMs,
    IReadOnlyList<EndpointMetricSnapshot> Endpoints,
    IReadOnlyList<SlowOperationEntry> SlowOperations);

/// Port for lightweight in-process HTTP request and domain operation telemetry collection.
public interface ITelemetryCollector
{
    void RecordRequest(string method, string route, int statusCode, double durationMs, string? errorDetail = null);
    void RecordOperation(string operation, double durationMs, bool isError = false, string? route = null, string? detail = null);
    void IncrementInFlight();
    void DecrementInFlight();
    TelemetryOverview GetOverview();
    void Reset();
}
