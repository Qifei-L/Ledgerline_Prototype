using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure.Runtime;

// ============================================================
// 1. Chained Secret Provider (Env Vars -> AES-256-GCM Memory Vault)
// ============================================================

/// Resolves secrets from LEDGERLINE_SECRET_<KEY> environment variables first,
/// falling back to a thread-safe AES-256-GCM encrypted in-memory vault.
/// Never exposes raw secret values in metadata listings.
public sealed class ChainedSecretProvider : ISecretProvider
{
    public const string EnvPrefix = "LEDGERLINE_SECRET_";
    const string MasterKeyEnv = "LEDGERLINE_VAULT_MASTER_KEY";
    const int NonceSize = 12;
    const int TagSize = 16;

    readonly object _lock = new();
    readonly byte[] _masterKey;
    readonly Dictionary<string, EncryptedSecretEntry> _vault = new(StringComparer.OrdinalIgnoreCase);

    sealed record EncryptedSecretEntry(
        string CanonicalKey,
        byte[] Nonce,
        byte[] Ciphertext,
        byte[] Tag,
        DateTime UpdatedAtUtc);

    public ChainedSecretProvider()
    {
        var envMaster = Environment.GetEnvironmentVariable(MasterKeyEnv);
        _masterKey = !string.IsNullOrWhiteSpace(envMaster)
            ? SHA256.HashData(Encoding.UTF8.GetBytes(envMaster.Trim()))
            : RandomNumberGenerator.GetBytes(32);
    }

    public string? GetSecret(string key)
    {
        var canonical = NormalizeKey(key);
        var envValue = ReadEnvSecret(canonical);
        if (envValue != null) return envValue;

        lock (_lock)
        {
            return _vault.TryGetValue(canonical, out var entry) ? Decrypt(entry) : null;
        }
    }

    public SecretMetadata SetSecret(string key, string value)
    {
        var canonical = NormalizeKey(key);
        if (string.IsNullOrEmpty(value))
            throw new ArgumentException("密钥值不能为空");

        var now = DateTime.UtcNow;
        var encrypted = Encrypt(canonical, value, now);

        lock (_lock)
        {
            _vault[canonical] = encrypted;
        }

        var envOverride = ReadEnvSecret(canonical);
        if (envOverride != null)
        {
            return new SecretMetadata(
                Key: canonical,
                Source: "Environment",
                HasValue: true,
                MaskedPreview: MaskPreview(envOverride),
                UpdatedAtUtc: now);
        }

        return new SecretMetadata(
            Key: canonical,
            Source: "EncryptedMemoryVault",
            HasValue: true,
            MaskedPreview: MaskPreview(value),
            UpdatedAtUtc: now);
    }

    public bool DeleteSecret(string key)
    {
        var canonical = NormalizeKey(key);
        lock (_lock)
        {
            return _vault.Remove(canonical);
        }
    }

