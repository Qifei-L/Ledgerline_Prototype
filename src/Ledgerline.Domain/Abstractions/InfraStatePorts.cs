namespace Ledgerline.Domain.Abstractions;

// State that used to live only in the memory of service objects in the platform, pulled out into small storage ports:
// The default implementation is in memory (json / pure in-memory mode, as before); postgres mode switches to tables in the management database (Infrastructure/ManagementStore/PostgresInfraStores.cs).

// ============================================================
// Backup
// ============================================================

/// All the content of one backup: registry information, the ledger snapshot (UTF-8 JSON), a copy of the book registry row at backup time, the module table contents (only in database mode).
public sealed record StoredBackup(
    BookBackupRecord Meta,
    byte[] SnapshotUtf8,
    Ledgerline.Domain.Platform.BookRecord SourceBook,
    byte[]? ModuleData = null);

public interface IBackupStore
{
    /// Store a backup (the same BackupId overwrites).
    void Save(StoredBackup backup);
    StoredBackup? Find(string backupId);
    /// By backup time from newest to oldest; for the same time by BackupId from large to small. bookId = only this book's.
    IReadOnlyList<BookBackupRecord> List(int? bookId = null);
    bool Delete(string backupId);
    /// Keep only the newest keepCount of this book, and return the number deleted.
    int Prune(int bookId, int keepCount);
}

public sealed class InMemoryBackupStore : IBackupStore
{
    readonly object _lock = new();
    readonly Dictionary<string, StoredBackup> _items = new(StringComparer.OrdinalIgnoreCase);

    public void Save(StoredBackup backup)
    {
        lock (_lock) _items[backup.Meta.BackupId] = backup;
    }

    public StoredBackup? Find(string backupId)
    {
        lock (_lock) return _items.TryGetValue(backupId, out var found) ? found : null;
    }

    public IReadOnlyList<BookBackupRecord> List(int? bookId = null)
    {
        lock (_lock)
        {
            IEnumerable<StoredBackup> query = _items.Values;
            if (bookId is int bid) query = query.Where(b => b.Meta.SourceBookId == bid);
            return query
                .OrderByDescending(b => b.Meta.CreatedAtUtc)
                .ThenByDescending(b => b.Meta.BackupId, StringComparer.Ordinal)
                .Select(b => b.Meta)
                .ToList();
        }
    }

    public bool Delete(string backupId)
    {
        lock (_lock) return _items.Remove(backupId);
    }

    public int Prune(int bookId, int keepCount)
    {
        lock (_lock)
        {
            var remove = _items.Values
                .Where(b => b.Meta.SourceBookId == bookId)
                .OrderByDescending(b => b.Meta.CreatedAtUtc)
                .ThenByDescending(b => b.Meta.BackupId, StringComparer.Ordinal)
                .Skip(keepCount)
                .Select(b => b.Meta.BackupId)
                .ToList();
            foreach (var id in remove) _items.Remove(id);
            return remove.Count;
        }
    }
}

// ============================================================
// Data residency
// ============================================================

/// The residency region of a book that the administrator explicitly assigned (those never assigned are derived from the country and not stored).
public interface IResidencyStore
{
    BookResidencyAssignment? Find(int bookId);
    void Save(BookResidencyAssignment assignment);
}

public sealed class InMemoryResidencyStore : IResidencyStore
{
    readonly object _lock = new();
    readonly Dictionary<int, BookResidencyAssignment> _items = new();

    public BookResidencyAssignment? Find(int bookId)
    {
        lock (_lock) return _items.TryGetValue(bookId, out var found) ? found : null;
    }

    public void Save(BookResidencyAssignment assignment)
    {
        lock (_lock) _items[assignment.BookId] = assignment;
    }
}

// ============================================================
// In-app notifications
// ============================================================

/// The store of in-app notifications and each person's notification preferences. Category names are normalized to lower case by the caller first; the objects returned are all copies.
public interface INotificationStore
{
    /// Store a new notification (the Id is assigned by the store); when it exceeds maxStored, delete the surplus in the order "closed first, read first, oldest first".
    UserNotification Add(UserNotification item, int maxStored);
    /// Newest first (time, Id from large to small). categoryFilter = only this category (case-insensitive).
    IReadOnlyList<UserNotification> List(int userId, bool unreadOnly, bool includeDismissed, string? categoryFilter, int take);
    int UnreadCount(int userId);
    /// Mark as read; returns null when the notification does not exist or does not belong to this user.
    UserNotification? MarkRead(int userId, long notificationId, DateTime nowUtc);
    int MarkAllRead(int userId, string? categoryFilter, DateTime nowUtc);
    bool Dismiss(int userId, long notificationId, DateTime nowUtc);
    int PurgeOlderThan(DateTime cutoffUtc, bool dryRun, int? bookId);

