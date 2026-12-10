using System.Collections.Concurrent;
using System.Text;
using Ledgerline.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure.Logging;

/// Runtime log levels: the spelling stored and the rank used to filter by minimum level.
public static class RuntimeLogLevels
{
    /// How many recent runtime log entries are kept.
    public const int DefaultCapacity = 2000;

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
