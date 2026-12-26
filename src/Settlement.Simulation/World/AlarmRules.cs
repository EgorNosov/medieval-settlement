using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>Who takes fright at whom: bells, and beasts that shun company (ideas after С2). Pure functions of the state.</summary>
public static class AlarmRules
{
    /// <summary>Nobody goes out again until the enemy is this much farther than what drove them in.</summary>
    public const double AllClear = 1.2;

    /// <summary>A thief sneaks by unnoticed by ordinary people.</summary>
    public static bool Frightens(GameWorld w, Enemy e) => w.Defs.Enemy(e.DefId).Behavior != EnemyBehavior.Thief;

    /// <summary>The bell tolls: a finished one with an enemy in sight.</summary>
    /// <param name="factor">How much farther than usual the enemy may be.</param>
    public static bool Tolls(GameWorld w, BuildingId id, double factor = 1)
    {
        if (w.EnemyCount == 0 || w.GetBuilding(id) is not { } b || w.Defs.Building(b.DefId).Alarm is not { } alarm || !w.IsComplete(id)) return false;
        var notice = w.InSight(alarm.Notice) * factor;
        return w.Enemies.Any(e => Frightens(w, e) && e.Position.DistanceTo(b.Position) <= notice);
    }

    /// <summary>Bells tolling now, in the order of the buildings.</summary>
    public static List<Building> Tolling(GameWorld w, double factor = 1) =>
        w.EnemyCount == 0 ? [] : [.. w.Buildings.Where(b => w.Defs.Building(b.DefId).Alarm is not null && Tolls(w, b.Id, factor))];

    public static bool Hears(GameWorld w, IReadOnlyList<Building> bells, Vec2 at)
    {
        foreach (var b in bells)
            if (b.Position.DistanceTo(at) <= w.Defs.Building(b.DefId).Alarm!.Hearing) return true;
        return false;
    }

    /// <summary>Other people out of doors in the company of this one.</summary>
    public static int Companions(GameWorld w, Settler s)
    {
        var radius = w.Defs.Threats.Company.Radius;
        var n = 0;
        foreach (var o in w.Settlers)
            if (o != s && !o.Sheltered && o.Position.DistanceTo(s.Position) <= radius) n++;
        return n;
    }

    /// <summary>Whom a predator goes for of those it can reach: the nearest, the lonely ones first; nobody in a large company. A child only when there is no grown-up to go for (С3).</summary>
    public static Settler? Prey(GameWorld w, IEnumerable<Settler> reachable, Vec2 from)
    {
        var all = reachable.ToList();
        var grown = all.Where(s => !FamilyRules.IsChild(w, s)).ToList();
        return Nearest(w, grown.Count > 0 ? grown : all, from);
    }

    private static Settler? Nearest(GameWorld w, IEnumerable<Settler> reachable, Vec2 from)
    {
        var rules = w.Defs.Threats.Company;
        Settler? best = null;
        var least = double.MaxValue;
        foreach (var s in reachable.OrderBy(s => s.Position.DistanceTo(from)).ThenBy(s => s.Id.Value))
        {
            var distance = s.Position.DistanceTo(from);
            if (distance >= least) break; // company only makes it look farther
            var others = Companions(w, s);
            if (rules.Safe > 0 && others + 1 >= rules.Safe) continue;
            var seems = distance * (1 + rules.Shy * others);
            if (seems < least) (best, least) = (s, seems);
        }
        return best;
    }

    /// <summary>The season when beasts come out of the forest: people go to the wild together.</summary>
    public static bool BeastSeason(GameWorld w) => w.ThreatsEnabled && w.Defs.Threats.Events.Any(e =>
        e.Kind == ThreatKind.Raid && e.Enemy is { } enemy && w.Defs.Enemy(enemy).Behavior == EnemyBehavior.Predator
        && e.Seasons.Count > 0 && e.Seasons.Contains(w.Season.Id));
}
