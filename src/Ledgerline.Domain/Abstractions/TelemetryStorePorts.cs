namespace Ledgerline.Domain.Abstractions;

// The state store of the telemetry collector (InMemoryTelemetryCollector): the collector still counts in memory without locks,
// and every so often the background hands the whole current state to this port, and reads it back at startup to go on counting. The request handling path does not touch this port.

/// The accumulated numbers of one route (or "OP xxx" operation) and the latest duration samples (samples from old to new, at most 512).
public sealed record TelemetryRouteState(
    string RouteKey,
    long TotalCount,
    long ErrorCount,
    double TotalDurationMs,
    double MaxMs,
    DateTime LastSeenUtc,
    double[] Samples);

/// The whole state of the collector at one moment; slow operations from old to new.
public sealed record TelemetryState(
    DateTime StartedAtUtc,
    long TotalRequests,
    long TotalErrors,
    long TotalDurationMicros,
    long NextSlowId,
    IReadOnlyList<TelemetryRouteState> Routes,
    IReadOnlyList<SlowOperationEntry> SlowOperations);

public interface ITelemetryStore
{
    /// false = not persisted (the default in-memory implementation), and the collector does not save on a timer.
    bool IsPersistent { get; }
    /// Read once at startup; returns null if nothing was stored yet.
    TelemetryState? Load();
    /// In one transaction replace the state in the database with this one: counts overwritten, samples replaced as a whole, slow operations appended with the new ones, and those pushed out by the ring buffer trimmed.
    void Save(TelemetryState state);
}

/// The default implementation: stores nothing (json / pure in-memory mode, as before).
public sealed class InMemoryTelemetryStore : ITelemetryStore
{
    public bool IsPersistent => false;
    public TelemetryState? Load() => null;
    public void Save(TelemetryState state) { }
}