    public IReadOnlyList<SecretMetadata> ListMetadata()
    {
        var byKey = new Dictionary<string, SecretMetadata>(StringComparer.OrdinalIgnoreCase);

        lock (_lock)
        {
            foreach (var entry in _vault.Values)
            {
                var decrypted = Decrypt(entry);
                byKey[entry.CanonicalKey] = new SecretMetadata(
                    Key: entry.CanonicalKey,
                    Source: "EncryptedMemoryVault",
                    HasValue: !string.IsNullOrEmpty(decrypted),
                    MaskedPreview: MaskPreview(decrypted),
                    UpdatedAtUtc: entry.UpdatedAtUtc);
            }
        }

        // Environment variables take precedence over vault entries
        foreach (DictionaryEntry de in Environment.GetEnvironmentVariables())
        {
            if (de.Key is not string envName || !envName.StartsWith(EnvPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var suffix = envName[EnvPrefix.Length..];
            if (string.IsNullOrWhiteSpace(suffix)) continue;

            var val = de.Value?.ToString();
            byKey[suffix] = new SecretMetadata(
                Key: suffix,
                Source: "Environment",
                HasValue: !string.IsNullOrEmpty(val),
                MaskedPreview: MaskPreview(val),
                UpdatedAtUtc: null);
        }

        return byKey.Values
            .OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string MaskPreview(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Length <= 4) return "****";
        return "****" + value[^4..];
    }

    static string NormalizeKey(string key)
    {
        var trimmed = key?.Trim() ?? "";
        if (trimmed.Length == 0)
            throw new ArgumentException("密钥名称不能为空");
        if (trimmed.Length > 128 || !Regex.IsMatch(trimmed, @"^[A-Za-z0-9_.\-:]+$"))
            throw new ArgumentException("密钥名称仅允许 1-128 位字母、数字及 _ . - :");
        return trimmed.ToUpperInvariant();
    }

    static string ToEnvVarName(string canonicalKey) =>
        EnvPrefix + Regex.Replace(canonicalKey, @"[^A-Z0-9]", "_");

    static string? ReadEnvSecret(string canonicalKey)
    {
        var exact = Environment.GetEnvironmentVariable(EnvPrefix + canonicalKey);
        if (!string.IsNullOrEmpty(exact)) return exact;

        var normalized = Environment.GetEnvironmentVariable(ToEnvVarName(canonicalKey));
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    EncryptedSecretEntry Encrypt(string canonicalKey, string plaintext, DateTime updatedAtUtc)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];
        var aad = Encoding.UTF8.GetBytes(canonicalKey);

        try
        {
            using var aes = new AesGcm(_masterKey, TagSize);
            aes.Encrypt(nonce, plainBytes, cipher, tag, aad);
            return new EncryptedSecretEntry(canonicalKey, nonce, cipher, tag, updatedAtUtc);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    string Decrypt(EncryptedSecretEntry entry)
    {
        var plainBytes = new byte[entry.Ciphertext.Length];
        var aad = Encoding.UTF8.GetBytes(entry.CanonicalKey);

        try
        {
            using var aes = new AesGcm(_masterKey, TagSize);
            aes.Decrypt(entry.Nonce, entry.Ciphertext, entry.Tag, plainBytes, aad);
            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }
}

// ============================================================
// 2. Book-Scoped TimeZone Clock (Windows + Linux IANA Safe)
// ============================================================

/// Resolves book-scoped dates and month boundaries using BookRecord.TimeZone,
/// with cross-platform IANA <-> Windows timezone fallback mapping.
public sealed class BookTimeZoneClock : IBookClock
{
    static readonly Dictionary<string, string> IanaToWindowsMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Shanghai"] = "China Standard Time",
        ["Asia/Phnom_Penh"] = "SE Asia Standard Time",
        ["Asia/Bangkok"] = "SE Asia Standard Time",
        ["Asia/Ho_Chi_Minh"] = "SE Asia Standard Time",
        ["Asia/Singapore"] = "Singapore Standard Time",
        ["America/New_York"] = "Eastern Standard Time",
        ["Europe/London"] = "GMT Standard Time",
        ["Europe/Berlin"] = "W. Europe Standard Time",
        ["Asia/Tokyo"] = "Tokyo Standard Time",
        ["UTC"] = "UTC"
    };

    static readonly (string Id, string DisplayName)[] CommonZones =
    [
        ("Asia/Shanghai", "中国标准时间 (Asia/Shanghai)"),
        ("Asia/Phnom_Penh", "柬埔寨金边时间 (Asia/Phnom_Penh)"),
        ("Asia/Bangkok", "泰国曼谷时间 (Asia/Bangkok)"),
        ("Asia/Ho_Chi_Minh", "越南胡志明时间 (Asia/Ho_Chi_Minh)"),
        ("Asia/Singapore", "新加坡时间 (Asia/Singapore)"),
        ("Asia/Tokyo", "日本东京时间 (Asia/Tokyo)"),
        ("America/New_York", "美国东部时间 (America/New_York)"),
        ("Europe/London", "英国伦敦时间 (Europe/London)"),
        ("Europe/Berlin", "欧洲中部时间 (Europe/Berlin)"),
        ("UTC", "协调世界时 (UTC)")
    ];

    readonly IBookRegistryStore _registry;
    readonly string _defaultTimeZone;

    public BookTimeZoneClock(IBookRegistryStore registry, IOptions<LedgerlineRuntimeOptions>? options = null)
    {
        _registry = registry;
        _defaultTimeZone = string.IsNullOrWhiteSpace(options?.Value.DefaultTimeZone)
            ? "Asia/Shanghai"
            : options!.Value.DefaultTimeZone.Trim();
    }

    public BookDateContext GetContext(int bookId)
    {
        var (tzId, tz) = ResolveBookTimeZone(bookId);
        var utcNow = DateTime.UtcNow;
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, tz);
        var today = localNow.Date;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var monthEnd = new DateTime(today.Year, today.Month, DateTime.DaysInMonth(today.Year, today.Month));
        var offsetMinutes = (int)Math.Round(tz.GetUtcOffset(utcNow).TotalMinutes);

        return new BookDateContext(
            BookId: bookId,
            TimeZoneId: tzId,
            UtcNow: utcNow,
            LocalNow: localNow,
            Today: today,
            MonthStart: monthStart,
            MonthEnd: monthEnd,
            UtcOffsetMinutes: offsetMinutes);
    }

    public DateTime TodayInBook(int bookId) => GetContext(bookId).Today;

    public DateTime NowInBook(int bookId) => GetContext(bookId).LocalNow;

    public DateTime ToBookDate(int bookId, DateTime utc)
    {
        var (_, tz) = ResolveBookTimeZone(bookId);
        var normalizedUtc = utc.Kind switch
        {
            DateTimeKind.Utc => utc,
            DateTimeKind.Local => utc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        };
        return TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, tz).Date;
    }

    public IReadOnlyList<TimeZoneOption> ListCommonTimeZones()
    {
        var now = DateTime.UtcNow;
        var list = new List<TimeZoneOption>(CommonZones.Length);
        foreach (var (id, display) in CommonZones)
        {
            var tz = ResolveTimeZoneInfo(id);
            var offsetMinutes = (int)Math.Round(tz.GetUtcOffset(now).TotalMinutes);
            list.Add(new TimeZoneOption(id, display, offsetMinutes));
        }
        return list;
    }

    (string TimeZoneId, TimeZoneInfo Info) ResolveBookTimeZone(int bookId)
    {
        var book = _registry.FindById(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var tzId = string.IsNullOrWhiteSpace(book.TimeZone) ? _defaultTimeZone : book.TimeZone.Trim();
        return (tzId, ResolveTimeZoneInfo(tzId));
    }

    public static TimeZoneInfo ResolveTimeZoneInfo(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return TimeZoneInfo.Utc;

        var id = timeZoneId.Trim();
        if (id.Equals("UTC", StringComparison.OrdinalIgnoreCase) || id.Equals("Etc/UTC", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Utc;

        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var direct))
            return direct;

        if (IanaToWindowsMap.TryGetValue(id, out var mappedWin)
            && TimeZoneInfo.TryFindSystemTimeZoneById(mappedWin, out var mappedTz))
            return mappedTz;

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var winId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(winId, out var convertedWin))
            return convertedWin;

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var ianaId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var convertedIana))
            return convertedIana;

