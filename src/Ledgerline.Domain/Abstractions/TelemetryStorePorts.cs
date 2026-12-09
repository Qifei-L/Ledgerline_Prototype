namespace Ledgerline.Domain.Abstractions;

// 遥测收集器（InMemoryTelemetryCollector）的状态存放处：收集器在内存里照旧无锁计数，
// 后台每隔一段时间把当前状态整份交给这个端口，启动时读回来接着数。请求处理路径不碰这个端口。

/// 一条路由（或 "OP xxx" 操作）的累计数字和最近的耗时样本（样本从旧到新，最多 512 个）。
public sealed record TelemetryRouteState(
    string RouteKey,
    long TotalCount,
    long ErrorCount,
    double TotalDurationMs,
    double MaxMs,
    DateTime LastSeenUtc,
    double[] Samples);

/// 收集器某一刻的全部状态；慢操作从旧到新。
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
    /// false = 不落地（默认的内存实现），收集器就不去定时保存。
    bool IsPersistent { get; }
    /// 启动时读一次；还没存过返回 null。
    TelemetryState? Load();
    /// 一个事务里把库里的状态换成这份：计数覆盖、样本整体替换、慢操作追加新的并裁掉被环形缓冲挤出去的。
    void Save(TelemetryState state);
}

/// 默认实现：什么都不存（json / 纯内存模式，和以前一样）。
public sealed class InMemoryTelemetryStore : ITelemetryStore
{
    public bool IsPersistent => false;
    public TelemetryState? Load() => null;
    public void Save(TelemetryState state) { }
}
