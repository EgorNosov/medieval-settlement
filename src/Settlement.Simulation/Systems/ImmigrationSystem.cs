using Settlement.Core.Randomness;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Population growth (stage 3): newcomers arrive at the main storehouse while there are free beds,
/// the average mood is good enough and there is enough food for everyone, now and until next year's harvest, at most once per
/// <c>immigration.intervalDays</c>. Beds for the children of the couples stay free.
/// Now and then a whole family comes (<see cref="NewcomerRules"/>).
/// </summary>
public sealed class ImmigrationSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var rules = w.Defs.NeedSettings.Immigration;
        if (rules.MaxPerArrival <= 0 || w.Day - w.LastArrivalDay < rules.IntervalDays) return;

        var room = NewcomerRules.Room(w); // the rest is for the children of those who live here
        if (room <= 0) return;

        var population = w.SettlerCount;
        var mood = population == 0 ? 1 : w.Settlers.Average(s => s.Mood);
        if (mood < rules.MinMood) return;

        var rng = new DeterministicRng(w.Seed ^ (0xD6E8FEB86659FD93UL * (ulong)(w.Day + 1)) ^ 0x5C111UL);
        var food = w.StockValueFor(w.Defs.NeedSettings.FoodNeed);
        // They also ask (those away with an embassy will be back at the table) whether the food lasts until next year's harvest with them at the table.
        bool Welcome(int n) => n <= room && food >= rules.MinFoodPerSettler * (population + w.AwayCount + n) && FoodOutlookRules.AllowsNewcomers(w, n + w.AwayCount);
        var family = NewcomerRules.FamilySize(w, new DeterministicRng(rng.NextULong()));
        while (family > 1 && !Welcome(family)) family--; // one with fewer children comes instead
        var count = family > 1 ? family : Math.Min(Math.Max(1, rules.MaxPerArrival + FameRules.Newcomers(w)), room); // fame goes ahead of the settlement
        while (count > 0 && !Welcome(count)) count--;
        if (count <= 0) return;

        // Arrive at the entrance of the storehouse nearest to the start (the heart of the settlement).
        var anchor = w.StoragesByDistance(w.Map.StartPosition).Select(x => w.AccessPoint(x.Building.Id)).FirstOrDefault(p => p is not null);
        if (anchor is not { } spot) return;

        var come = family > 1 ? NewcomerRules.AddFamily(w, spot, family, rng) : [.. Enumerable.Range(0, count).Select(_ => w.AddSettler(DiplomacyRules.MigrantRace(w), spot))];
        for (var i = 0; i < come.Count; i++)
        {
            var s = come[i];
            var place = spot + new Vec2(i * 0.8, 0);
            if (w.Nav.IsWalkable(place)) s.Position = s.PreviousPosition = place;
            if (!FamilyRules.IsChild(w, s)) SkillRules.MaybeSkilled(w, s, rng);
            c.Events.Publish(new SettlerSpawned(s));
            c.Events.Publish(new SettlerArrived(s));
            if (SkillRules.Best(w, s) is { } trade) c.Events.Publish(new SkilledNewcomer(s.Id, trade.Id));
        }
        if (family > 1) c.Events.Publish(new FamilyArrived([.. come.Select(s => s.Id)]));
        w.Stats.Arrived(count);
        w.LastArrivalDay = w.Day;
    }
}