        return TimeZoneInfo.Utc;
    }
}

// ============================================================
// 3. In-Memory Snapshot Backup & Isolated Restore Service
// ============================================================

/// Takes point-in-time UTF-8 JSON snapshots of live GlBooks with SHA-256 integrity verification,
/// automatic retention pruning (default keep 7 per book), and restore-as-new-book isolation.
public sealed class InMemorySnapshotBackupService : IBackupService
{
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        IncludeFields = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    readonly object _lock = new();
    readonly Dictionary<string, BackupPayload> _backups = new(StringComparer.OrdinalIgnoreCase);
    readonly MultiBookManager _books;
    readonly IBookRegistryStore _registry;
    readonly AccessControlService _access;
    readonly ISnapshotUpgradeRunner? _upgradeRunner;
    readonly int _defaultRetention;

    sealed record BackupPayload(
        BookBackupRecord Meta,
        byte[] SnapshotUtf8,
        BookRecord SourceBookCopy);

    public InMemorySnapshotBackupService(
        MultiBookManager books,
        IBookRegistryStore registry,
        AccessControlService access,
        IOptions<LedgerlineRuntimeOptions>? options = null,
        ISnapshotUpgradeRunner? upgradeRunner = null)
    {
        _books = books;
        _registry = registry;
        _access = access;
        _upgradeRunner = upgradeRunner;
        _defaultRetention = Math.Max(1, options?.Value.BackupRetentionCount ?? 7);
    }

