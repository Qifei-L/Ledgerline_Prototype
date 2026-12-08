using System.Collections.Concurrent;
using System.Threading.Channels;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ledgerline.Infrastructure.Platform;

/// Thread-safe in-memory implementation of IOrgStore with defensive cloning.
public sealed class InMemoryOrgStore : IOrgStore
{
    readonly object _lock = new();
    readonly Dictionary<int, Organization> _byId = new();
    readonly Dictionary<(int OrgId, int UserId), OrgMembership> _memberships = new();
    int _nextId = 1;

    public IReadOnlyList<Organization> List()
    {
        lock (_lock)
            return _byId.Values.OrderBy(o => o.Id).Select(o => o.Clone()).ToList();
    }

    public Organization? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var org) ? org.Clone() : null;
    }

    public Organization? FindByCode(string code)
    {
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public Organization Add(Organization org)
    {
        lock (_lock)
        {
            var copy = org.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public Organization Update(Organization org)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(org.Id))
                throw new NotFoundDomainException($"组织不存在：#{org.Id}");
            var copy = org.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool CodeExists(string code, int excludeId = 0)
    {
        lock (_lock)
            return _byId.Values.Any(o => o.Id != excludeId && o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<OrgMembership> ListMembers(int orgId)
    {
        lock (_lock)
            return _memberships.Values.Where(m => m.OrgId == orgId).OrderBy(m => m.UserId).Select(m => m.Clone()).ToList();
    }

    public IReadOnlyList<OrgMembership> ListMembershipsByUser(int userId)
    {
        lock (_lock)
            return _memberships.Values.Where(m => m.UserId == userId).OrderBy(m => m.OrgId).Select(m => m.Clone()).ToList();
    }

    public OrgMembership? FindMembership(int orgId, int userId)
    {
        lock (_lock)
            return _memberships.TryGetValue((orgId, userId), out var mem) ? mem.Clone() : null;
    }

    public OrgMembership UpsertMembership(OrgMembership membership)
    {
        lock (_lock)
        {
            var copy = membership.Clone();
            _memberships[(copy.OrgId, copy.UserId)] = copy;
            return copy.Clone();
        }
    }

    public bool RemoveMembership(int orgId, int userId)
    {
        lock (_lock)
            return _memberships.Remove((orgId, userId));
    }
}

/// Thread-safe in-memory implementation of IApiTokenStore indexed by ID and SHA-256 hash.
public sealed class InMemoryApiTokenStore : IApiTokenStore
{
    readonly object _lock = new();
    readonly Dictionary<int, PersonalApiToken> _byId = new();
    readonly Dictionary<string, int> _idByHash = new(StringComparer.Ordinal);
    int _nextId = 1;

    public PersonalApiToken Add(PersonalApiToken token)
    {
        lock (_lock)
        {
            var copy = token.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            if (!string.IsNullOrEmpty(copy.TokenHash))
                _idByHash[copy.TokenHash] = copy.Id;
            return copy.Clone();
        }
    }

    public PersonalApiToken? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var t) ? t.Clone() : null;
    }

    public PersonalApiToken? FindByHash(string tokenHash)
    {
        lock (_lock)
            return _idByHash.TryGetValue(tokenHash, out var id) && _byId.TryGetValue(id, out var t) ? t.Clone() : null;
    }

    public IReadOnlyList<PersonalApiToken> ListByUser(int userId)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.CreatedAtUtc)
                .ThenByDescending(t => t.Id)
                .Select(t => t.Clone())
                .ToList();
        }
    }

    public PersonalApiToken Update(PersonalApiToken token)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(token.Id, out var existing))
                throw new NotFoundDomainException($"API 令牌不存在：#{token.Id}");

            if (!string.Equals(existing.TokenHash, token.TokenHash, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(existing.TokenHash))
                    _idByHash.Remove(existing.TokenHash);
                if (!string.IsNullOrEmpty(token.TokenHash))
                    _idByHash[token.TokenHash] = token.Id;
            }

            var copy = token.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }
}

/// Thread-safe in-memory implementation of ISyncDeviceStore.
public sealed class InMemorySyncDeviceStore : ISyncDeviceStore
{
    readonly object _lock = new();
    readonly Dictionary<int, SyncDevice> _byId = new();
    int _nextId = 1;

    public SyncDevice Add(SyncDevice device)
    {
        lock (_lock)
        {
            var copy = device.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public SyncDevice? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var d) ? d.Clone() : null;
    }

    public SyncDevice? FindByUserAndKey(int userId, string deviceKey)
    {
        var key = deviceKey.Trim();
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(d =>
                d.UserId == userId &&
                d.DeviceKey.Equals(key, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public IReadOnlyList<SyncDevice> ListByUser(int userId)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(d => d.UserId == userId)
                .OrderByDescending(d => d.LastSyncAtUtc)
                .ThenByDescending(d => d.Id)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public SyncDevice Update(SyncDevice device)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(device.Id))
                throw new NotFoundDomainException($"同步设备不存在：#{device.Id}");
            var copy = device.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }
}

/// Thread-safe in-memory implementation of IJobQueueStore with atomic dequeue claiming.
public sealed class InMemoryJobQueueStore : IJobQueueStore
{
    readonly object _lock = new();
    readonly Dictionary<long, BackgroundJob> _byId = new();
    long _nextId = 1;

    public BackgroundJob Add(BackgroundJob job)
    {
        lock (_lock)
        {
            var copy = job.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public BackgroundJob? FindById(long id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var job) ? job.Clone() : null;
    }

    public BackgroundJob Update(BackgroundJob job)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(job.Id))
                throw new NotFoundDomainException($"后台任务不存在：#{job.Id}");
            var copy = job.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public IReadOnlyList<BackgroundJob> List(int? bookId = null, JobStatus? status = null, int limit = 100)
    {
        var take = Math.Clamp(limit, 1, 500);
        lock (_lock)
        {
            IEnumerable<BackgroundJob> q = _byId.Values;
            if (bookId is int bid) q = q.Where(j => j.BookId == bid);
            if (status is JobStatus st) q = q.Where(j => j.Status == st);
            return q.OrderByDescending(j => j.Id).Take(take).Select(j => j.Clone()).ToList();
        }
    }

    public IReadOnlyList<BackgroundJob> DequeueReady(DateTime nowUtc, int maxCount = 10)
    {
        var count = Math.Clamp(maxCount, 1, 100);
        lock (_lock)
        {
            var due = _byId.Values
                .Where(j => j.Status == JobStatus.Queued && j.RunAfterUtc <= nowUtc)
                .OrderBy(j => j.RunAfterUtc)
                .ThenBy(j => j.Id)
                .Take(count)
                .ToList();

            var claimed = new List<BackgroundJob>(due.Count);
            foreach (var job in due)
            {
                job.Status = JobStatus.Running;
                job.StartedAtUtc = nowUtc;
                claimed.Add(job.Clone());
            }

            return claimed;
        }
    }
}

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
    JobSchedulerService scheduler,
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
