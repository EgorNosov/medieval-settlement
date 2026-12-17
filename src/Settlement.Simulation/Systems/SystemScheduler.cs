using Settlement.Core.Events;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>Data every system receives for one tick.</summary>
public sealed record SimContext(GameWorld World, EventBus Events, long Tick, double Dt);

public interface ISimulationSystem
{
    /// <summary>Run every N ticks (1 = every tick). Spreads cheap bookkeeping over time.</summary>
    int Interval { get; }
    void Tick(SimContext context);
}

/// <summary>Runs systems in a fixed, documented order. Order matters for determinism.</summary>
public sealed class SystemScheduler(IReadOnlyList<ISimulationSystem> systems)
{
    public IReadOnlyList<ISimulationSystem> Systems { get; } = systems;

    public void Tick(SimContext context)
    {
        foreach (var system in Systems)
            if (context.Tick % system.Interval == 0)
                system.Tick(context);
    }
}
