using System.Text.Json;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Logging;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Infrastructure.Governance;

/// Thread-safe in-memory notification center supporting per-user opt-in preferences (My Notifications)
/// and automatic subscription to IDomainEventBus.
public sealed class InMemoryNotificationService : INotificationService, IDisposable
{
    public const int MaxStoredNotifications = 10_000;

    public static readonly IReadOnlyList<string> DefaultCategories =
    [
        "approval",
        "overdue",
        "backup",
        "job",
        "security",
        "system"
    ];

    readonly object _lock = new();
    /// Where notifications and personal preferences are kept: in memory by default; in postgres mode replaced by tables of the management database.
    readonly INotificationStore _store;
    readonly IUserStore? _users;
    readonly IMembershipStore? _memberships;
    readonly ILogger<InMemoryNotificationService>? _logger;
    readonly IDisposable? _eventSubscription;

    int _disposed;

    public InMemoryNotificationService(
        IDomainEventBus? eventBus = null,
        IUserStore? users = null,
        IMembershipStore? memberships = null,
        ILogger<InMemoryNotificationService>? logger = null,
        INotificationStore? store = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _users = users;
        _memberships = memberships;
        _logger = logger;

        if (eventBus != null)
            _eventSubscription = eventBus.Subscribe(HandleDomainEventAsync);
    }

    public UserNotification? Send(
        int userId,
        string category,
        string title,
        string message,
        NotificationSeverityLevel severity = NotificationSeverityLevel.Info,
        int? bookId = null,
        string? actionRoute = null,
        bool force = false)
    {
        if (userId <= 0)
            throw new ArgumentException(L.T("The user identifier (UserId) must be a positive integer"));

        var normalizedTitle = title?.Trim() ?? "";
        if (normalizedTitle.Length == 0)
            throw new ArgumentException(L.T("The notification title cannot be empty"));

        var normalizedCategory = NormalizeCategory(category);
        var normalizedMessage = message?.Trim() ?? "";
        var normalizedRoute = string.IsNullOrWhiteSpace(actionRoute) ? null : actionRoute.Trim();

        lock (_lock)
        {
            if (!force && !IsCategoryEnabledUnlocked(userId, normalizedCategory))
                return null;

            var item = new UserNotification
            {
                UserId = userId,
                BookId = bookId,
                Category = normalizedCategory,
                Title = normalizedTitle,
                Message = normalizedMessage,
                ActionRoute = normalizedRoute,
                Severity = severity,
                IsRead = false,
                Dismissed = false,
                CreatedAtUtc = DateTime.UtcNow,
                ReadAtUtc = null
            };

            return _store.Add(item, MaxStoredNotifications);
        }
    }

    public IReadOnlyList<UserNotification> ListForUser(
        int userId,
        bool unreadOnly = false,
        bool includeDismissed = false,
        string? category = null,
        int limit = 100)
    {
        if (userId <= 0)
            return [];

        var take = Math.Clamp(limit, 1, 500);
        var catFilter = string.IsNullOrWhiteSpace(category) ? null : NormalizeCategory(category);

        lock (_lock)
        {
            return _store.List(userId, unreadOnly, includeDismissed, catFilter, take);
        }
    }

    public int UnreadCount(int userId)
    {
        if (userId <= 0)
            return 0;

        lock (_lock)
        {
            return _store.UnreadCount(userId);
        }
    }

    public UserNotification MarkRead(int userId, long notificationId)
    {
        lock (_lock)
        {
            return _store.MarkRead(userId, notificationId, DateTime.UtcNow)
                ?? throw new NotFoundDomainException(L.T("Notification does not exist: #{0}", notificationId));
        }
    }

    public int MarkAllRead(int userId, string? category = null)
    {
        var catFilter = string.IsNullOrWhiteSpace(category) ? null : NormalizeCategory(category);

        lock (_lock)
        {
            return _store.MarkAllRead(userId, catFilter, DateTime.UtcNow);
        }
    }

    public bool Dismiss(int userId, long notificationId)
    {
        lock (_lock)
        {
            return _store.Dismiss(userId, notificationId, DateTime.UtcNow);
        }
    }

