using System.Text.RegularExpressions;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions;

// ============================================================
// 1. Runtime Configuration (config)
// ============================================================

public enum StorageBackendMode
{
    Memory = 0,
    JsonFile = 1,
    EmbeddedPostgres = 2,
    Postgres = 3
}

public enum BlobBackendMode
{
    Memory = 0,
    LocalDisk = 1,
    ObjectStorage = 2
}

/// Startup & runtime infrastructure parameters (bindable from appsettings section "LedgerlineRuntime").
public sealed class LedgerlineRuntimeOptions
{
    public const string SectionName = "LedgerlineRuntime";

    public int Port { get; set; } = 5000;
    public string DataDirectory { get; set; } = "data";
    public StorageBackendMode StorageMode { get; set; } = StorageBackendMode.JsonFile;
    public string ConnectionString { get; set; } = "";
    public BlobBackendMode BlobMode { get; set; } = BlobBackendMode.Memory;
    public string BlobDirectory { get; set; } = "data/blobs";
    public string LogDirectory { get; set; } = "";
    public string DefaultTimeZone { get; set; } = "Asia/Shanghai";
    public int BackupRetentionCount { get; set; } = 7;
    public int SlowOpThresholdMs { get; set; } = 500;

    /// Returns a redacted configuration snapshot safe to expose over diagnostics APIs.
    public RuntimeConfigSnapshot ToSafeSnapshot() => new(
        Port: Port,
        DataDirectory: DataDirectory,
        StorageMode: StorageMode.ToString(),
        HasConnectionString: !string.IsNullOrWhiteSpace(ConnectionString),
        RedactedConnectionString: RedactConnectionString(ConnectionString),
        BlobMode: BlobMode.ToString(),
        BlobDirectory: BlobDirectory,
        LogDirectory: LogDirectory,
        DefaultTimeZone: DefaultTimeZone,
        BackupRetentionCount: Math.Max(1, BackupRetentionCount),
        SlowOpThresholdMs: Math.Max(1, SlowOpThresholdMs),
        CapturedAtUtc: DateTime.UtcNow);

    public static string RedactConnectionString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        // Mask URI-style credentials: scheme://user:password@host
        var masked = Regex.Replace(
            raw,
            @"([a-zA-Z][a-zA-Z0-9+\-.]*://[^:/@\s]+:)([^@\s]+)(@)",
            "$1****$3",
            RegexOptions.CultureInvariant);

        // Mask key=value secret pairs (Password, Pwd, Secret, Token, ApiKey, AccessKey)
        masked = Regex.Replace(
            masked,
            @"(?i)(\b(?:Password|Pwd|Pass|Secret|AccessKey|SecretKey|ApiKey|Token)\s*=\s*)([^;]*)",
            "$1****",
            RegexOptions.CultureInvariant);

        return masked;
    }
}

/// Redacted view of runtime configuration with sensitive credentials masked.
public sealed record RuntimeConfigSnapshot(
    int Port,
    string DataDirectory,
    string StorageMode,
    bool HasConnectionString,
    string RedactedConnectionString,
    string BlobMode,
    string BlobDirectory,
    string LogDirectory,
    string DefaultTimeZone,
    int BackupRetentionCount,
    int SlowOpThresholdMs,
    DateTime CapturedAtUtc);

// ============================================================
// 2. Secrets Management (secrets)
// ============================================================

public sealed record SecretMetadata(
    string Key,
    string Source,
    bool HasValue,
    string MaskedPreview,
    DateTime? UpdatedAtUtc);

/// Secret resolution & encrypted runtime vault port (env vars -> encrypted vault / external KMS).
public interface ISecretProvider
{
    string? GetSecret(string key);
    SecretMetadata SetSecret(string key, string value);
    bool DeleteSecret(string key);
    IReadOnlyList<SecretMetadata> ListMetadata();
}

// ============================================================
// 3. Book-Scoped TimeZone Clock (timezone)
// ============================================================

public sealed record BookDateContext(
    int BookId,
    string TimeZoneId,
    DateTime UtcNow,
    DateTime LocalNow,
    DateTime Today,
    DateTime MonthStart,
    DateTime MonthEnd,
    int UtcOffsetMinutes);

public sealed record TimeZoneOption(
    string Id,
    string DisplayName,
    int UtcOffsetMinutes);

/// Resolves "today", posting dates, and month boundaries strictly in each book's configured time zone.
public interface IBookClock
{
    BookDateContext GetContext(int bookId);
    DateTime TodayInBook(int bookId);
    DateTime NowInBook(int bookId);
    DateTime ToBookDate(int bookId, DateTime utc);
    IReadOnlyList<TimeZoneOption> ListCommonTimeZones();
}

// ============================================================
// 4. Backup & Restore (backup)
// ============================================================

