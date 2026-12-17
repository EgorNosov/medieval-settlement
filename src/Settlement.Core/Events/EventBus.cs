namespace Settlement.Core.Events;

/// <summary>Marker for domain events raised by the simulation.</summary>
public interface IDomainEvent;

/// <summary>
/// Queued publish/subscribe bus. Events published during a simulation step are held
/// until <see cref="Flush"/>, so subscribers never observe a half-applied step.
/// Delivery order equals publish order.
/// </summary>
public sealed class EventBus
{
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();
    private readonly Queue<IDomainEvent> _pending = new();

    public int PendingCount => _pending.Count;

    public void Publish(IDomainEvent e) => _pending.Enqueue(e);

    public IDisposable Subscribe<T>(Action<T> handler) where T : IDomainEvent
    {
        if (!_handlers.TryGetValue(typeof(T), out var list))
            _handlers[typeof(T)] = list = [];
        list.Add(handler);
        return new Subscription(() => list.Remove(handler));
    }

    /// <summary>Delivers all pending events, including ones raised by handlers during delivery.</summary>
    public void Flush()
    {
        // Guard against handlers that keep publishing forever.
        var budget = 100_000;
        while (_pending.Count > 0)
        {
            if (--budget < 0) throw new InvalidOperationException("Event cascade did not settle.");
            var e = _pending.Dequeue();
            if (!_handlers.TryGetValue(e.GetType(), out var list)) continue;
            foreach (var h in list.ToArray()) h.DynamicInvoke(e);
        }
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose()
        {
            _dispose?.Invoke();
            _dispose = null;
        }
    }
}