    public IReadOnlyList<MyNotificationSetting> GetSettings(int userId)
    {
        if (userId <= 0)
            throw new ArgumentException(L.T("The user identifier (UserId) must be a positive integer"));

        lock (_lock)
        {
            var result = new List<MyNotificationSetting>(DefaultCategories.Count + 4);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var saved_ = _store.Settings(userId).ToDictionary(s => s.Category);

            foreach (var cat in DefaultCategories)
            {
                seen.Add(cat);
                if (saved_.TryGetValue(cat, out var saved))
                {
                    result.Add(saved.Clone());
                }
                else
                {
                    result.Add(new MyNotificationSetting
                    {
                        UserId = userId,
                        Category = cat,
                        Enabled = true,
                        EmailDigest = false
                    });
                }
            }

            foreach (var kv in saved_.Where(x => !seen.Contains(x.Key))
                         .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(kv.Value.Clone());
            }

            return result;
        }
    }

    public MyNotificationSetting UpdateSetting(int userId, string category, bool enabled, bool emailDigest = false)
    {
        if (userId <= 0)
            throw new ArgumentException(L.T("The user identifier (UserId) must be a positive integer"));

        var raw = category?.Trim() ?? "";
        if (raw.Length == 0)
            throw new ArgumentException(L.T("The notification category (Category) cannot be empty"));

        var normalized = NormalizeCategory(raw);
        var setting = new MyNotificationSetting
        {
            UserId = userId,
            Category = normalized,
            Enabled = enabled,
            EmailDigest = emailDigest
        };

        lock (_lock)
        {
            _store.PutSetting(setting);
            return setting.Clone();
        }
    }

    public int PurgeOlderThan(DateTime cutoffUtc, bool dryRun = false, int? bookId = null)
    {
        lock (_lock)
        {
            return _store.PurgeOlderThan(cutoffUtc, dryRun, bookId);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            _eventSubscription?.Dispose();
    }

    // ---------- Domain Event Auto-Subscription ----------

    Task HandleDomainEventAsync(DomainEvent ev, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return Task.CompletedTask;

        try
        {
            var eventType = ev.EventType?.Trim() ?? "";
            if (eventType.Length == 0)
                return Task.CompletedTask;

            // Avoid notification recursion or overly noisy queue-enqueue events
            if (eventType.StartsWith("notification.", StringComparison.OrdinalIgnoreCase)
                || eventType.Equals("job.enqueued", StringComparison.OrdinalIgnoreCase))
            {
                return Task.CompletedTask;
            }

            var (category, severity, title, route) = ClassifyEvent(ev, eventType);
            var recipients = ResolveRecipients(ev);
            if (recipients.Count == 0)
                return Task.CompletedTask;

            var message = BuildEventMessage(ev);
            foreach (var uid in recipients)
            {
                Send(uid, category, title, message, severity, ev.BookId, route);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to project domain event {EventType} (#{EventId}) into user notifications",
                ev.EventType, ev.Id);
        }

        return Task.CompletedTask;
    }

    static (string Category, NotificationSeverityLevel Severity, string Title, string? ActionRoute) ClassifyEvent(
        DomainEvent ev,
        string eventType)
    {
        var lower = eventType.ToLowerInvariant();
        var isError = lower.Contains("fail") || lower.Contains("error") || lower.Contains("dead_letter") || lower.Contains("deadletter");
        var isWarning = lower.Contains("overdue") || lower.Contains("reject") || lower.Contains("revoke") || lower.Contains("cancel");
        var isSuccess = lower.Contains("succeed") || lower.Contains("approved") || lower.Contains("completed") || lower.Contains("posted");

        var severity = isError
            ? NotificationSeverityLevel.Error
            : isWarning
                ? NotificationSeverityLevel.Warning
                : isSuccess
                    ? NotificationSeverityLevel.Success
                    : NotificationSeverityLevel.Info;

        if (lower.Contains("overdue"))
            return ("overdue", NotificationSeverityLevel.Warning, L.T("Due reminder: {0}", ev.EventType), "/approvals");

        if (lower.StartsWith("approval."))
            return ("approval", severity, L.T("Approval notice: {0}", ev.EventType), "/approvals");

        if (lower.StartsWith("backup."))
            return ("backup", severity, L.T("Backup notice: {0}", ev.EventType), "/settings");

        if (lower.StartsWith("job."))
            return ("job", severity, L.T("Background job: {0}", ev.EventType), "/jobs");

        if (lower.StartsWith("auth.") || lower.StartsWith("security.") || lower.StartsWith("user.") || lower.StartsWith("role."))
            return ("security", severity, L.T("Security notice: {0}", ev.EventType), "/audit");

        return ("system", severity, L.T("System event: {0}", ev.EventType), "/notifications");
    }

    HashSet<int> ResolveRecipients(DomainEvent ev)
    {
        var recipients = new HashSet<int>();

        // 1. Check explicit target user IDs in PayloadJson if present
        if (!string.IsNullOrWhiteSpace(ev.PayloadJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(ev.PayloadJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    TryAddUserIdProperty(doc.RootElement, "targetUserId", recipients);
                    TryAddUserIdProperty(doc.RootElement, "approverUserId", recipients);
                    TryAddUserIdProperty(doc.RootElement, "recipientUserId", recipients);
                    TryAddUserIdProperty(doc.RootElement, "userId", recipients);
                }
            }
            catch
            {
                // Ignore malformed payload JSON during best-effort notification routing
            }
        }

        // 2. Fall back to active members of the event's book
        if (recipients.Count == 0 && ev.BookId is int bid && _memberships != null)
        {
            foreach (var mem in _memberships.ListByBook(bid))
            {
                if (_users == null)
                {
                    recipients.Add(mem.UserId);
                }
                else
                {
                    var u = _users.FindById(mem.UserId);
                    if (u != null && u.IsActive)
                        recipients.Add(u.Id);
                }
            }
        }

        // 3. Fall back to actor user
        if (recipients.Count == 0 && ev.ActorUserId is int actorId && actorId > 0)
            recipients.Add(actorId);

        // 4. Final fallback: active super admins
        if (recipients.Count == 0 && _users != null)
        {
            foreach (var u in _users.List())
            {
                if (u.IsSuperAdmin && u.IsActive)
                    recipients.Add(u.Id);
            }
        }

        return recipients;
    }

    static void TryAddUserIdProperty(JsonElement obj, string propName, HashSet<int> target)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(propName, StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Number
                && prop.Value.TryGetInt32(out var id)
                && id > 0)
            {
                target.Add(id);
            }
        }
    }

