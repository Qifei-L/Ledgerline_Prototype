using System.Collections.Concurrent;
using System.Text;
using Ledgerline.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure.Logging;

/// Thread-safe bounded ring buffer holding the most recent 2,000 structured runtime log entries.
public sealed class InMemoryRuntimeLogStore : IRuntimeLogStore
{
    public const int DefaultCapacity = 2000;

    readonly object _lock = new();
    readonly LogRecordEntry[] _ring;
    int _head;
    int _count;
    long _nextId = 1;

    [ActivatorUtilitiesConstructor]
    public InMemoryRuntimeLogStore()
        : this(DefaultCapacity)
    {
    }

    public InMemoryRuntimeLogStore(int capacity)
    {
        _ring = new LogRecordEntry[Math.Clamp(capacity, 100, 50_000)];
    }

    public LogRecordEntry Append(string level, string category, string message, string? exception = null)
    {
        var normalizedLevel = NormalizeLevel(level);
        var entry = new LogRecordEntry(
            Id: 0,
            TimestampUtc: DateTime.UtcNow,
            Level: normalizedLevel,
            Category: category?.Trim() ?? "",
            Message: message ?? "",
            Exception: string.IsNullOrWhiteSpace(exception) ? null : exception);

        lock (_lock)
        {
            entry = entry with { Id = _nextId++ };
            if (_count < _ring.Length)
            {
                var idx = (_head + _count) % _ring.Length;
                _ring[idx] = entry;
                _count++;
            }
            else
            {
                _ring[_head] = entry;
                _head = (_head + 1) % _ring.Length;
            }
        }

        return entry;
    }

    public IReadOnlyList<LogRecordEntry> Query(string? minLevel = null, string? categoryPrefix = null, int limit = 100)
    {
        var minRank = string.IsNullOrWhiteSpace(minLevel) ? 0 : LevelRank(minLevel);
        var catPrefix = categoryPrefix?.Trim();
        var take = Math.Clamp(limit, 1, _ring.Length);

        var results = new List<LogRecordEntry>(Math.Min(take, 256));

        lock (_lock)
        {
            // Traverse from newest to oldest
            for (var i = _count - 1; i >= 0 && results.Count < take; i--)
            {
                var entry = _ring[(_head + i) % _ring.Length];
                if (LevelRank(entry.Level) < minRank)
                    continue;

                if (!string.IsNullOrEmpty(catPrefix)
                    && !entry.Category.StartsWith(catPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                results.Add(entry);
            }
        }

        return results;
    }

    internal static string NormalizeLevel(string? level) => (level?.Trim().ToLowerInvariant()) switch
    {
        "trace" or "trc" => "Trace",
        "debug" or "dbg" => "Debug",
        "info" or "inf" or "information" => "Information",
        "warn" or "wrn" or "warning" => "Warning",
        "err" or "error" => "Error",
        "crit" or "critical" or "fatal" => "Critical",
        _ => "Information"
    };

    internal static int LevelRank(string? level) => (level?.Trim().ToLowerInvariant()) switch
    {
        "trace" or "trc" => 0,
        "debug" or "dbg" => 1,
        "info" or "inf" or "information" => 2,
        "warn" or "wrn" or "warning" => 3,
        "err" or "error" => 4,
        "crit" or "critical" or "fatal" => 5,
        _ => 2
    };
}

/// Daily-rolling file logger provider that writes `ledgerline-yyyyMMdd.log` and
/// `ledgerline-error-yyyyMMdd.log` when LogDirectory is configured, while feeding IRuntimeLogStore.
public sealed class DailyRollingFileLoggerProvider : ILoggerProvider
{
    readonly IRuntimeLogStore _logStore;
    readonly string? _logDirectory;
    readonly object _fileLock = new();
    readonly ConcurrentDictionary<string, DailyRollingFileLogger> _loggers = new(StringComparer.Ordinal);
    volatile bool _disposed;

    [ActivatorUtilitiesConstructor]
    public DailyRollingFileLoggerProvider(
        IRuntimeLogStore logStore,
        IOptions<LedgerlineRuntimeOptions>? options = null)
        : this(logStore, options?.Value.LogDirectory)
    {
    }

    public DailyRollingFileLoggerProvider(IRuntimeLogStore logStore, string? logDirectory)
    {
        _logStore = logStore ?? throw new ArgumentNullException(nameof(logStore));
        _logDirectory = string.IsNullOrWhiteSpace(logDirectory) ? null : Path.GetFullPath(logDirectory.Trim());
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new DailyRollingFileLogger(this, name));

    internal void Write(LogLevel logLevel, string category, string message, Exception? exception)
    {
        if (_disposed || logLevel == LogLevel.None) return;

        var levelName = logLevel.ToString();
        var exText = exception?.ToString();
        var entry = _logStore.Append(levelName, category, message, exText);

        if (_logDirectory == null) return;

        var line = FormatLine(entry);
        var dateStamp = entry.TimestampUtc.ToString("yyyyMMdd");
        var mainPath = Path.Combine(_logDirectory, $"ledgerline-{dateStamp}.log");
        var errorPath = logLevel >= LogLevel.Error
            ? Path.Combine(_logDirectory, $"ledgerline-error-{dateStamp}.log")
            : null;

        lock (_fileLock)
        {
            if (_disposed) return;
            try
            {
                Directory.CreateDirectory(_logDirectory);
                File.AppendAllText(mainPath, line, Encoding.UTF8);
                if (errorPath != null)
                    File.AppendAllText(errorPath, line, Encoding.UTF8);
            }
            catch
            {
                // Never let file sink I/O errors disrupt application execution
            }
        }
    }

    static string FormatLine(LogRecordEntry entry)
    {
        var shortLevel = entry.Level switch
        {
            "Trace" => "TRC",
            "Debug" => "DBG",
            "Information" => "INF",
            "Warning" => "WRN",
            "Error" => "ERR",
            "Critical" => "CRT",
            _ => "INF"
        };

        var sb = new StringBuilder(160);
        sb.Append(entry.TimestampUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
        sb.Append(" [").Append(shortLevel).Append("] ");
        sb.Append(entry.Category).Append(": ").Append(entry.Message);
        if (!string.IsNullOrEmpty(entry.Exception))
        {
            sb.AppendLine();
            sb.Append(entry.Exception);
        }
        sb.AppendLine();
        return sb.ToString();
    }

    public void Dispose()
    {
        _disposed = true;
        _loggers.Clear();
    }

    sealed class DailyRollingFileLogger(DailyRollingFileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var msg = formatter(state, exception);
            if (string.IsNullOrEmpty(msg) && exception == null) return;
            provider.Write(logLevel, category, msg, exception);
        }
    }

    sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose() { }
    }
}
