using Settlement.Core.Randomness;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Population growth (stage 3): newcomers arrive at the main storehouse while there are free beds,
/// the average mood is good enough and there is enough food for everyone, now and until next year's harvest, at most once per
/// <c>immigration.intervalDays</c>. Beds for the children of the couples stay free.
/// </summary>
public sealed class ImmigrationSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var rules = w.Defs.NeedSettings.Immigration;
        if (rules.MaxPerArrival <= 0 || w.Day - w.LastArrivalDay < rules.IntervalDays) return;

        var freeBeds = 0;
        foreach (var b in w.Buildings)
        {
            var beds = w.BedsOf(b.Id);
            if (beds > 0 && w.IsComplete(b.Id)) freeBeds += beds - w.GetState(b.Id)!.Residents.Count;
        }
        freeBeds -= FamilyRules.BedsKept(w); // room for the children of those who live here
        if (freeBeds <= 0) return;

        var population = w.SettlerCount;
        var mood = population == 0 ? 1 : w.Settlers.Average(s => s.Mood);
        if (mood < rules.MinMood) return;

        var count = Math.Min(Math.Max(1, rules.MaxPerArrival + FameRules.Newcomers(w)), freeBeds); // fame goes ahead of the settlement
        var food = w.StockValueFor(w.Defs.NeedSettings.FoodNeed);
        while (count > 0 && food < rules.MinFoodPerSettler * (population + w.AwayCount + count)) count--;
        // They also ask (those away with an embassy will be back at the table) whether the food lasts until next year's harvest with them at the table.
        while (count > 0 && !FoodOutlookRules.AllowsNewcomers(w, count + w.AwayCount)) count--;
        if (count <= 0) return;

        // Arrive at the entrance of the storehouse nearest to the start (the heart of the settlement).
        var anchor = w.StoragesByDistance(w.Map.StartPosition).Select(x => w.AccessPoint(x.Building.Id)).FirstOrDefault(p => p is not null);
        if (anchor is not { } spot) return;

        var rng = new DeterministicRng(w.Seed ^ (0xD6E8FEB86659FD93UL * (ulong)(w.Day + 1)) ^ 0x5C111UL);
        for (var i = 0; i < count; i++)
        {
            var s = w.AddSettler(DiplomacyRules.MigrantRace(w), spot + new Vec2(i * 0.8, 0));
            if (!w.Nav.IsWalkable(s.Position)) s.Position = s.PreviousPosition = spot;
            SkillRules.MaybeSkilled(w, s, rng);
            c.Events.Publish(new SettlerSpawned(s));
            c.Events.Publish(new SettlerArrived(s));
            if (SkillRules.Best(w, s) is { } trade) c.Events.Publish(new SkilledNewcomer(s.Id, trade.Id));
        }
        w.Stats.Arrived(count);
        w.LastArrivalDay = w.Day;
    }
}