    IReadOnlyList<MyNotificationSetting> Settings(int userId);
    MyNotificationSetting? Setting(int userId, string category);
    void PutSetting(MyNotificationSetting setting);
}

public sealed class InMemoryNotificationStore : INotificationStore
{
    readonly object _lock = new();
    readonly Dictionary<long, UserNotification> _byId = new();
    readonly Dictionary<(int UserId, string Category), MyNotificationSetting> _settings = new();
    long _nextId = 1;

    public UserNotification Add(UserNotification item, int maxStored)
    {
        lock (_lock)
        {
            var copy = item.Clone();
            copy.Id = _nextId++;
            _byId[copy.Id] = copy;

            if (_byId.Count > maxStored)
            {
                var toRemove = _byId.Values
                    .OrderByDescending(n => n.Dismissed)
                    .ThenByDescending(n => n.IsRead)
                    .ThenBy(n => n.CreatedAtUtc)
                    .ThenBy(n => n.Id)
                    .Take(_byId.Count - maxStored)
                    .Select(n => n.Id)
                    .ToList();
                foreach (var id in toRemove) _byId.Remove(id);
            }
            return copy.Clone();
        }
    }

    public IReadOnlyList<UserNotification> List(int userId, bool unreadOnly, bool includeDismissed, string? categoryFilter, int take)
    {
        lock (_lock)
        {
            IEnumerable<UserNotification> query = _byId.Values.Where(n => n.UserId == userId);
            if (!includeDismissed) query = query.Where(n => !n.Dismissed);
            if (unreadOnly) query = query.Where(n => !n.IsRead);
            if (categoryFilter != null) query = query.Where(n => n.Category.Equals(categoryFilter, StringComparison.OrdinalIgnoreCase));
            return query.OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id).Take(take).Select(n => n.Clone()).ToList();
        }
    }

    public int UnreadCount(int userId)
    {
        lock (_lock) return _byId.Values.Count(n => n.UserId == userId && !n.IsRead && !n.Dismissed);
    }

    public UserNotification? MarkRead(int userId, long notificationId, DateTime nowUtc)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(notificationId, out var item) || item.UserId != userId) return null;
            if (!item.IsRead)
            {
                item.IsRead = true;
                item.ReadAtUtc = nowUtc;
            }
            return item.Clone();
        }
    }

    public int MarkAllRead(int userId, string? categoryFilter, DateTime nowUtc)
    {
        var updated = 0;
        lock (_lock)
        {
            foreach (var item in _byId.Values)
            {
                if (item.UserId != userId || item.IsRead || item.Dismissed) continue;
                if (categoryFilter != null && !item.Category.Equals(categoryFilter, StringComparison.OrdinalIgnoreCase)) continue;
                item.IsRead = true;
                item.ReadAtUtc = nowUtc;
                updated++;
            }
        }
        return updated;
    }

    public bool Dismiss(int userId, long notificationId, DateTime nowUtc)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(notificationId, out var item) || item.UserId != userId) return false;
            item.Dismissed = true;
            if (!item.IsRead)
            {
                item.IsRead = true;
                item.ReadAtUtc = nowUtc;
            }
            return true;
        }
    }

    public int PurgeOlderThan(DateTime cutoffUtc, bool dryRun, int? bookId)
    {
        lock (_lock)
        {
            var victims = _byId.Values
                .Where(n => n.CreatedAtUtc < cutoffUtc && (!bookId.HasValue || n.BookId == bookId.Value))
                .Select(n => n.Id)
                .ToList();
            if (!dryRun)
                foreach (var id in victims) _byId.Remove(id);
            return victims.Count;
        }
    }

    public IReadOnlyList<MyNotificationSetting> Settings(int userId)
    {
        lock (_lock) return _settings.Where(x => x.Key.UserId == userId).Select(x => x.Value.Clone()).ToList();
    }

    public MyNotificationSetting? Setting(int userId, string category)
    {
        lock (_lock) return _settings.TryGetValue((userId, category), out var s) ? s.Clone() : null;
    }

    public void PutSetting(MyNotificationSetting setting)
    {
        lock (_lock) _settings[(setting.UserId, setting.Category)] = setting.Clone();
    }
}

// ============================================================
// Data retention policies
// ============================================================

