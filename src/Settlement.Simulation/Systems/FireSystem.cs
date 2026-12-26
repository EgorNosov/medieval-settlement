using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Fires grow, burn hit points away and jump to flammable buildings nearby; rain damps them and
/// firefighters (see <see cref="SettlerSystem"/>) put them out. A building at 0 hit points is
/// destroyed with everything in it. Lost hit points are not regained here: builders repair the
/// building (stage R9c, <see cref="ConditionSystem"/>). Wind (stage R10c) makes a fire jump more often,
/// further downwind and less far upwind; wet buildings (stage R10f) burn slower and catch less often.
/// </summary>
public sealed class FireSystem : ISimulationSystem
{
    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var fire = w.Defs.Threats.Fire;
        var dt = c.Dt * Interval;
        var damp = w.FireDamp;
        var windVector = w.Climate.WindVector;
        var spread = fire.SpreadChancePerSecond * w.FireSpreadFactor;
        var rng = new DeterministicRng(w.Seed ^ (0xBF58476D1CE4E5B9UL * (ulong)(c.Tick + 1)) ^ 0xF12EUL);
        var destroyed = new List<Building>();

        foreach (var b in w.Buildings.ToList())
        {
            var state = w.GetState(b.Id)!;
            var def = w.Defs.Building(b.DefId);
            // Lost hit points come back only by repair (builders, stage R9c: ConditionSystem opens the site).
            if (!state.Burning) continue;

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

            if (rng.NextDouble() < spread * state.Fire * dt)
            {
                var near = w.Buildings
                    .Where(o => o.Id != b.Id && w.DistanceToBuilding(o, b.Position)
                        <= fire.SpreadRadius * (1 + fire.WindReach * Downwind(b, o, windVector)) + Math.Max(b.Footprint.Width, b.Footprint.Depth) / 2)
                    .Where(o => w.Defs.Building(o.DefId).Flammable && !w.GetState(o.Id)!.Burning)
                    .OrderBy(o => o.Id.Value)
                    .ToList();
                if (near.Count > 0)
                {
                    var target = Pick(near, o => 1 + fire.WindBias * Downwind(b, o, windVector), rng);
                    if (w.Ignite(target.Id)) c.Events.Publish(new FireStarted(target.Id));
                }
            }
        }

        foreach (var b in destroyed)
        {
            // The eldest of those who lived there.
            if (w.GetState(b.Id)!.Residents.Select(w.GetSettler).OfType<Population.Settler>().Where(s => !FamilyRules.IsChild(w, s)).OrderBy(s => s.Born).ThenBy(s => s.Id.Value).FirstOrDefault() is { } eldest)
                SkillRules.Did(w, eldest, "burnt");
            var ruin = w.DestroyBuilding(b.Id, BuildingDestroyed.Fire);
            c.Events.Publish(new BuildingDestroyed(b.Id, b.DefId, BuildingDestroyed.Fire));
            c.Events.Publish(new BuildingRemoved(b.Id));
            if (ruin is not null) c.Events.Publish(new RuinAppeared(b.Id));
        }
    }

    /// <summary>Where a building lies in the wind blowing over the fire: −wind (straight upwind) .. +wind (straight downwind).</summary>
    internal static double Downwind(Building from, Building to, Vec2 wind)
    {
        var d = to.Position - from.Position;
        var length = d.Length;
        return length < 1e-9 ? 0 : Math.Clamp((d.X * wind.X + d.Y * wind.Y) / length, -1, 1);
    }

    private static Building Pick(List<Building> from, Func<Building, double> weight, DeterministicRng rng)
    {
        var total = from.Sum(weight);
        var roll = rng.NextDouble() * total;
        foreach (var b in from)
        {
            roll -= weight(b);
            if (roll < 0) return b;
        }
        return from[^1];
    }
}