    static string BuildEventMessage(DomainEvent ev)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(ev.EntityType))
        {
            parts.Add(string.IsNullOrWhiteSpace(ev.EntityId)
                ? ev.EntityType
                : $"{ev.EntityType} #{ev.EntityId}");
        }
        if (ev.BookId is int bid)
            parts.Add($"Book #{bid}");

        var header = parts.Count > 0 ? string.Join(" · ", parts) : ev.EventType;
        var payload = ev.PayloadJson?.Trim() ?? "";
        if (payload.Length > 0 && payload != "{}")
        {
            if (payload.Length > 240)
                payload = payload[..240] + "...";
            return $"{header} | {payload}";
        }
        return header;
    }

    bool IsCategoryEnabledUnlocked(int userId, string category)
    {
        return _store.Setting(userId, category) is not { } setting || setting.Enabled;
    }

    static string NormalizeCategory(string? category)
    {
        var trimmed = category?.Trim().ToLowerInvariant() ?? "";
        return trimmed.Length == 0 ? "system" : trimmed;
    }
}

/// Thread-safe in-memory data retention policy manager with pre-seeded defaults,
/// dry-run candidate previews, and safe execution across platform stores.
public sealed class InMemoryRetentionPolicyService : IRetentionPolicyService
{
    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 3650;

    readonly object _lock = new();
    /// Where retention policies are kept: in memory by default; in postgres mode replaced by tables of the management database.
    readonly IRetentionPolicyStore _policies;
    readonly Dictionary<RetentionTarget, Func<DateTime, int?, bool, (int Candidates, int Purged)>> _customHandlers = new();
    /// "Cleaned" marks (login audit and background jobs are not really deleted, only a record is made): in memory by default; in postgres mode replaced by tables of the management database.
    readonly IRetentionPurgeStore _purged;
    const string AuditKind = "AuthAudit";
    const string JobKind = "BackgroundJobs";

    readonly INotificationService? _notifications;
    readonly IAuthAuditStore? _authAuditStore;
    readonly IJobQueueStore? _jobQueueStore;
    readonly IDomainEventBus? _eventBus;
    readonly ILogger<InMemoryRetentionPolicyService>? _logger;

    public InMemoryRetentionPolicyService(
        INotificationService? notifications = null,
        IAuthAuditStore? authAuditStore = null,
        IJobQueueStore? jobQueueStore = null,
        IDomainEventBus? eventBus = null,
        ILogger<InMemoryRetentionPolicyService>? logger = null,
        IRetentionPolicyStore? policies = null,
        IRetentionPurgeStore? purged = null)
    {
        _policies = policies ?? throw new ArgumentNullException(nameof(policies));
        _purged = purged ?? throw new ArgumentNullException(nameof(purged));
        _notifications = notifications;
        _authAuditStore = authAuditStore;
        _jobQueueStore = jobQueueStore;
        _eventBus = eventBus;
        _logger = logger;

        SeedDefaults();
    }

