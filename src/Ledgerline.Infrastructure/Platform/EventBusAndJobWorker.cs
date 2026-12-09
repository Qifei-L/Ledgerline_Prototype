using System.Collections.Concurrent;
using System.Threading.Channels;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Infrastructure.Platform;

/// Channel-backed domain event bus with a 1000-event bounded history ring buffer and isolated async subscriber dispatch.
public sealed class ChannelDomainEventBus : IDomainEventBus, IDisposable
{
    public const int MaxRecentHistory = 1000;

    readonly Channel<DomainEvent> _channel = Channel.CreateBounded<DomainEvent>(new BoundedChannelOptions(2048)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });

    readonly object _historyLock = new();
    readonly DomainEvent?[] _ring = new DomainEvent?[MaxRecentHistory];
    int _ringHead;
    int _ringCount;

    readonly ConcurrentDictionary<long, Func<DomainEvent, CancellationToken, Task>> _subscribers = new();
    readonly CancellationTokenSource _cts = new();
    readonly ILogger<ChannelDomainEventBus>? _logger;
    readonly Task _dispatchTask;

    long _nextEventId;
    long _nextSubId;
    int _disposed;

    public ChannelDomainEventBus(ILogger<ChannelDomainEventBus>? logger = null)
    {
        _logger = logger;
        _dispatchTask = Task.Run(() => DispatchLoopAsync(_cts.Token));
    }

    public DomainEvent Publish(DomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        var copy = domainEvent.Clone();
        copy.Id = Interlocked.Increment(ref _nextEventId);
        if (copy.OccurredAtUtc == default)
            copy.OccurredAtUtc = DateTime.UtcNow;

        lock (_historyLock)
        {
            _ring[_ringHead] = copy.Clone();
            _ringHead = (_ringHead + 1) % MaxRecentHistory;
            if (_ringCount < MaxRecentHistory)
                _ringCount++;
        }

        _channel.Writer.TryWrite(copy.Clone());
        return copy;
    }

    public IDisposable Subscribe(Func<DomainEvent, CancellationToken, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var id = Interlocked.Increment(ref _nextSubId);
        _subscribers[id] = handler;
        return new Subscription(() => _subscribers.TryRemove(id, out _));
    }

    public IReadOnlyList<DomainEvent> QueryRecent(int? bookId = null, string? eventTypePrefix = null, int limit = 100)
    {
        var take = Math.Clamp(limit, 1, MaxRecentHistory);
        var prefix = string.IsNullOrWhiteSpace(eventTypePrefix) ? null : eventTypePrefix.Trim();

        List<DomainEvent> snapshot;
        lock (_historyLock)
        {
            snapshot = new List<DomainEvent>(_ringCount);
            for (var i = 0; i < _ringCount; i++)
            {
                var idx = (_ringHead - 1 - i + MaxRecentHistory) % MaxRecentHistory;
                var item = _ring[idx];
                if (item != null)
                    snapshot.Add(item.Clone());
            }
        }

        IEnumerable<DomainEvent> query = snapshot;
        if (bookId is int bid)
            query = query.Where(e => e.BookId == bid);
        if (prefix != null)
            query = query.Where(e => e.EventType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        return query.Take(take).ToList();
    }

    async Task DispatchLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var ev in _channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                foreach (var kv in _subscribers)
                {
                    try
                    {
                        await kv.Value(ev.Clone(), ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Domain event subscriber #{SubscriberId} failed handling {EventType} (#{EventId})",
                            kv.Key, ev.EventType, ev.Id);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _channel.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            _dispatchTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Ignore shutdown wait exceptions
        }
        _cts.Dispose();
    }

    sealed class Subscription(Action onDispose) : IDisposable
    {
        int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                onDispose();
        }
    }
}

/// Hosted background worker polling IJobQueueStore every 2 seconds and executing ready jobs cleanly.
public sealed class LedgerlineJobWorker(
    IJobQueueStore store,
    IJobRunner scheduler,
    ILogger<LedgerlineJobWorker> logger) : BackgroundService
{
    static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                IReadOnlyList<BackgroundJob> due;
                try
                {
                    due = store.DequeueReady(DateTime.UtcNow, maxCount: 10);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to dequeue ready background jobs");
                    continue;
                }

                foreach (var job in due)
                {
                    if (stoppingToken.IsCancellationRequested) break;
                    try
                    {
                        var finished = await scheduler.ExecuteJobNow(job.Id, stoppingToken).ConfigureAwait(false);
                        if (finished.Status == JobStatus.Succeeded)
                        {
                            logger.LogInformation("Background job #{JobId} ({JobType}) succeeded on attempt {Attempts}",
                                finished.Id, finished.JobType, finished.Attempts);
                        }
                        else
                        {
                            logger.LogWarning("Background job #{JobId} ({JobType}) ended with status {Status} (attempt {Attempts}/{MaxAttempts}): {Error}",
                                finished.Id, finished.JobType, finished.Status, finished.Attempts, finished.MaxAttempts, finished.LastError);
                        }
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Unhandled exception while executing background job #{JobId} ({JobType})",
                            job.Id, job.JobType);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown
        }
    }
}
