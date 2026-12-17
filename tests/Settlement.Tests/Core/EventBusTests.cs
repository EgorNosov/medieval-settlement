using Settlement.Core.Events;

namespace Settlement.Tests.Core;

public class EventBusTests
{
    private sealed record Ping(int N) : IDomainEvent;
    private sealed record Pong(int N) : IDomainEvent;

    [Fact]
    public void EventsAreHeldUntilFlush()
    {
        var bus = new EventBus();
        var got = new List<int>();
        bus.Subscribe<Ping>(p => got.Add(p.N));
        bus.Publish(new Ping(1));
        bus.Publish(new Ping(2));
        Assert.Empty(got);
        bus.Flush();
        Assert.Equal([1, 2], got);
        Assert.Equal(0, bus.PendingCount);
    }

    [Fact]
    public void EventsRaisedByHandlersAreDeliveredInSameFlush()
    {
        var bus = new EventBus();
        var got = new List<string>();
        bus.Subscribe<Ping>(p => { got.Add($"ping{p.N}"); bus.Publish(new Pong(p.N)); });
        bus.Subscribe<Pong>(p => got.Add($"pong{p.N}"));
        bus.Publish(new Ping(1));
        bus.Flush();
        Assert.Equal(["ping1", "pong1"], got);
    }

    [Fact]
    public void DisposedSubscriptionStopsDelivery()
    {
        var bus = new EventBus();
        var count = 0;
        var sub = bus.Subscribe<Ping>(_ => count++);
        bus.Publish(new Ping(1));
        bus.Flush();
        sub.Dispose();
        bus.Publish(new Ping(2));
        bus.Flush();
        Assert.Equal(1, count);
    }

    [Fact]
    public void EndlessCascadeIsDetected()
    {
        var bus = new EventBus();
        bus.Subscribe<Ping>(p => bus.Publish(new Ping(p.N + 1)));
        bus.Publish(new Ping(0));
        Assert.Throws<InvalidOperationException>(bus.Flush);
    }
}
