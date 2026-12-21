using Settlement.Core.Randomness;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Threats;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Fires grow, burn hit points away and jump to flammable buildings nearby; rain damps them and
/// firefighters (see <see cref="SettlerSystem"/>) put them out. A building at 0 hit points is
/// destroyed with everything in it. Damaged buildings that are not burning and have no enemies
/// near slowly recover hit points (simplified repair, no materials).
/// </summary>
public sealed class FireSystem : ISimulationSystem
{
    /// <summary>No repair while an enemy is this close.</summary>
    private const double RepairSafeRadius = 30;

    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var fire = w.Defs.Threats.Fire;
        var dt = c.Dt * Interval;
        var damp = w.Weather.FireDamp;
        var rng = new DeterministicRng(w.Seed ^ (0xBF58476D1CE4E5B9UL * (ulong)(c.Tick + 1)) ^ 0xF12EUL);
        var destroyed = new List<Building>();

        foreach (var b in w.Buildings.ToList())
        {
            var state = w.GetState(b.Id)!;
            var def = w.Defs.Building(b.DefId);
            if (!state.Burning)
            {
                // TEMP: free repair, a share of the hit points per day while safe; builders take it
                // over in stage R9c (docs/STATUS.md). A building worn out completely decays instead.
                if (state.Hp < def.Hp && state.Wear < 1 && !w.Enemies.Any(e => e.Position.DistanceTo(b.Position) < RepairSafeRadius))
                    state.Hp = Math.Min(def.Hp, state.Hp + w.Defs.Threats.RepairPerDay * def.Hp * dt / w.Defs.Calendar.SecondsPerDay);
                continue;
            }

            state.Fire = Math.Min(1, state.Fire + (fire.GrowthPerSecond - damp) * dt);
            // Soot stays after the fire (stage R9): the strongest fire seen since the last repair.
            state.Scorch = Math.Max(state.Scorch, Math.Clamp(state.Fire, 0, 1));
            if (state.Fire <= 0)
            {
                state.Fire = 0;
                c.Events.Publish(new FireOut(b.Id));
                continue;
            }
            if (w.DamageBuilding(b.Id, fire.DamagePerSecond * state.Fire * dt)) { destroyed.Add(b); continue; }

            if (rng.NextDouble() < fire.SpreadChancePerSecond * state.Fire * dt)
            {
                var near = w.Buildings
                    .Where(o => o.Id != b.Id && w.DistanceToBuilding(o, b.Position) <= fire.SpreadRadius + Math.Max(b.Footprint.Width, b.Footprint.Depth) / 2)
                    .Where(o => w.Defs.Building(o.DefId).Flammable && !w.GetState(o.Id)!.Burning)
                    .OrderBy(o => o.Id.Value)
                    .ToList();
                if (near.Count > 0)
                {
                    var target = near[rng.NextInt(0, near.Count)];
                    if (w.Ignite(target.Id)) c.Events.Publish(new FireStarted(target.Id));
                }
            }
        }

        foreach (var b in destroyed)
        {
            w.DestroyBuilding(b.Id);
            c.Events.Publish(new BuildingDestroyed(b.Id, b.DefId, BuildingDestroyed.Fire));
            c.Events.Publish(new BuildingRemoved(b.Id));
        }
    }
}
