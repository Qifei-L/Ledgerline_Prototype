using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

namespace Ledgerline.Core.Events;

public interface IDomainEvent
{
    DateTime OccurredAtUtc { get; }
}

public sealed record EventEnvelope(
    string EventId,
    string EventType,
    string Domain,
    DateTime OccurredAtUtc,
    string PayloadJson);

public interface IEventBus
{
    Task PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default) where TEvent : IDomainEvent;
    IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler) where TEvent : IDomainEvent;
    IReadOnlyList<EventEnvelope> GetRecentEvents(string? eventType = null, string? domain = null, int limit = 50);
    (Guid SubscriberId, ChannelReader<EventEnvelope> Reader) SubscribeStream();
    void UnsubscribeStream(Guid subscriberId);
}

public sealed class InProcessEventBus : IEventBus
{
    private const int MaxRecent = 500;
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
    private readonly LinkedList<EventEnvelope> _recent = new();
    private readonly ConcurrentDictionary<Guid, Channel<EventEnvelope>> _streamSubscribers = new();
    private readonly Lock _gate = new();

    public IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler) where TEvent : IDomainEvent
    {
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list))
            {
                list = [];
                _handlers[typeof(TEvent)] = list;
            }
            list.Add(handler);
        }
        return new Unsubscriber(this, typeof(TEvent), handler);
    }

    public async Task PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default) where TEvent : IDomainEvent
    {
        var type = typeof(TEvent);
        var ns = type.Namespace ?? string.Empty;
        var domain = ns.Split('.').LastOrDefault()?.ToLowerInvariant() ?? "core";
        var envelope = new EventEnvelope(
            Guid.NewGuid().ToString("N"),
            type.Name,
            domain,
            evt.OccurredAtUtc == default ? DateTime.UtcNow : evt.OccurredAtUtc,
            JsonSerializer.Serialize(evt, type));

        Delegate[] snapshot;
        lock (_gate)
        {
            _recent.AddFirst(envelope);
            while (_recent.Count > MaxRecent)
                _recent.RemoveLast();
            snapshot = _handlers.TryGetValue(type, out var list) ? [.. list] : [];
        }

        foreach (var (_, ch) in _streamSubscribers)
            ch.Writer.TryWrite(envelope);

        foreach (var d in snapshot)
        {
            if (d is Func<TEvent, CancellationToken, Task> fn)
                await fn(evt, ct);
        }
    }

    public IReadOnlyList<EventEnvelope> GetRecentEvents(string? eventType = null, string? domain = null, int limit = 50)
    {
        var capped = Math.Clamp(limit, 1, 200);
        lock (_gate)
        {
            IEnumerable<EventEnvelope> q = _recent;
            if (!string.IsNullOrWhiteSpace(eventType))
                q = q.Where(e => string.Equals(e.EventType, eventType.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(domain))
                q = q.Where(e => string.Equals(e.Domain, domain.Trim(), StringComparison.OrdinalIgnoreCase));
            return q.Take(capped).ToList();
        }
    }

    public (Guid SubscriberId, ChannelReader<EventEnvelope> Reader) SubscribeStream()
    {
        var id = Guid.NewGuid();
        var ch = Channel.CreateBounded<EventEnvelope>(new BoundedChannelOptions(128)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _streamSubscribers[id] = ch;
        return (id, ch.Reader);
    }

    public void UnsubscribeStream(Guid subscriberId)
    {
        if (_streamSubscribers.TryRemove(subscriberId, out var ch))
            ch.Writer.TryComplete();
    }

    private void Remove(Type eventType, Delegate handler)
    {
        lock (_gate)
        {
            if (_handlers.TryGetValue(eventType, out var list))
                list.Remove(handler);
        }
    }

    private sealed class Unsubscriber(InProcessEventBus bus, Type type, Delegate handler) : IDisposable
    {
        public void Dispose() => bus.Remove(type, handler);
    }
}
