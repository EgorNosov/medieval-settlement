using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Random and contextual events (threats.json). Once a day: with <c>dailyChance</c> one event is
/// drawn, weighted, among those whose conditions hold (day, cooldown, season, weather, population,
/// something to hit). After any event come <c>minDaysBetween</c> quiet days. The draw depends only
/// on the seed and the day.
/// </summary>
public sealed class EventSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (w.ForcedEvents.Count > 0)
        {
            var forced = new DeterministicRng(w.Seed ^ (0x94D049BB133111EBUL * (ulong)(c.Tick + 1)) ^ 0xF0CEUL);
            foreach (var id in w.ForcedEvents.ToList())
                if (!Trigger(c, w.Defs.Threats.Events.First(e => e.Id == id), forced))
                    c.Events.Publish(new ThreatImpossible(id));
            w.ForcedEvents.Clear();
        }
        if (w.LastEventRollDay == w.Day) return;
        w.LastEventRollDay = w.Day;
        if (!w.ThreatsEnabled || w.Day == 0) return;
        var threats = w.Defs.Threats;
        if (w.Day - w.LastThreatDay <= threats.MinDaysBetween) return;

        var rng = new DeterministicRng(w.Seed ^ (0xD1B54A32D192ED03UL * (ulong)(w.Day + 1)) ^ 0xE7E47UL);
        if (rng.NextDouble() >= threats.DailyChance) return;
        var options = threats.Events.Where(e => CanHappen(w, e)).ToList();
        if (options.Count == 0) return;
        var roll = rng.NextDouble() * options.Sum(e => e.Weight);
        var chosen = options[^1];
        foreach (var e in options)
        {
            roll -= e.Weight;
            if (roll < 0) { chosen = e; break; }
        }
        Trigger(c, chosen, rng);
    }

    /// <summary>Whether the event's conditions hold today (cooldown included).</summary>
    public static bool CanHappen(GameWorld w, EventDef e)
    {
        if (w.Day < e.MinDay || w.SettlerCount < e.MinPopulation) return false;
        if (w.EventLastDay.TryGetValue(e.Id, out var last) && w.Day - last < e.CooldownDays) return false;
        if (e.Seasons.Count > 0 && !e.Seasons.Contains(w.Season.Id)) return false;
        if (e.Weather.Count > 0 && !e.Weather.Contains(w.Weather.Id)) return false;
        return e.Kind switch
        {
            ThreatKind.Raid => w.Buildings.Any() && w.EdgeEntry(Heart(w)) is not null,
            ThreatKind.Disease => w.Settlers.Any(s => s.Disease is null),
            ThreatKind.Fire => FireTargets(w).Any(),
            ThreatKind.Hail => GrowingFields(w).Any(),
            ThreatKind.Migrants => FreeBeds(w) > 0 && w.EdgeEntry(Heart(w)) is not null,
            _ => false,
        };
    }

    /// <summary>Makes the event happen now. Returns false if nothing could be done.</summary>
    internal static bool Trigger(SimContext c, EventDef e, DeterministicRng rng)
    {
        var w = c.World;
        var done = e.Kind switch
        {
            ThreatKind.Raid => SpawnRaid(c, e),
            ThreatKind.Disease => Infect(c, e, rng),
            ThreatKind.Fire => Lightning(c, rng),
            ThreatKind.Hail => Hail(w, e),
            ThreatKind.Migrants => Migrants(c, e),
            _ => false,
        };
        if (!done) return false;
        w.EventLastDay[e.Id] = w.Day;
        w.LastThreatDay = w.Day;
        w.Log(e.Id, e.Message);
        c.Events.Publish(new ThreatStarted(e.Id, e.Message));
        return true;
    }

    /// <summary>Where raiders head and migrants arrive: the storehouse nearest to the start.</summary>
    private static Vec2 Heart(GameWorld w) =>
        w.StoragesByDistance(w.Map.StartPosition).Select(x => w.AccessPoint(x.Building.Id)).FirstOrDefault(p => p is not null)
        ?? w.Map.StartPosition;

    private static IEnumerable<World.BuildingState> GrowingFields(GameWorld w) =>
        w.Buildings.Select(b => w.GetState(b.Id)!).Where(s => s.Field is { Stage: FieldStage.Growing });

    private static IEnumerable<Buildings.Building> FireTargets(GameWorld w) =>
        w.Buildings.Where(b => w.Defs.Building(b.DefId) is { Flammable: true, Walkable: false, Wall: false } && !w.GetState(b.Id)!.Burning);

    private static int FreeBeds(GameWorld w) =>
        w.Buildings.Where(b => w.IsComplete(b.Id)).Sum(b => Math.Max(0, w.BedsOf(b.Id) - w.GetState(b.Id)!.Residents.Count));

    private static bool SpawnRaid(SimContext c, EventDef e)
    {
        var w = c.World;
        if (w.EdgeEntry(Heart(w)) is not { } entry) return false;
        var count = e.Count + (e.CountPerSettlers > 0 ? w.SettlerCount / e.CountPerSettlers : 0);
        var raid = new Raid(w.NextRaidId++, e.Id, e.Enemy!, entry, c.Tick * c.Dt);
        w.Raids.Add(raid);
        for (var i = 0; i < count; i++)
        {
            // A small cluster around the entry; overlapping is fine.
            var angle = i * 2.4;
            var p = entry + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (1 + i * 0.4);
            if (!w.Map.InWorldBounds(p) || !w.EnemyNav.IsWalkable(p)) p = entry;
            var enemy = w.AddEnemy(e.Enemy!, raid.Id, p);
            raid.Members.Add(enemy.Id);
            c.Events.Publish(new EnemySpawned(enemy));
        }
        raid.InitialCount = count;
        c.Events.Publish(new RaidArrived(raid.Id, e.Id, e.Enemy!, count));
        return true;
    }

    private static bool Infect(SimContext c, EventDef e, DeterministicRng rng)
    {
        var w = c.World;
        var disease = w.Defs.Disease(e.Disease!);
        var healthy = w.Settlers.Where(s => s.Disease is null && s.ImmuneUntilDay <= w.Day).ToList();
        var infected = 0;
        while (infected < e.Count && healthy.Count > 0)
        {
            var s = healthy[rng.NextInt(0, healthy.Count)];
            healthy.Remove(s);
            s.Disease = disease.Id;
            s.DiseaseLeft = disease.DurationDays;
            c.Events.Publish(new SettlerFellSick(s.Id, disease.Id));
            infected++;
        }
        return infected > 0;
    }

    private static bool Lightning(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var targets = FireTargets(w).ToList();
        if (targets.Count == 0) return false;
        var b = targets[rng.NextInt(0, targets.Count)];
        if (!w.Ignite(b.Id)) return false;
        c.Events.Publish(new FireStarted(b.Id));
        return true;
    }

    private static bool Hail(GameWorld w, EventDef e)
    {
        var hit = false;
        foreach (var state in GrowingFields(w).ToList())
        {
            state.Field!.Health = Math.Max(0, state.Field.Health - e.Amount);
            hit = true;
        }
        return hit;
    }

    private static bool Migrants(SimContext c, EventDef e)
    {
        var w = c.World;
        if (FreeBeds(w) <= 0 || w.EdgeEntry(Heart(w)) is not { } entry) return false;
        var race = w.Settlers.FirstOrDefault()?.RaceId ?? w.Defs.Start.Race;
        for (var i = 0; i < e.Count; i++)
        {
            var s = w.AddSettler(race, entry);
            c.Events.Publish(new SettlerSpawned(s));
            c.Events.Publish(new SettlerArrived(s));
        }
        w.Stats.Arrived(e.Count);
        return true;
    }
}