/// The store of retention policies. The objects returned are all copies; after changing fields Save must be called for it to count.
public interface IRetentionPolicyStore
{
    IReadOnlyList<RetentionPolicy> All();
    RetentionPolicy? Find(int id);
    RetentionPolicy? FindByTarget(RetentionTarget target, int? bookId);
    /// Add (the Id is assigned by the store), and return the one that was stored.
    RetentionPolicy Add(RetentionPolicy policy);
    void Save(RetentionPolicy policy);
}

public sealed class InMemoryRetentionPolicyStore : IRetentionPolicyStore
{
    readonly object _lock = new();
    readonly Dictionary<int, RetentionPolicy> _items = new();
    int _nextId = 1;

    public IReadOnlyList<RetentionPolicy> All()
    {
        lock (_lock) return _items.Values.Select(p => p.Clone()).ToList();
    }

    public RetentionPolicy? Find(int id)
    {
        lock (_lock) return _items.TryGetValue(id, out var p) ? p.Clone() : null;
    }

    public RetentionPolicy? FindByTarget(RetentionTarget target, int? bookId)
    {
        lock (_lock) return _items.Values.FirstOrDefault(p => p.Target == target && p.BookId == bookId)?.Clone();
    }

    public RetentionPolicy Add(RetentionPolicy policy)
    {
        lock (_lock)
        {
            var copy = policy.Clone();
            copy.Id = _nextId++;
            _items[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public void Save(RetentionPolicy policy)
    {
        lock (_lock)
            if (_items.ContainsKey(policy.Id)) _items[policy.Id] = policy.Clone();
    }
}

// ============================================================
// Retention policy cleanup marks
// ============================================================

/// The ids of login audit entries / background jobs that have been "cleaned" by the retention policy (these are not really deleted, only one record is made, and they are no longer candidates afterwards). kind is "AuthAudit" or "BackgroundJobs".
public interface IRetentionPurgeStore
{
    /// The ids already marked in this kind.
    IReadOnlySet<long> Marked(string kind);
    void Mark(string kind, IEnumerable<long> ids);
}

public sealed class InMemoryRetentionPurgeStore : IRetentionPurgeStore
{
    readonly object _lock = new();
    readonly Dictionary<string, HashSet<long>> _items = new(StringComparer.Ordinal);

    public IReadOnlySet<long> Marked(string kind)
    {
        lock (_lock) return _items.TryGetValue(kind, out var set) ? new HashSet<long>(set) : new HashSet<long>();
    }

    public void Mark(string kind, IEnumerable<long> ids)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(kind, out var set)) _items[kind] = set = [];
            foreach (var id in ids) set.Add(id);
        }
    }
}

// ============================================================
// Webhook subscriptions and delivery records
// ============================================================

/// One subscription and the plain text of its signing secret (the subscription object only holds a mask).
public sealed record StoredWebhook(WebhookSubscription Model, string RawSecret);

/// The store of webhook subscriptions and delivery records. The objects returned are all copies; the Id is assigned by the store.
public interface IWebhookStore
{
    /// This book's subscriptions, by Id.
    IReadOnlyList<WebhookSubscription> ListSubscriptions(int bookId);
    /// Get one by Id (the book is not checked, the caller checks BookId itself).
    StoredWebhook? FindSubscription(int subscriptionId);
    /// Enabled subscriptions; bookId = null takes those of all books.
    IReadOnlyList<StoredWebhook> ActiveSubscriptions(int? bookId);
    /// Add (the Id is assigned by the store), and return the one that was stored.
    WebhookSubscription AddSubscription(WebhookSubscription model, string rawSecret);
    void SaveSubscription(WebhookSubscription model, string rawSecret);
    bool DeleteSubscription(int subscriptionId);

    /// The delivery number is needed before the request is sent (it is in the signed payload), so the number is taken first and recorded after delivery.
    long NextDeliveryId();
    /// Record one delivery; keep only the latest keep.
    void AddDelivery(WebhookDeliveryLog log, int keep);
    /// Newest first (time, Id from large to small).
    IReadOnlyList<WebhookDeliveryLog> ListDeliveries(int bookId, int? subscriptionId, int take);
}

public sealed class InMemoryWebhookStore : IWebhookStore
{
    readonly object _lock = new();
    readonly Dictionary<int, StoredWebhook> _subscriptions = new();
    readonly List<WebhookDeliveryLog> _deliveries = [];
    int _nextSubscriptionId = 1;
    long _nextDeliveryId;

    public IReadOnlyList<WebhookSubscription> ListSubscriptions(int bookId)
    {
        lock (_lock)
            return _subscriptions.Values.Where(s => s.Model.BookId == bookId).OrderBy(s => s.Model.Id).Select(s => s.Model.Clone()).ToList();
    }