    public BookBackupRecord CreateBackup(int actorUserId, int bookId, bool automatic = false, string? notes = null)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var rec = _registry.FindById(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var gl = _books.GetLiveBook(bookId);
        byte[] payloadBytes;
        lock (gl)
        {
            var snapshot = gl.ToSnapshot();
            payloadBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOpts);
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
        var createdAt = DateTime.UtcNow;
        var backupId = $"bk-{rec.Code.ToLowerInvariant()}-{createdAt:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var meta = new BookBackupRecord(
            BackupId: backupId,
            SourceBookId: rec.Id,
            SourceBookCode: rec.Code,
            SourceBookName: rec.Name,
            CreatedAtUtc: createdAt,
            SizeBytes: payloadBytes.LongLength,
            Sha256: sha256,
            IsAutomatic: automatic,
            Notes: notes?.Trim() ?? (automatic ? "自动定时快照备份" : "手动快照备份"));

        lock (_lock)
        {
            _backups[backupId] = new BackupPayload(meta, payloadBytes, rec.Clone());
            PruneLocked(bookId, _defaultRetention);
        }

        _access.Log(
            actor,
            rec.Id,
            "backup.created",
            backupId,
            $"创建账套 {rec.Code} 快照备份（{payloadBytes.LongLength} bytes, automatic={automatic}）",
            true,
            null);

