using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Food in the stores goes bad (stage С1): a share of it per day, by the goods, the season and the
/// store. What is less than a whole unit is kept with the stockpile, so nothing is lost to rounding.
/// Goods on the road and inside workshops are gone too soon to count.
/// </summary>
public sealed class SpoilageSystem : ISimulationSystem
{
    public int Interval => 50;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (w.Creative is { Enabled: true, InfiniteResources: true }) return;
        var days = c.Dt * Interval / w.Defs.Calendar.SecondsPerDay;
        foreach (var (building, storage) in w.Storages())
        {
            var place = w.Defs.Building(building.DefId).SpoilFactor;
            foreach (var r in w.Defs.Resources)
                if (r.SpoilPerDay > 0 && storage.Spoil(r.Id, SpoilRules.PerDay(w, r.Id, place) * days) is > 0 and var lost)
                    w.Stats.Spoiled(r.Id, lost);
        }
    }
}
