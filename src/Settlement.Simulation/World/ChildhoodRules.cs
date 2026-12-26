using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>What children between the cradle and work do, and who takes in orphans (realism stage С3). Pure functions of the state.</summary>
public static class ChildhoodRules
{
    public static ChildhoodSettings Settings(GameWorld w) => w.Defs.Population.Childhood;

    /// <summary>A child fit to be out of doors now: by day, in fair weather, in health, not mourning, no enemy about.</summary>
    public static bool MayBeOut(GameWorld w, Settler s, double gameSeconds)
    {
        var rules = Settings(w);
        return rules.Enabled && FamilyRules.IsChild(w, s) && !s.Nursed && s is { Disease: null, Wound: null, Grief: <= 0 } && w.EnemyCount == 0
            && !rules.IndoorWeather.Contains(w.Weather.Id)
            && w.DayPosition(gameSeconds) is var time && time >= rules.OutTime[0] && time <= rules.OutTime[1];
    }

    /// <summary>Old enough for small chores, and has rested since the last one.</summary>
    public static bool MayHelp(GameWorld w, Settler s, double now) => w.AgeOf(s) >= Settings(w).HelpAge && now >= s.NextChoreAt;

    /// <summary>Where the children of the neighbourhood play: by the home of the one among them that was here first.</summary>
    public static Vec2? PlayGround(GameWorld w, Settler s)
    {
        Vec2? Door(Settler x) => x.Home is { } h && w.IsComplete(h) ? w.AccessPoint(h) : null;
        if (Door(s) is not { } own) return FamilyRules.CarerOf(w, s)?.Position;
        var region = w.Nav.RegionOf(s.Position);
        foreach (var o in w.Settlers.Where(o => FamilyRules.IsChild(w, o) && !o.Nursed).OrderBy(o => o.Id.Value))
            if (Door(o) is { } door && door.DistanceTo(own) <= Settings(w).FriendsWithin && w.Nav.RegionOf(door) == region) return door;
        return own;
    }

    /// <summary>A child none of whose parents is alive. Those away with an embassy are.</summary>
    public static bool IsOrphan(GameWorld w, Settler s)
    {
        bool Alive(int? id) => id is { } x && (w.GetSettler(new SettlerId(x)) ?? w.GetAway(new SettlerId(x))) is not null;
        return FamilyRules.IsChild(w, s) && !Alive(s.Mother) && !Alive(s.Father);
    }

    public static bool HasGuardian(GameWorld w, Settler s) =>
        s.Guardian is { } id && (w.GetSettler(new SettlerId(id)) ?? w.GetAway(new SettlerId(id))) is not null;

    /// <summary>
    /// Who takes an orphan in: a grown-up of its kin, or a couple of the settlement, with a bed to spare (the child's own
    /// counts if it lives there). Kin first, then those of the same house, then the nearest.
    /// </summary>
    public static Settler? GuardianFor(GameWorld w, Settler child)
    {
        var most = FamilyRules.Settings(w).MaxChildren;
        var at = child.Home is { } h && w.GetBuilding(h) is { } house ? house.Position : child.Position;
        return w.Settlers.Where(s => !FamilyRules.IsChild(w, s) && s.Embassy is null && s.Home is { } home && w.IsComplete(home)
                && (FamilyRules.AreKin(s, child) || DealRules.HomeTogether(w, s))
                && (home == child.Home || w.BedsOf(home) > w.GetState(home)!.Residents.Count)
                && FamilyRules.ChildrenOf(w, s).Concat(WardsOf(w, s)).Count(x => FamilyRules.IsChild(w, x)) < most)
            .OrderBy(s => FamilyRules.AreKin(s, child) ? 0 : 1).ThenBy(s => s.Home == child.Home ? 0 : 1)
            .ThenBy(s => w.GetBuilding(s.Home!.Value)!.Position.DistanceTo(at)).ThenBy(s => s.Id.Value).FirstOrDefault();
    }

    /// <summary>Orphans this one, or its wife or husband, took in.</summary>
    public static IEnumerable<Settler> WardsOf(GameWorld w, Settler s) =>
        w.Settlers.Where(x => x.Guardian is { } id && (id == s.Id.Value || id == s.Spouse));

    /// <summary>The shelter somebody hides in or runs to.</summary>
    public static BuildingId? ShelterOf(Settler s) => s.Plan.Skip(s.StepIndex).FirstOrDefault(p => p.Kind == StepKind.Hide)?.Building;

    /// <summary>What the living parents of a newly wed can give now: the first of the listed goods that is in store and of use.</summary>
    public static string? BlessingFor(GameWorld w, Settler s)
    {
        if (!new[] { s.Mother, s.Father, s.Guardian }.OfType<int>().Any(id => w.GetSettler(new SettlerId(id)) is not null)) return null;
        foreach (var gift in FamilyRules.Settings(w).Blessing)
        {
            if (!w.Storages().Any(x => x.Storage.Available(gift) > 0)) continue;
            if (gift == w.Defs.Population.ToolResource ? !s.HasTools : w.Defs.Resource(gift).Needs.Any(n => s.Needs[w.Defs.NeedIndex(n.Key)] < 0.9)) return gift;
        }
        return null;
    }
}