        return meta;
    }

    public IReadOnlyList<BookBackupRecord> ListBackups(int? bookId = null)
    {
        lock (_lock)
        {
            IEnumerable<BackupPayload> query = _backups.Values;
            if (bookId is int bid)
                query = query.Where(b => b.Meta.SourceBookId == bid);

            return query
                .OrderByDescending(b => b.Meta.CreatedAtUtc)
                .ThenByDescending(b => b.Meta.BackupId, StringComparer.Ordinal)
                .Select(b => b.Meta)
                .ToList();
        }
    }

    public BackupRestoreResult RestoreAsNewBook(int actorUserId, string backupId, string newBookCode, string newBookName)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        BackupPayload entry;
        lock (_lock)
        {
            if (!_backups.TryGetValue(backupId?.Trim() ?? "", out var found))
                throw new NotFoundDomainException($"备份不存在：{backupId}");
            entry = found;
        }

        // Verify payload integrity before mutating any registry state
        var actualHash = Convert.ToHexString(SHA256.HashData(entry.SnapshotUtf8)).ToLowerInvariant();
        if (!actualHash.Equals(entry.Meta.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"备份 {entry.Meta.BackupId} 校验失败（SHA-256 不匹配）");

        var snapshot = JsonSerializer.Deserialize<GlSnapshot>(entry.SnapshotUtf8, JsonOpts)
            ?? throw new ArgumentException($"备份 {entry.Meta.BackupId} 快照内容无法反序列化");

        if (_upgradeRunner != null && snapshot.Format < GlSnapshot.CurrentFormat)
            _upgradeRunner.Upgrade(snapshot, dryRun: false);

        var src = entry.SourceBookCopy;
        var created = _books.CreateBook(
            actorUserId,
            new CreateBookReq(
                Code: newBookCode,
                Name: newBookName,
                TemplateCode: "EMPTY",
                Country: src.Country,
                Currency: src.Currency,
                AmountDecimals: src.AmountDecimals,
                VatDueDay: src.VatDueDay,
                ReturnCurrency: src.ReturnCurrency,
                TimeZone: src.TimeZone,
                Locale: src.Locale,
                SeedDemoData: false,
                Notes: $"从备份 {entry.Meta.BackupId} 恢复（源账套 {entry.Meta.SourceBookCode}）"));

        var targetGl = _books.GetLiveBook(created.Id);
        int postedDocs, entries;
        lock (targetGl)
        {
            targetGl.FromSnapshot(snapshot);
            targetGl.M.Company.Code = created.Code;
            targetGl.M.Company.Name = created.Name;
            targetGl.M.Company.Country = created.Country;
            targetGl.M.Company.Currency = created.Currency;
            targetGl.M.Company.AmountDecimals = created.AmountDecimals;
            targetGl.M.Company.VatDueDay = created.VatDueDay;
            targetGl.M.Company.ReturnCurrency = created.ReturnCurrency;
            targetGl.Save();

            postedDocs = targetGl.Docs.Count(d => d.Posted);
            entries = targetGl.Entries.Count;
        }

        _access.Log(
            actor,
            created.Id,
            "backup.restored",
            entry.Meta.BackupId,
            $"将备份 {entry.Meta.BackupId} 恢复为新账套 #{created.Id} {created.Code}（{created.Name}）",
            true,
            null);

        return new BackupRestoreResult(
            BackupId: entry.Meta.BackupId,
            SourceBookId: entry.Meta.SourceBookId,
            NewBookId: created.Id,
            NewBookCode: created.Code,
            NewBookName: created.Name,
            RestoredAtUtc: DateTime.UtcNow,
            PostedDocCount: postedDocs,
            GlEntryCount: entries);
    }

    public int PruneOldBackups(int bookId, int keepCount = 7)
    {
        lock (_lock)
        {
            return PruneLocked(bookId, Math.Max(1, keepCount));
        }
    }

    public bool DeleteBackup(int actorUserId, string backupId)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        var key = backupId?.Trim() ?? "";

        BackupPayload? removed = null;
        lock (_lock)
        {
            if (!_backups.TryGetValue(key, out var found))
            {
                _access.RequirePermission(actorUserId, null, Permissions.BooksManage);
                return false;
            }

            _access.RequirePermission(actorUserId, found.Meta.SourceBookId, Permissions.BooksManage);
            if (_backups.Remove(key))
                removed = found;
        }

        if (removed != null)
        {
            _access.Log(
                actor,
                removed.Meta.SourceBookId,
                "backup.deleted",
                removed.Meta.BackupId,
                $"删除账套 {removed.Meta.SourceBookCode} 备份 {removed.Meta.BackupId}",
                true,
                null);
            return true;
        }

        return false;
    }

    int PruneLocked(int bookId, int keepCount)
    {
        var toRemove = _backups.Values
            .Where(b => b.Meta.SourceBookId == bookId)
            .OrderByDescending(b => b.Meta.CreatedAtUtc)
            .ThenByDescending(b => b.Meta.BackupId, StringComparer.Ordinal)
            .Skip(keepCount)
            .Select(b => b.Meta.BackupId)
            .ToList();

        foreach (var id in toRemove)
            _backups.Remove(id);

        return toRemove.Count;
    }
}

// ============================================================
// 4. Data Residency Service
// ============================================================

/// Manages per-book geographic data residency regions and database shard routing,
/// auto-deriving sensible regional defaults from each book's country code.
public sealed class InMemoryDataResidencyService : IDataResidencyService
{
    static readonly IReadOnlyList<DataRegionDef> BuiltInRegions =
    [
        new("cn-east", "中国华东（上海）", "CN", "PRC-PIPL", "pg://cn-east.ledgerline.internal:5432/ledgerline_cn", true),
        new("ap-southeast-sg", "亚太东南（新加坡）", "SG", "SG-PDPA", "pg://ap-sg.ledgerline.internal:5432/ledgerline_sg", true),
        new("kh-phnompenh", "柬埔寨（金边）", "KH", "KH-GDT", "pg://kh-pnh.ledgerline.internal:5432/ledgerline_kh", true),
        new("th-bangkok", "泰国（曼谷）", "TH", "TH-PDPA", "pg://th-bkk.ledgerline.internal:5432/ledgerline_th", true),
        new("vn-hcmc", "越南（胡志明市）", "VN", "VN-PDPD", "pg://vn-sgn.ledgerline.internal:5432/ledgerline_vn", true),
        new("eu-central", "欧洲中部（法兰克福）", "DE", "EU-GDPR", "pg://eu-fra.ledgerline.internal:5432/ledgerline_eu", true)
    ];