    /// Registers an optional external cleanup handler for a retention target (e.g., RuntimeLogs, OutboxEmails, Backups).
    public void RegisterTargetHandler(
        RetentionTarget target,
        Func<DateTime, int?, bool, (int Candidates, int Purged)> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
            _customHandlers[target] = handler;
    }

    public IReadOnlyList<RetentionPolicy> ListPolicies(int? bookId = null)
    {
        lock (_lock)
        {
            IEnumerable<RetentionPolicy> query = _policies.All();
            if (bookId is int bid)
                query = query.Where(p => p.BookId == bid || p.BookId == null);

            return query
                .OrderBy(p => p.BookId.HasValue ? 1 : 0)
                .ThenBy(p => p.BookId ?? 0)
                .ThenBy(p => p.Target)
                .ThenBy(p => p.Id)
                .Select(p => p.Clone())
                .ToList();
        }
    }

    public RetentionPolicy UpsertPolicy(
        int actorUserId,
        RetentionTarget target,
        int retentionDays,
        bool enabled = true,
        int? bookId = null)
    {
        if (retentionDays is < MinRetentionDays or > MaxRetentionDays)
            throw new ArgumentException(L.T("The retention days must be between {0} and {1}", MinRetentionDays, MaxRetentionDays));

        if (bookId is int bid && bid <= 0)
            throw new ArgumentException(L.T("The book identifier (BookId) must be a positive integer"));

        RetentionPolicy saved;
        lock (_lock)
        {
            var existing = _policies.FindByTarget(target, bookId);
            if (existing != null)
            {
                existing.RetentionDays = retentionDays;
                existing.Enabled = enabled;
                _policies.Save(existing);
                saved = existing.Clone();
            }
            else
            {
                saved = _policies.Add(new RetentionPolicy
                {
                    BookId = bookId,
                    Target = target,
                    RetentionDays = retentionDays,
                    Enabled = enabled,
                    LastRunAtUtc = null,
                    LastPurgedCount = 0
                });
            }
        }

        PublishRetentionEvent("retention.policy_updated", saved.BookId, saved.Id.ToString(), actorUserId, new
        {
            policyId = saved.Id,
            target = saved.Target.ToString(),
            retentionDays = saved.RetentionDays,
            enabled = saved.Enabled
        });

        return saved;
    }

    public RetentionRunResult RunPolicy(int actorUserId, int policyId, bool dryRun = true)
    {
        RetentionPolicy snapshot;
        Func<DateTime, int?, bool, (int Candidates, int Purged)>? customHandler;

        lock (_lock)
        {
            var existing = _policies.Find(policyId)
                ?? throw new NotFoundDomainException(L.T("Retention policy does not exist: #{0}", policyId));

            snapshot = existing.Clone();
            _customHandlers.TryGetValue(existing.Target, out customHandler);
        }

        var now = DateTime.UtcNow;
        var cutoffUtc = now.AddDays(-snapshot.RetentionDays);
        var (candidates, purged) = EvaluateAndClean(snapshot, cutoffUtc, dryRun, customHandler);

        if (!dryRun)
        {
            lock (_lock)
            {
                if (_policies.Find(policyId) is { } live)
                {
                    live.LastRunAtUtc = now;
                    live.LastPurgedCount = purged;
                    _policies.Save(live);
                }
            }

            _logger?.LogInformation(
                "Retention policy #{PolicyId} ({Target}) executed by user #{ActorUserId}: purged {Purged}/{Candidates} records older than {CutoffUtc:O}",
                snapshot.Id, snapshot.Target, actorUserId, purged, candidates, cutoffUtc);

            PublishRetentionEvent("retention.executed", snapshot.BookId, snapshot.Id.ToString(), actorUserId, new
            {
                policyId = snapshot.Id,
                target = snapshot.Target.ToString(),
                dryRun = false,
                candidateCount = candidates,
                purgedCount = purged,
                cutoffUtc
            });
        }

        return new RetentionRunResult(
            snapshot.Id,
            snapshot.Target,
            dryRun,
            candidates,
            dryRun ? 0 : purged,
            cutoffUtc,
            now);
    }

