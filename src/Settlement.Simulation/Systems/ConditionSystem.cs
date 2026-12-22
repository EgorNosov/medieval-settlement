using Settlement.Simulation.Buildings;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Buildings age (redesign stage R9): every finished building gains wear — 1 / wearDays a day, times
/// the season's wear and the building's own rate (± wearSpread; condition.json, buildings.json, climate.json). A building worn out
/// completely decays: it loses decayPerDay of its hit points a day while not burning, so a
/// neglected building becomes damaged and at 0 hit points is destroyed ("decay"). Time is the
/// tick's: nothing happens on pause, everything faster on speed-up.
/// Storms and blizzards (stage R10c) take hit points too: the weather's buildingDamage a day, times
/// the building's stormFactor, 1 + stormWearFactor × its wear and how hard this day's storm hits it.
/// A worn building a storm finishes off leaves a ruin ("storm").
/// It also opens repair sites (stage R9c) on buildings that call for one
/// (<see cref="BuildingConditionRules.CallsForRepair"/>); builders do the rest.
/// </summary>
public sealed class ConditionSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var settings = w.Defs.Condition;
        var days = c.Dt * Interval / w.Defs.Calendar.SecondsPerDay;
        var season = w.Season.Wear;
        var storm = w.StormDamagePerDay;
        var destroyed = new List<(Building Building, string Cause)>();
        foreach (var b in w.Buildings)
        {
            var state = w.GetState(b.Id)!;
            if (!state.IsComplete) continue;
            var def = w.Defs.Building(b.DefId);
            var wearDays = w.Defs.WearDaysOf(def);
            if (wearDays > 0)
            {
                var rate = BuildingConditionRules.WearRate(w.Seed, b.Id, settings);
                state.Wear = Math.Min(1, state.Wear + days * season * rate / wearDays);
                if (state.Wear >= 1 && !state.Burning && settings.DecayPerDay > 0
                    && w.DamageBuilding(b.Id, settings.DecayPerDay * def.Hp * days))
                {
                    destroyed.Add((b, BuildingDestroyed.Decay));
                    continue;
                }
            }
            if (storm > 0 && def.StormFactor > 0
                && w.DamageBuilding(b.Id, storm * days * def.Hp * BuildingConditionRules.StormExposure(w.Seed, w.Day, b.Id, def, state, settings)))
            {
                destroyed.Add((b, BuildingDestroyed.Storm));
                continue;
            }
            if (BuildingConditionRules.CallsForRepair(def, state, settings))
            {
                w.StartRepair(b.Id);
                c.Events.Publish(new RepairStarted(b.Id));
            }
        }
        foreach (var (b, cause) in destroyed)
        {
            var ruin = w.DestroyBuilding(b.Id, cause);
            c.Events.Publish(new BuildingDestroyed(b.Id, b.DefId, cause));
            c.Events.Publish(new BuildingRemoved(b.Id));
            if (ruin is not null) c.Events.Publish(new RuinAppeared(b.Id));
        }
    }
}
