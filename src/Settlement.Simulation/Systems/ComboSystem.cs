using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Keeps the building combinations (stage R5) in step with the buildings: every tick it checks a
/// fingerprint of the buildings and recomputes the pairs only when something changed — built,
/// demolished, moved, damaged, repaired, set on fire. Runs before the systems that use the bonuses,
/// so a change made by a command at the start of a tick counts in that same tick.
/// </summary>
public sealed class ComboSystem : ISimulationSystem
{
    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var (started, stopped) = ComboRules.Refresh(c.World);
        foreach (var combo in stopped) c.Events.Publish(new ComboDeactivated(combo));
        foreach (var combo in started) c.Events.Publish(new ComboActivated(combo));
    }
}