    public StoredWebhook? FindSubscription(int subscriptionId)
    {
        lock (_lock)
            return _subscriptions.TryGetValue(subscriptionId, out var s) ? new StoredWebhook(s.Model.Clone(), s.RawSecret) : null;
    }

    public IReadOnlyList<StoredWebhook> ActiveSubscriptions(int? bookId)
    {
        lock (_lock)
            return _subscriptions.Values
                .Where(s => s.Model.Active && (!bookId.HasValue || s.Model.BookId == bookId.Value))
                .Select(s => new StoredWebhook(s.Model.Clone(), s.RawSecret))
                .ToList();
    }

    public WebhookSubscription AddSubscription(WebhookSubscription model, string rawSecret)
    {
        lock (_lock)
        {
            var copy = model.Clone();
            copy.Id = _nextSubscriptionId++;
            _subscriptions[copy.Id] = new StoredWebhook(copy, rawSecret);
            return copy.Clone();
        }
    }

    public void SaveSubscription(WebhookSubscription model, string rawSecret)
    {
        lock (_lock)
            if (_subscriptions.ContainsKey(model.Id)) _subscriptions[model.Id] = new StoredWebhook(model.Clone(), rawSecret);
    }

    public bool DeleteSubscription(int subscriptionId)
    {
        lock (_lock) return _subscriptions.Remove(subscriptionId);
    }

    public long NextDeliveryId() => Interlocked.Increment(ref _nextDeliveryId);

    public void AddDelivery(WebhookDeliveryLog log, int keep)
    {
        lock (_lock)
        {
            _deliveries.Add(log.Clone());
            if (_deliveries.Count > keep)
                _deliveries.RemoveRange(0, _deliveries.Count - keep);
        }
    }

    public IReadOnlyList<WebhookDeliveryLog> ListDeliveries(int bookId, int? subscriptionId, int take)
    {
        lock (_lock)
        {
            IEnumerable<WebhookDeliveryLog> query = _deliveries.Where(d => d.BookId == bookId);
            if (subscriptionId is int sid) query = query.Where(d => d.SubscriptionId == sid);
            return query.OrderByDescending(d => d.AttemptedAtUtc).ThenByDescending(d => d.Id).Take(take).Select(d => d.Clone()).ToList();
        }
    }
}

// ============================================================
// The runtime secret store
// ============================================================

/// One entry in the secret store: the encrypted content (AES-256-GCM); the secret name is the upper-case canonical name.
public sealed record StoredSecret(string CanonicalKey, byte[] Nonce, byte[] Ciphertext, byte[] Tag, DateTime UpdatedAtUtc);

public interface ISecretVaultStore
{
    StoredSecret? Find(string canonicalKey);
    IReadOnlyList<StoredSecret> List();
    /// Store one (the same secret name overwrites).
    void Put(StoredSecret secret);
    bool Delete(string canonicalKey);
}

public sealed class InMemorySecretVaultStore : ISecretVaultStore
{
    readonly object _lock = new();
    readonly Dictionary<string, StoredSecret> _items = new(StringComparer.OrdinalIgnoreCase);

    public StoredSecret? Find(string canonicalKey)
    {
        lock (_lock) return _items.TryGetValue(canonicalKey, out var s) ? s : null;
    }

    public IReadOnlyList<StoredSecret> List()
    {
        lock (_lock) return _items.Values.ToList();
    }

    public void Put(StoredSecret secret)
    {
        lock (_lock) _items[secret.CanonicalKey] = secret;
    }

    public bool Delete(string canonicalKey)
    {
        lock (_lock) return _items.Remove(canonicalKey);
    }
}

// ============================================================
// Email: sender accounts, the book's scenario templates, sent records
// ============================================================

/// The store of the email service: sender accounts (platform-wide), the scenario templates of each book, sent records. The objects returned are all copies; the Id is assigned by the store.
public interface IEmailStore
{
    /// All sender accounts, by Id (the order they were added).
    List<EmailAccount> Accounts();
    /// Write in one go: first delete deleteId (if any), then store each one in save (those with Id <= 0 are added and the Id is filled in, otherwise overwritten by Id), in the same transaction.
    void ApplyAccounts(IReadOnlyList<EmailAccount> save, int? deleteId = null);

    /// The scenarios this book itself has set (those not set are not in it).
    IReadOnlyList<EmailScenarioMapping> Scenarios(int bookId);
    void PutScenario(EmailScenarioMapping mapping);

    /// Record one sent email (the Id is assigned by the store); keep only the latest keep.
    SentEmailRecord AddSent(SentEmailRecord record, int keep);
    /// Newest first (time, Id from large to small). bookId = only this book's.
    IReadOnlyList<SentEmailRecord> ListSent(int? bookId, int take);
}

