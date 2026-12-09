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
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Ledgerline.Application.Platform;

// ============================================================
// 3. In-Memory Snapshot Backup & Isolated Restore Service
// ============================================================

/// Takes point-in-time UTF-8 JSON snapshots of live GlBooks with SHA-256 integrity verification,
/// automatic retention pruning (default keep 7 per book), and restore-as-new-book isolation.
/// 只做技术活：权限、审计、恢复时新建账套都在应用层 InfraRuntimeApp 里。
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
    readonly ISnapshotUpgradeRunner? _upgradeRunner;
    readonly int _defaultRetention;

    sealed record BackupPayload(
        BookBackupRecord Meta,
        byte[] SnapshotUtf8,
        BookRecord SourceBookCopy);

    public InMemorySnapshotBackupService(
        MultiBookManager books,
        IBookRegistryStore registry,
        IOptions<LedgerlineRuntimeOptions>? options = null,
        ISnapshotUpgradeRunner? upgradeRunner = null)
    {
        _books = books;
        _registry = registry;
        _upgradeRunner = upgradeRunner;
        _defaultRetention = Math.Max(1, options?.Value.BackupRetentionCount ?? 7);
    }

    public BookBackupRecord CreateBackup(int bookId, bool automatic = false, string? notes = null)
    {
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

        return meta;
    }

    public BookBackupRecord? FindBackup(string backupId)
    {
        lock (_lock)
        {
            return _backups.TryGetValue(backupId?.Trim() ?? "", out var found) ? found.Meta : null;
        }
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

    public BackupRestoreSource OpenForRestore(string backupId)
    {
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

        return new BackupRestoreSource(entry.Meta, snapshot, entry.SourceBookCopy.Clone());
    }

    public int PruneOldBackups(int bookId, int keepCount = 7)
    {
        lock (_lock)
        {
            return PruneLocked(bookId, Math.Max(1, keepCount));
        }
    }

    public bool DeleteBackup(string backupId)
    {
        lock (_lock)
        {
            return _backups.Remove(backupId?.Trim() ?? "");
        }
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

    /// 只做技术活：权限和审计在应用层 InfraRuntimeApp 里。
    public InMemoryDataResidencyService(IBookRegistryStore registry)
    {
        _registry = registry;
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
        int bookId,
        string regionCode,
        string? shard = null,
        string? notes = null)
    {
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