public sealed record BookBackupRecord(
    string BackupId,
    int SourceBookId,
    string SourceBookCode,
    string SourceBookName,
    DateTime CreatedAtUtc,
    long SizeBytes,
    string Sha256,
    bool IsAutomatic,
    string Notes);

public sealed record BackupRestoreResult(
    string BackupId,
    int SourceBookId,
    int NewBookId,
    string NewBookCode,
    string NewBookName,
    DateTime RestoredAtUtc,
    int PostedDocCount,
    int GlEntryCount);

/// The backup content used for restore: SHA-256 already verified and already upgraded to the current format; SourceBook is a copy of the book registry information at backup time.
/// ModuleData = the module table contents other than the ledger snapshot (only in a backup made in database mode, null in json mode).
public sealed record BackupRestoreSource(
    BookBackupRecord Meta,
    GlSnapshot Snapshot,
    Ledgerline.Domain.Platform.BookRecord SourceBook,
    byte[]? ModuleData = null);

/// Manual & scheduled per-book snapshot backup with retention pruning and isolated restore-as-new-book.
/// Only does the technical work: does not check permissions or write audit; creating the new book on restore is done by the application layer.
public interface IBackupService
{
    BookBackupRecord CreateBackup(int bookId, bool automatic = false, string? notes = null);
    IReadOnlyList<BookBackupRecord> ListBackups(int? bookId = null);
    BookBackupRecord? FindBackup(string backupId);
    BackupRestoreSource OpenForRestore(string backupId);
    int PruneOldBackups(int bookId, int keepCount = 7);
    bool DeleteBackup(string backupId);
}

// ============================================================
// 5. Data Residency (residency)
// ============================================================

public sealed record DataRegionDef(
    string Code,
    string Name,
    string Country,
    string Jurisdiction,
    string StorageEndpoint,
    bool Active);

public sealed record BookResidencyAssignment(
    int BookId,
    string BookCode,
    string RegionCode,
    string DatabaseShard,
    bool EncryptionAtRest,
    DateTime AssignedAtUtc,
    string Notes);

/// Tracks which geographic region and database shard store each book's accounting data.
public interface IDataResidencyService
{
    IReadOnlyList<DataRegionDef> ListRegions();
    BookResidencyAssignment GetAssignment(int bookId);
    IReadOnlyList<BookResidencyAssignment> ListAssignments();
    /// Only does the technical work: does not check permissions or write audit (done in the application layer).
    BookResidencyAssignment AssignBookRegion(
        int bookId,
        string regionCode,
        string? shard = null,
        string? notes = null);
}

// ============================================================
// 6. Embedded PostgreSQL Lifecycle (embedded-pg)
// ============================================================

public sealed record EmbeddedPgStatus(
    bool Installed,
    bool Running,
    string Version,
    string DataDir,
    int Port,
    string ConnectionStringPreview,
    string Message);

/// Desktop bundled PostgreSQL lifecycle port.
public interface IEmbeddedDatabaseManager
{
    EmbeddedPgStatus GetStatus();
    Task<EmbeddedPgStatus> EnsureStartedAsync(CancellationToken ct = default);
    Task<EmbeddedPgStatus> StopAsync(CancellationToken ct = default);
}

// ============================================================
// 7. Rolling Structured Logs (logging)
// ============================================================

public sealed record LogRecordEntry(
    long Id,
    DateTime TimestampUtc,
    string Level,
    string Category,
    string Message,
    string? Exception);

/// Bounded structured log buffer port feeding diagnostics endpoints and rolling file sinks.
public interface IRuntimeLogStore
{
    LogRecordEntry Append(string level, string category, string message, string? exception = null);
    IReadOnlyList<LogRecordEntry> Query(string? minLevel = null, string? categoryPrefix = null, int limit = 100);
}

// ============================================================
// 8. Data Upgrade Codeunits (Upgrade Codeunits)
// ============================================================

public sealed record UpgradeStepInfo(
    int FromFormat,
    int ToFormat,
    string Name,
    string Description);

public sealed record UpgradeRunResult(
    int InitialFormat,
    int FinalFormat,
    List<string> AppliedSteps,
    bool Upgraded);

/// Single deterministic schema/data migration step between two consecutive GlSnapshot Format versions.
public interface ISnapshotUpgradeStep
{
    int FromFormat { get; }
    int ToFormat { get; }
    string Name { get; }
    string Description { get; }
    void Apply(GlSnapshot snap);
}

/// Orchestrates ordered snapshot format upgrades (supports dry-run validation without mutating live data).
public interface ISnapshotUpgradeRunner
{
    IReadOnlyList<UpgradeStepInfo> ListSteps();
    UpgradeRunResult Upgrade(GlSnapshot snap, bool dryRun = false);
}
