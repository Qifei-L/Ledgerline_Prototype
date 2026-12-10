using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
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
    /// Where encrypted entries are kept: in memory by default; in postgres mode replaced by tables of the management database (only ciphertext in the database; the master key is in the environment variable, not in the database).
    readonly ISecretVaultStore _vault;

    public ChainedSecretProvider(ISecretVaultStore? vault = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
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
            return _vault.Find(canonical) is { } entry ? TryDecrypt(entry) : null;
        }
    }

    public SecretMetadata SetSecret(string key, string value)
    {
        var canonical = NormalizeKey(key);
        if (string.IsNullOrEmpty(value))
            throw new ArgumentException(L.T("The secret value cannot be empty"));

        var now = DateTime.UtcNow;
        var encrypted = Encrypt(canonical, value, now);

        lock (_lock)
        {
            _vault.Put(encrypted);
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
            return _vault.Delete(canonical);
        }
    }

    public IReadOnlyList<SecretMetadata> ListMetadata()
    {
        var byKey = new Dictionary<string, SecretMetadata>(StringComparer.OrdinalIgnoreCase);

        lock (_lock)
        {
            foreach (var entry in _vault.List())
            {
                var decrypted = TryDecrypt(entry);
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
            throw new ArgumentException(L.T("The secret name cannot be empty"));
        if (trimmed.Length > 128 || !Regex.IsMatch(trimmed, @"^[A-Za-z0-9_.\-:]+$"))
            throw new ArgumentException(L.T("The secret name only allows 1-128 letters, digits and _ . - :"));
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

    StoredSecret Encrypt(string canonicalKey, string plaintext, DateTime updatedAtUtc)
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
            return new StoredSecret(canonicalKey, nonce, cipher, tag, updatedAtUtc);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    /// If the ciphertext in the database was encrypted with another master key (without LEDGERLINE_VAULT_MASTER_KEY set, every startup has a new random master key) it cannot be read: it is treated as having no value.
    string? TryDecrypt(StoredSecret entry)
    {
        try { return Decrypt(entry); }
        catch (CryptographicException) { return null; }
    }

    string Decrypt(StoredSecret entry)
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

    static (string Id, string DisplayName)[] CommonZones => L.Cached<(string Id, string DisplayName)[]>(() => [
        ("Asia/Shanghai", L.T("China Standard Time (Asia/Shanghai)")),
        ("Asia/Phnom_Penh", L.T("Cambodia Phnom Penh time (Asia/Phnom_Penh)")),
        ("Asia/Bangkok", L.T("Thailand Bangkok time (Asia/Bangkok)")),
        ("Asia/Ho_Chi_Minh", L.T("Vietnam Ho Chi Minh time (Asia/Ho_Chi_Minh)")),
        ("Asia/Singapore", L.T("Singapore time (Asia/Singapore)")),
        ("Asia/Tokyo", L.T("Japan Tokyo time (Asia/Tokyo)")),
        ("America/New_York", L.T("US Eastern time (America/New_York)")),
        ("Europe/London", L.T("UK London time (Europe/London)")),
        ("Europe/Berlin", L.T("Central European time (Europe/Berlin)")),
        ("UTC", L.T("Coordinated Universal Time (UTC)"))
    ]);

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
            ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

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
            message = L.T("No embedded PostgreSQL binaries were found (searched directory: {0}; can be set with the environment variable {1}).", _binDir, BinDirEnv);
        }
        else if (running)
        {
            message = L.T("Embedded PostgreSQL is running (port {0}).", _port);
        }
        else if (Directory.Exists(_dataDir) && File.Exists(Path.Combine(_dataDir, "PG_VERSION")))
        {
            message = L.T("Embedded PostgreSQL is installed and the data directory is initialized; it is not running.");
        }
        else
        {
            message = L.T("Embedded PostgreSQL is installed; the data directory is not initialized yet.");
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
                    return GetStatus() with { Message = L.T("initdb failed: {0}", initRes.Output) };
            }

            var logFile = Path.Combine(_dataDir, "postgres.log");
            var startRes = await RunProcessAsync(pgCtl, $"-D \"{_dataDir}\" -l \"{logFile}\" -o \"-p {_port}\" start", ct);
            var updated = GetStatus();
            return startRes.Ok
                ? updated
                : updated with { Message = L.T("pg_ctl start failed: {0}", startRes.Output) };
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            return GetStatus() with { Message = L.T("Error starting embedded PostgreSQL: {0}", ex.Message) };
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
                : updated with { Message = L.T("pg_ctl stop failed: {0}", stopRes.Output) };
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException)
        {
            return GetStatus() with { Message = L.T("Error stopping embedded PostgreSQL: {0}", ex.Message) };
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
            throw new ArgumentException(L.T("The storage key (StorageKey) cannot be empty"));

        if (key.Contains('\0') || key.Contains(':'))
            throw new ArgumentException(L.T("The storage key contains illegal characters"));

        var normalized = key.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized))
            throw new ArgumentException(L.T("The storage key cannot be an absolute path"));

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".."))
            throw new ArgumentException(L.T("The storage key cannot contain path traversal segments (. or ..)"));

        var combined = Path.Combine(_rootDir, Path.Combine(segments));
        var fullPath = Path.GetFullPath(combined);

        if (!fullPath.StartsWith(_rootDirWithSeparator, PathComparison))
            throw new ArgumentException(L.T("Illegal storage path (path traversal detected)"));

        return fullPath;
    }
}
