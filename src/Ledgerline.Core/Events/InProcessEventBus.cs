namespace Ledgerline.Core.Events;

public interface IDomainEvent
{
    DateTime OccurredAtUtc { get; }
}

public interface IEventBus
{
    Task PublishAsync<TEvent>(TEvent evt, CancellationToken ct = default) where TEvent : IDomainEvent;
    IDisposable Subscribe<TEvent>(Func<TEvent, CancellationToken, Task> handler) where TEvent : IDomainEvent;
}

public sealed class InProcessEventBus : IEventBus
{
    private readonly Dictionary<Type, List<Delegate>> _handlers = [];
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
        Delegate[] snapshot;
        lock (_gate)
        {
            snapshot = _handlers.TryGetValue(typeof(TEvent), out var list) ? [.. list] : [];
        }
        foreach (var d in snapshot)
        {
            if (d is Func<TEvent, CancellationToken, Task> fn)
                await fn(evt, ct);
        }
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