public sealed class InMemoryEmailStore : IEmailStore
{
    readonly object _lock = new();
    readonly List<EmailAccount> _accounts = [];
    readonly Dictionary<(int BookId, EmailScenario Scenario), EmailScenarioMapping> _scenarios = new();
    readonly List<SentEmailRecord> _outbox = [];
    int _nextAccountId = 1;
    int _nextOutboxId = 1;

    static EmailAccount Copy(EmailAccount a) => new()
    {
        Id = a.Id, Code = a.Code, DisplayName = a.DisplayName, FromAddress = a.FromAddress, SmtpHost = a.SmtpHost,
        SmtpPort = a.SmtpPort, UseSsl = a.UseSsl, Username = a.Username, SecretKeyName = a.SecretKeyName,
        IsDefault = a.IsDefault, Active = a.Active
    };

    static EmailScenarioMapping Copy(EmailScenarioMapping s) => new()
    {
        BookId = s.BookId, Scenario = s.Scenario, AccountCode = s.AccountCode, SubjectTemplate = s.SubjectTemplate,
        BodyTemplate = s.BodyTemplate, Active = s.Active
    };

    public List<EmailAccount> Accounts()
    {
        lock (_lock) return _accounts.Select(Copy).ToList();
    }

    public void ApplyAccounts(IReadOnlyList<EmailAccount> save, int? deleteId = null)
    {
        lock (_lock)
        {
            if (deleteId is int del) _accounts.RemoveAll(a => a.Id == del);
            foreach (var a in save)
            {
                var existing = a.Id > 0 ? _accounts.FindIndex(x => x.Id == a.Id) : -1;
                if (existing >= 0)
                {
                    _accounts[existing] = Copy(a);
                    continue;
                }
                a.Id = _nextAccountId++;
                _accounts.Add(Copy(a));
            }
        }
    }

    public IReadOnlyList<EmailScenarioMapping> Scenarios(int bookId)
    {
        lock (_lock) return _scenarios.Where(x => x.Key.BookId == bookId).Select(x => Copy(x.Value)).ToList();
    }

    public void PutScenario(EmailScenarioMapping mapping)
    {
        lock (_lock) _scenarios[(mapping.BookId, mapping.Scenario)] = Copy(mapping);
    }

    public SentEmailRecord AddSent(SentEmailRecord record, int keep)
    {
        lock (_lock)
        {
            var saved = record with { Id = _nextOutboxId++ };
            _outbox.Add(saved);
            if (_outbox.Count > keep)
                _outbox.RemoveRange(0, _outbox.Count - keep);
            return saved;
        }
    }

    public IReadOnlyList<SentEmailRecord> ListSent(int? bookId, int take)
    {
        lock (_lock)
        {
            IEnumerable<SentEmailRecord> query = _outbox;
            if (bookId is int bid) query = query.Where(r => r.BookId == bid);
            return query.OrderByDescending(r => r.SentAtUtc).ThenByDescending(r => r.Id).Take(take).ToList();
        }
    }
}

// ============================================================
// MCP two-step confirmation tickets
// ============================================================

/// The store of tickets (valid for 5 minutes; expired ones are cleaned by the caller).
public interface IMcpTicketStore
{
    Ledgerline.Domain.Ai.McpConfirmationTicket? Find(string token);
    /// Store one (the same token overwrites).
    void Put(Ledgerline.Domain.Ai.McpConfirmationTicket ticket);
    /// Delete those whose expiresAtUtc is earlier than nowUtc, and return the number deleted.
    int RemoveExpired(DateTime nowUtc);
}

public sealed class InMemoryMcpTicketStore : IMcpTicketStore
{
    readonly object _lock = new();
    readonly Dictionary<string, Ledgerline.Domain.Ai.McpConfirmationTicket> _items = new(StringComparer.Ordinal);

    public Ledgerline.Domain.Ai.McpConfirmationTicket? Find(string token)
    {
        lock (_lock) return _items.TryGetValue(token, out var t) ? t : null;
    }

    public void Put(Ledgerline.Domain.Ai.McpConfirmationTicket ticket)
    {
        lock (_lock) _items[ticket.Token] = ticket;
    }

    public int RemoveExpired(DateTime nowUtc)
    {
        lock (_lock)
        {
            var dead = _items.Where(kv => kv.Value.ExpiresAtUtc < nowUtc).Select(kv => kv.Key).ToList();
            foreach (var k in dead) _items.Remove(k);
            return dead.Count;
        }
    }
}
