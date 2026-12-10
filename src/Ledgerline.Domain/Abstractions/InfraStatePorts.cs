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

// ============================================================
// Data residency
// ============================================================

/// The residency region of a book that the administrator explicitly assigned (those never assigned are derived from the country and not stored).
public interface IResidencyStore
{
    BookResidencyAssignment? Find(int bookId);
    void Save(BookResidencyAssignment assignment);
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
