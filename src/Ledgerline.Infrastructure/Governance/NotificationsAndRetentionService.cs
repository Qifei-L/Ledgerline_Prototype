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
    readonly Dictionary<long, UserNotification> _byId = new();
    readonly Dictionary<(int UserId, string Category), MyNotificationSetting> _settings = new();
    readonly IUserStore? _users;
    readonly IMembershipStore? _memberships;
    readonly ILogger<InMemoryNotificationService>? _logger;
    readonly IDisposable? _eventSubscription;

    long _nextId = 1;
    int _disposed;

    public InMemoryNotificationService(
        IDomainEventBus? eventBus = null,
        IUserStore? users = null,
        IMembershipStore? memberships = null,
        ILogger<InMemoryNotificationService>? logger = null)
    {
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
            throw new ArgumentException("用户标识（UserId）必须为正整数");

        var normalizedTitle = title?.Trim() ?? "";
        if (normalizedTitle.Length == 0)
            throw new ArgumentException("通知标题不能为空");

        var normalizedCategory = NormalizeCategory(category);
        var normalizedMessage = message?.Trim() ?? "";
        var normalizedRoute = string.IsNullOrWhiteSpace(actionRoute) ? null : actionRoute.Trim();

        lock (_lock)
        {
            if (!force && !IsCategoryEnabledUnlocked(userId, normalizedCategory))
                return null;

            var item = new UserNotification
            {
                Id = _nextId++,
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

            _byId[item.Id] = item;
            TrimIfNeededUnlocked();
            return item.Clone();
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
            IEnumerable<UserNotification> query = _byId.Values.Where(n => n.UserId == userId);
            if (!includeDismissed)
                query = query.Where(n => !n.Dismissed);
            if (unreadOnly)
                query = query.Where(n => !n.IsRead);
            if (catFilter != null)
                query = query.Where(n => n.Category.Equals(catFilter, StringComparison.OrdinalIgnoreCase));

            return query
                .OrderByDescending(n => n.CreatedAtUtc)
                .ThenByDescending(n => n.Id)
                .Take(take)
                .Select(n => n.Clone())
                .ToList();
        }
    }

    public int UnreadCount(int userId)
    {
        if (userId <= 0)
            return 0;

        lock (_lock)
        {
            return _byId.Values.Count(n => n.UserId == userId && !n.IsRead && !n.Dismissed);
        }
    }

    public UserNotification MarkRead(int userId, long notificationId)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(notificationId, out var item) || item.UserId != userId)
                throw new NotFoundDomainException($"通知不存在：#{notificationId}");

            if (!item.IsRead)
            {
                item.IsRead = true;
                item.ReadAtUtc = DateTime.UtcNow;
            }
            return item.Clone();
        }
    }

    public int MarkAllRead(int userId, string? category = null)
    {
        var catFilter = string.IsNullOrWhiteSpace(category) ? null : NormalizeCategory(category);
        var now = DateTime.UtcNow;
        var updated = 0;

        lock (_lock)
        {
            foreach (var item in _byId.Values)
            {
                if (item.UserId != userId || item.IsRead || item.Dismissed)
                    continue;
                if (catFilter != null && !item.Category.Equals(catFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                item.IsRead = true;
                item.ReadAtUtc = now;
                updated++;
            }
        }

        return updated;
    }

    public bool Dismiss(int userId, long notificationId)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(notificationId, out var item) || item.UserId != userId)
                return false;

            item.Dismissed = true;
            if (!item.IsRead)
            {
                item.IsRead = true;
                item.ReadAtUtc = DateTime.UtcNow;
            }
            return true;
        }
    }

    public IReadOnlyList<MyNotificationSetting> GetSettings(int userId)
    {
        if (userId <= 0)
            throw new ArgumentException("用户标识（UserId）必须为正整数");

        lock (_lock)
        {
            var result = new List<MyNotificationSetting>(DefaultCategories.Count + 4);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var cat in DefaultCategories)
            {
                seen.Add(cat);
                if (_settings.TryGetValue((userId, cat), out var saved))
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

            foreach (var kv in _settings.Where(x => x.Key.UserId == userId && !seen.Contains(x.Key.Category))
                         .OrderBy(x => x.Key.Category, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(kv.Value.Clone());
            }

            return result;
        }
    }

    public MyNotificationSetting UpdateSetting(int userId, string category, bool enabled, bool emailDigest = false)
    {
        if (userId <= 0)
            throw new ArgumentException("用户标识（UserId）必须为正整数");

        var raw = category?.Trim() ?? "";
        if (raw.Length == 0)
            throw new ArgumentException("通知分类（Category）不能为空");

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
            _settings[(userId, normalized)] = setting;
            return setting.Clone();
        }
    }

    public int PurgeOlderThan(DateTime cutoffUtc, bool dryRun = false, int? bookId = null)
    {
        lock (_lock)
        {
            var victims = _byId.Values
                .Where(n => n.CreatedAtUtc < cutoffUtc && (!bookId.HasValue || n.BookId == bookId.Value))
                .Select(n => n.Id)
                .ToList();

            if (!dryRun)
            {
                foreach (var id in victims)
                    _byId.Remove(id);
            }

            return victims.Count;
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
            return ("overdue", NotificationSeverityLevel.Warning, $"到期提醒：{ev.EventType}", "/approvals");

        if (lower.StartsWith("approval."))
            return ("approval", severity, $"审批通知：{ev.EventType}", "/approvals");

        if (lower.StartsWith("backup."))
            return ("backup", severity, $"备份通知：{ev.EventType}", "/settings");

        if (lower.StartsWith("job."))
            return ("job", severity, $"后台任务：{ev.EventType}", "/jobs");

        if (lower.StartsWith("auth.") || lower.StartsWith("security.") || lower.StartsWith("user.") || lower.StartsWith("role."))
            return ("security", severity, $"安全通知：{ev.EventType}", "/audit");

        return ("system", severity, $"系统事件：{ev.EventType}", "/notifications");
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
        return !_settings.TryGetValue((userId, category), out var setting) || setting.Enabled;
    }

    void TrimIfNeededUnlocked()
    {
        if (_byId.Count <= MaxStoredNotifications)
            return;

        var excess = _byId.Count - MaxStoredNotifications;
        var toRemove = _byId.Values
            .OrderByDescending(n => n.Dismissed)
            .ThenByDescending(n => n.IsRead)
            .ThenBy(n => n.CreatedAtUtc)
            .ThenBy(n => n.Id)
            .Take(excess)
            .Select(n => n.Id)
            .ToList();

        foreach (var id in toRemove)
            _byId.Remove(id);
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
    readonly Dictionary<int, RetentionPolicy> _policies = new();
    readonly Dictionary<RetentionTarget, Func<DateTime, int?, bool, (int Candidates, int Purged)>> _customHandlers = new();
    readonly HashSet<long> _purgedAuditIds = [];
    readonly HashSet<long> _purgedJobIds = [];

    readonly INotificationService? _notifications;
    readonly IAuthAuditStore? _authAuditStore;
    readonly IJobQueueStore? _jobQueueStore;
    readonly IDomainEventBus? _eventBus;
    readonly ILogger<InMemoryRetentionPolicyService>? _logger;

    int _nextPolicyId = 1;

    public InMemoryRetentionPolicyService(
        INotificationService? notifications = null,
        IAuthAuditStore? authAuditStore = null,
        IJobQueueStore? jobQueueStore = null,
        IDomainEventBus? eventBus = null,
        ILogger<InMemoryRetentionPolicyService>? logger = null)
    {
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
            IEnumerable<RetentionPolicy> query = _policies.Values;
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
            throw new ArgumentException($"保留天数必须在 {MinRetentionDays} 到 {MaxRetentionDays} 天之间");

        if (bookId is int bid && bid <= 0)
            throw new ArgumentException("账套标识（BookId）必须为正整数");

        RetentionPolicy saved;
        lock (_lock)
        {
            var existing = _policies.Values.FirstOrDefault(p => p.Target == target && p.BookId == bookId);
            if (existing != null)
            {
                existing.RetentionDays = retentionDays;
                existing.Enabled = enabled;
                saved = existing.Clone();
            }
            else
            {
                var created = new RetentionPolicy
                {
                    Id = _nextPolicyId++,
                    BookId = bookId,
                    Target = target,
                    RetentionDays = retentionDays,
                    Enabled = enabled,
                    LastRunAtUtc = null,
                    LastPurgedCount = 0
                };
                _policies[created.Id] = created;
                saved = created.Clone();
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
            if (!_policies.TryGetValue(policyId, out var existing))
                throw new NotFoundDomainException($"保留策略不存在：#{policyId}");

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
                if (_policies.TryGetValue(policyId, out var live))
                {
                    live.LastRunAtUtc = now;
                    live.LastPurgedCount = purged;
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
            IEnumerable<RetentionPolicy> candidates = _policies.Values.Where(p => p.Enabled);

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

        foreach (var (target, days) in defaults)
        {
            var policy = new RetentionPolicy
            {
                Id = _nextPolicyId++,
                BookId = null,
                Target = target,
                RetentionDays = days,
                Enabled = true,
                LastRunAtUtc = null,
                LastPurgedCount = 0
            };
            _policies[policy.Id] = policy;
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
                    var expired = jobs
                        .Where(j =>
                            j.Status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.DeadLetter or JobStatus.Cancelled
                            && (j.CompletedAtUtc ?? j.CreatedAtUtc) < cutoffUtc
                            && !_purgedJobIds.Contains(j.Id))
                        .ToList();

                    if (!dryRun)
                    {
                        foreach (var j in expired)
                            _purgedJobIds.Add(j.Id);
                    }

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
                    var expired = entries
                        .Where(e => e.TimestampUtc < cutoffUtc && !_purgedAuditIds.Contains(e.Id))
                        .ToList();

                    if (!dryRun)
                    {
                        foreach (var e in expired)
                            _purgedAuditIds.Add(e.Id);
                    }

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