    public IReadOnlyList<RetentionRunResult> RunAllDue(int actorUserId, bool dryRun = true, int? bookId = null)
    {
        var now = DateTime.UtcNow;
        List<int> policyIds;

        lock (_lock)
        {
            IEnumerable<RetentionPolicy> candidates = _policies.All().Where(p => p.Enabled);

            if (bookId is int bid)
            {
                // Prefer book-specific policy over global default for each target
                var byTarget = new Dictionary<RetentionTarget, RetentionPolicy>();
                foreach (var p in candidates.Where(p => p.BookId == null))
                    byTarget[p.Target] = p;
                foreach (var p in candidates.Where(p => p.BookId == bid))
                    byTarget[p.Target] = p;
                candidates = byTarget.Values;
            }

            if (!dryRun)
                candidates = candidates.Where(p => p.LastRunAtUtc == null || p.LastRunAtUtc.Value <= now.AddHours(-24));

            policyIds = candidates
                .OrderBy(p => p.Target)
                .ThenBy(p => p.Id)
                .Select(p => p.Id)
                .ToList();
        }

        var results = new List<RetentionRunResult>(policyIds.Count);
        foreach (var id in policyIds)
            results.Add(RunPolicy(actorUserId, id, dryRun));

        return results;
    }

    // ---------- Internals ----------

    void SeedDefaults()
    {
        var defaults = new (RetentionTarget Target, int Days)[]
        {
            (RetentionTarget.AuthAudit, 365),
            (RetentionTarget.RuntimeLogs, 30),
            (RetentionTarget.Notifications, 90),
            (RetentionTarget.BackgroundJobs, 60),
            (RetentionTarget.OutboxEmails, 90),
            (RetentionTarget.Backups, 30)
        };

        // If the database already has policies (restart in postgres mode), the defaults are not added again, otherwise what the administrator changed would be overwritten and what was deleted would come back.
        if (_policies.All().Count > 0) return;

        foreach (var (target, days) in defaults)
        {
            _policies.Add(new RetentionPolicy
            {
                BookId = null,
                Target = target,
                RetentionDays = days,
                Enabled = true,
                LastRunAtUtc = null,
                LastPurgedCount = 0
            });
        }
    }

    (int Candidates, int Purged) EvaluateAndClean(
        RetentionPolicy policy,
        DateTime cutoffUtc,
        bool dryRun,
        Func<DateTime, int?, bool, (int Candidates, int Purged)>? customHandler)
    {
        if (customHandler != null)
            return customHandler(cutoffUtc, policy.BookId, dryRun);

        switch (policy.Target)
        {
            case RetentionTarget.Notifications:
            {
                if (_notifications == null)
                    return (0, 0);
                var count = _notifications.PurgeOlderThan(cutoffUtc, dryRun: dryRun, bookId: policy.BookId);
                return (count, dryRun ? 0 : count);
            }

            case RetentionTarget.BackgroundJobs:
            {
                if (_jobQueueStore == null)
                    return (0, 0);

                var jobs = _jobQueueStore.List(bookId: policy.BookId, status: null, limit: 500);
                lock (_lock)
                {
                    var marked = _purged.Marked(JobKind);
                    var expired = jobs
                        .Where(j =>
                            j.Status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.DeadLetter or JobStatus.Cancelled
                            && (j.CompletedAtUtc ?? j.CreatedAtUtc) < cutoffUtc
                            && !marked.Contains(j.Id))
                        .ToList();

                    if (!dryRun)
                        _purged.Mark(JobKind, expired.Select(j => j.Id));

                    return (expired.Count, dryRun ? 0 : expired.Count);
                }
            }

            case RetentionTarget.AuthAudit:
            {
                if (_authAuditStore == null)
                    return (0, 0);

                var entries = _authAuditStore.Query(bookId: policy.BookId, limit: 5000);
                lock (_lock)
                {
                    var marked = _purged.Marked(AuditKind);
                    var expired = entries
                        .Where(e => e.TimestampUtc < cutoffUtc && !marked.Contains(e.Id))
                        .ToList();

                    if (!dryRun)
                        _purged.Mark(AuditKind, expired.Select(e => e.Id));

                    return (expired.Count, dryRun ? 0 : expired.Count);
                }
            }

            case RetentionTarget.RuntimeLogs:
            case RetentionTarget.OutboxEmails:
            case RetentionTarget.Backups:
            default:
                // External target stores can plug in via RegisterTargetHandler; default safe no-op.
                return (0, 0);
        }
    }

    void PublishRetentionEvent(string eventType, int? bookId, string entityId, int actorUserId, object payload)
    {
        if (_eventBus == null)
            return;

        try
        {
            _eventBus.Publish(new DomainEvent
            {
                EventType = eventType,
                BookId = bookId,
                EntityType = nameof(RetentionPolicy),
                EntityId = entityId,
                PayloadJson = JsonSerializer.Serialize(payload),
                ActorUserId = actorUserId,
                OccurredAtUtc = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to publish retention event {EventType}", eventType);
        }
    }
}