    readonly object _lock = new();
    readonly Dictionary<int, BookResidencyAssignment> _explicit = new();
    readonly IBookRegistryStore _registry;
    readonly AccessControlService _access;

    public InMemoryDataResidencyService(IBookRegistryStore registry, AccessControlService access)
    {
        _registry = registry;
        _access = access;
    }

    public IReadOnlyList<DataRegionDef> ListRegions() => BuiltInRegions;

    public BookResidencyAssignment GetAssignment(int bookId)
    {
        var book = _registry.FindById(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        lock (_lock)
        {
            if (_explicit.TryGetValue(bookId, out var assigned))
                return assigned with { BookCode = book.Code };
        }

        return DeriveDefault(book);
    }

    public IReadOnlyList<BookResidencyAssignment> ListAssignments()
    {
        var books = _registry.List(includeArchived: true);
        lock (_lock)
        {
            var result = new List<BookResidencyAssignment>(books.Count);
            foreach (var book in books)
            {
                result.Add(_explicit.TryGetValue(book.Id, out var assigned)
                    ? assigned with { BookCode = book.Code }
                    : DeriveDefault(book));
            }
            return result;
        }
    }

    public BookResidencyAssignment AssignBookRegion(
        int actorUserId,
        int bookId,
        string regionCode,
        string? shard = null,
        string? notes = null)
    {
        var actor = _access.RequireActiveUser(actorUserId);
        _access.RequirePermission(actorUserId, bookId, Permissions.BooksManage);

        var book = _registry.FindById(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var code = AccessControlService.NormalizeRequired(regionCode, "数据驻留区域代码").ToLowerInvariant();
        var region = BuiltInRegions.FirstOrDefault(r => r.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"未知数据驻留区域：{code}（可选：{string.Join(" / ", BuiltInRegions.Select(r => r.Code))}）");

        if (!region.Active)
            throw new ArgumentException($"数据驻留区域已停用：{region.Code}");

        var effectiveShard = string.IsNullOrWhiteSpace(shard) ? $"{region.Code}-shard-01" : shard.Trim();
        var assignment = new BookResidencyAssignment(
            BookId: book.Id,
            BookCode: book.Code,
            RegionCode: region.Code,
            DatabaseShard: effectiveShard,
            EncryptionAtRest: true,
            AssignedAtUtc: DateTime.UtcNow,
            Notes: notes?.Trim() ?? $"管理员分配至 {region.Name}");

        lock (_lock)
        {
            _explicit[book.Id] = assignment;
        }

        _access.Log(
            actor,
            book.Id,
            "residency.assigned",
            book.Code,
            $"变更账套 {book.Code} 数据驻留区域为 {region.Code}（分片 {effectiveShard}）",
            true,
            null);

        return assignment;
    }

    static BookResidencyAssignment DeriveDefault(BookRecord book)
    {
        var regionCode = book.Country.ToUpperInvariant() switch
        {
            "CN" => "cn-east",
            "KH" => "kh-phnompenh",
            "TH" => "th-bangkok",
            "VN" => "vn-hcmc",
            "SG" => "ap-southeast-sg",
            "DE" or "FR" or "NL" or "IT" or "ES" or "EU" => "eu-central",
            _ => "ap-southeast-sg"
        };

        return new BookResidencyAssignment(
            BookId: book.Id,
            BookCode: book.Code,
            RegionCode: regionCode,
            DatabaseShard: $"{regionCode}-shard-01",
            EncryptionAtRest: true,
            AssignedAtUtc: book.CreatedAtUtc,
            Notes: $"按账套所属国家（{book.Country}）自动推导默认驻留区域");
    }
}

// ============================================================
// 5. Local Embedded PostgreSQL Lifecycle Manager
// ============================================================

/// Desktop embedded PostgreSQL lifecycle manager. Inspects configured binary & data directories
/// and reports accurate status without crashing when PostgreSQL binaries are not installed yet.
public sealed class LocalEmbeddedPgManager : IEmbeddedDatabaseManager
{
    const string BinDirEnv = "LEDGERLINE_EMBEDDED_PG_BIN";
    const int DefaultEmbeddedPort = 54329;

    readonly string _dataDir;
    readonly string _binDir;
    readonly int _port;

    public LocalEmbeddedPgManager(IOptions<LedgerlineRuntimeOptions>? options = null)
    {
        var opts = options?.Value ?? new LedgerlineRuntimeOptions();
        var baseDataDir = string.IsNullOrWhiteSpace(opts.DataDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "data")
            : Path.GetFullPath(opts.DataDirectory);

        _dataDir = Path.Combine(baseDataDir, "embedded-pg");
        var envBin = Environment.GetEnvironmentVariable(BinDirEnv);
        _binDir = !string.IsNullOrWhiteSpace(envBin)
            ? Path.GetFullPath(envBin.Trim())
            : Path.Combine(baseDataDir, "pg-bin");
        _port = DefaultEmbeddedPort;
    }

    public EmbeddedPgStatus GetStatus()
    {
        var pgCtl = ResolveBinary("pg_ctl");
        var postgres = ResolveBinary("postgres");
        var installed = pgCtl != null && postgres != null;
        var version = ReadPgVersion(_dataDir);
        var running = IsPostmasterRunning(_dataDir);
        var preview = $"Host=127.0.0.1;Port={_port};Database=ledgerline;Username=postgres;Password=****";

        string message;
        if (!installed)
        {
            message = $"未检测到内嵌 PostgreSQL 二进制文件（查找目录：{_binDir}，可通过环境变量 {BinDirEnv} 指定）。";
        }
        else if (running)
        {
            message = $"内嵌 PostgreSQL 运行中（端口 {_port}）。";
        }
        else if (Directory.Exists(_dataDir) && File.Exists(Path.Combine(_dataDir, "PG_VERSION")))
        {
            message = "内嵌 PostgreSQL 已安装且数据目录已初始化，当前未运行。";
        }
        else
        {
            message = "内嵌 PostgreSQL 已安装，尚未初始化数据目录。";
        }

        return new EmbeddedPgStatus(
            Installed: installed,
            Running: running,
            Version: version,
            DataDir: _dataDir,
            Port: _port,
            ConnectionStringPreview: preview,
            Message: message);
    }

    public async Task<EmbeddedPgStatus> EnsureStartedAsync(CancellationToken ct = default)
    {
        var status = GetStatus();
        if (!status.Installed || status.Running)
            return status;

        var pgCtl = ResolveBinary("pg_ctl");
        var initDb = ResolveBinary("initdb");
        if (pgCtl == null)
            return status;

        try
        {
            Directory.CreateDirectory(_dataDir);
            if (!File.Exists(Path.Combine(_dataDir, "PG_VERSION")) && initDb != null)
            {
                var initRes = await RunProcessAsync(initDb, $"-D \"{_dataDir}\" -U postgres --encoding=UTF8 --no-locale", ct);
                if (!initRes.Ok)
                    return GetStatus() with { Message = $"initdb 初始化失败：{initRes.Output}" };
            }

            var logFile = Path.Combine(_dataDir, "postgres.log");
            var startRes = await RunProcessAsync(pgCtl, $"-D \"{_dataDir}\" -l \"{logFile}\" -o \"-p {_port}\" start", ct);
            var updated = GetStatus();
            return startRes.Ok
                ? updated
                : updated with { Message = $"pg_ctl 启动失败：{startRes.Output}" };
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            return GetStatus() with { Message = $"启动内嵌 PostgreSQL 异常：{ex.Message}" };
        }
    }

    public async Task<EmbeddedPgStatus> StopAsync(CancellationToken ct = default)
    {
        var status = GetStatus();
        if (!status.Installed || !status.Running)
            return status;

        var pgCtl = ResolveBinary("pg_ctl");
        if (pgCtl == null)
            return status;

        try
        {
            var stopRes = await RunProcessAsync(pgCtl, $"-D \"{_dataDir}\" stop -m fast", ct);
            var updated = GetStatus();
            return stopRes.Ok
                ? updated
                : updated with { Message = $"pg_ctl 停止失败：{stopRes.Output}" };
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            return GetStatus() with { Message = $"停止内嵌 PostgreSQL 异常：{ex.Message}" };
        }
    }

    string? ResolveBinary(string name)
    {
        var exeName = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
        var direct = Path.Combine(_binDir, exeName);
        if (File.Exists(direct)) return direct;

        var nested = Path.Combine(_binDir, "bin", exeName);
        if (File.Exists(nested)) return nested;

        return null;
    }

    static string ReadPgVersion(string dataDir)
    {
        try
        {
            var versionFile = Path.Combine(dataDir, "PG_VERSION");
            return File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    static bool IsPostmasterRunning(string dataDir)
    {
        try
        {
            var pidFile = Path.Combine(dataDir, "postmaster.pid");
            if (!File.Exists(pidFile)) return false;

            var firstLine = File.ReadLines(pidFile).FirstOrDefault()?.Trim();
            if (!int.TryParse(firstLine, out var pid) || pid <= 0) return false;

            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    static async Task<(bool Ok, string Output)> RunProcessAsync(string fileName, string arguments, CancellationToken ct)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        proc.Start();
        var stdOutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var output = (await stdOutTask + "\n" + await stdErrTask).Trim();
        return (proc.ExitCode == 0, output);
    }
}

// ============================================================
// 6. Local Disk Blob Storage (Path-Traversal Safe + Atomic Rename)
// ============================================================

/// Local-folder implementation of IBlobStorage with strict path-traversal protection
/// and atomic temp-file write + rename semantics.
public sealed class LocalDiskBlobStorage : IBlobStorage
{
    readonly string _rootDir;
    readonly string _rootDirWithSeparator;
    static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    [ActivatorUtilitiesConstructor]
    public LocalDiskBlobStorage(IOptions<LedgerlineRuntimeOptions> options)
        : this(options?.Value.BlobDirectory)
    {
    }

    public LocalDiskBlobStorage(string? rootDirectory = null)
    {
        var configured = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Directory.GetCurrentDirectory(), "data", "blobs")
            : rootDirectory.Trim();

        _rootDir = Path.GetFullPath(configured);
        _rootDirWithSeparator = _rootDir.EndsWith(Path.DirectorySeparatorChar)
            ? _rootDir
            : _rootDir + Path.DirectorySeparatorChar;
    }

    public void Put(string key, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var fullPath = ResolveSafePath(key);
        var parent = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(parent);

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(content, 0, content.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // Best-effort temp cleanup
            }
            throw;
        }
    }

    public byte[]? Get(string key)
    {
        var fullPath = ResolveSafePath(key);
        return File.Exists(fullPath) ? File.ReadAllBytes(fullPath) : null;
    }

    public bool Delete(string key)
    {
        var fullPath = ResolveSafePath(key);
        if (!File.Exists(fullPath)) return false;
        File.Delete(fullPath);
        return true;
    }

    public bool Exists(string key)
    {
        var fullPath = ResolveSafePath(key);
        return File.Exists(fullPath);
    }

    string ResolveSafePath(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("存储键（StorageKey）不能为空");

        if (key.Contains('\0') || key.Contains(':'))
            throw new ArgumentException("存储键包含非法字符");

        var normalized = key.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized))
            throw new ArgumentException("存储键不允许使用绝对路径");

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
            throw new ArgumentException("存储键不允许包含路径穿越片段（. 或 ..）");

        var combined = Path.Combine(_rootDir, Path.Combine(segments));
        var fullPath = Path.GetFullPath(combined);

        if (!fullPath.StartsWith(_rootDirWithSeparator, PathComparison))
            throw new ArgumentException("非法存储路径（检测到路径穿越）");

        return fullPath;
    }
}
