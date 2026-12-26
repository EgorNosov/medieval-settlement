using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Gives homeless settlers a bed in the nearest finished house with room, and lets couples live under one
/// roof: they move to where there is room for both, or change beds with a neighbour.
/// </summary>
public sealed class HousingSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        foreach (var s in w.Settlers)
        {
            if (s.Home is not null) continue;
            if (FamilyRules.IsChild(w, s) && FamilyRules.ParentOf(w, s) is { Home: { } theirs } && w.IsComplete(theirs) && Bring(w, s, theirs)) continue;
            var house = w.Buildings
                .Where(b => Free(w, b.Id) > 0)
                .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value)
                .FirstOrDefault();
            if (house is null) break; // no free beds anywhere
            Move(w, s, house.Id);
        }
        foreach (var s in w.Settlers)
            if (s.Spouse is { } id && s.Id.Value < id && w.GetSettler(new SettlerId(id)) is { } other) Join(w, s, other);
        foreach (var s in w.Settlers) // children live with their parents (С3)
            if (s.Home is { } own && FamilyRules.IsChild(w, s) && (s.Nursed || Awake(s)) && FamilyRules.ParentOf(w, s) is { Home: { } theirs } && theirs != own && w.IsComplete(theirs))
                Bring(w, s, theirs);
    }

    /// <summary>A child moves in with its parent; in a full house somebody who has no family there moves to a free bed elsewhere.</summary>
    private static bool Bring(GameWorld w, Settler child, BuildingId house)
    {
        if (Free(w, house) <= 0)
        {
            var lodger = w.GetState(house)!.Residents.OrderBy(id => id.Value).Select(w.GetSettler).OfType<Settler>().FirstOrDefault(x => Awake(x) && !HasFamilyThere(w, x));
            var room = child.Home is { } old ? w.GetBuilding(old)
                : lodger is null ? null : w.Buildings.Where(b => b.Id != house && Free(w, b.Id) > 0).OrderBy(b => b.Position.DistanceTo(lodger.Position)).ThenBy(b => b.Id.Value).FirstOrDefault();
            if (lodger is null || room is null) return false;
            Move(w, lodger, room.Id);
        }
        Move(w, child, house);
        return true;
    }

    private static bool HasFamilyThere(GameWorld w, Settler x) => DealRules.HomeTogether(w, x)
        || w.GetState(x.Home!.Value)!.Residents.Any(id => id != x.Id && w.GetSettler(id) is { } o && FamilyRules.AreKin(o, x));

    private static int Free(GameWorld w, BuildingId id) =>
        w.BedsOf(id) > 0 && w.IsComplete(id) ? w.BedsOf(id) - w.GetState(id)!.Residents.Count : 0;

    private static void Move(GameWorld w, Settler s, BuildingId house)
    {
        if (s.Home is { } old) w.GetState(old)?.Residents.Remove(s.Id);
        s.Home = house;
        w.GetState(house)!.Residents.Add(s.Id);
    }

    private static void Join(GameWorld w, Settler a, Settler b)
    {
        if (a.Home is not { } one || b.Home is not { } two || one == two || !Awake(a) || !Awake(b)) return;
        if (Free(w, two) > 0) { Move(w, a, two); return; }
        if (Free(w, one) > 0) { Move(w, b, one); return; }
        if (w.Buildings.Where(x => Free(w, x.Id) >= 2).OrderBy(x => x.Position.DistanceTo(a.Position)).ThenBy(x => x.Id.Value).FirstOrDefault() is { } empty)
        {
            Move(w, a, empty.Id);
            Move(w, b, empty.Id);
            return;
        }
        // Full houses: a neighbour who does not live there with a spouse of their own takes the other bed.
        foreach (var (stay, come) in new[] { (b, a), (a, b) })
        {
            var (house, left) = (stay.Home!.Value, come.Home!.Value);
            var neighbour = w.GetState(house)!.Residents.Where(id => id != stay.Id).OrderBy(id => id.Value).Select(w.GetSettler).OfType<Settler>()
                .FirstOrDefault(x => Awake(x) && !HasFamilyThere(w, x));
            if (neighbour is null) continue;
            Move(w, neighbour, left);
            Move(w, come, house);
            return;
        }
    }

    /// <summary>Nobody is turned out of bed: whoever rests or hides at home moves later.</summary>
    private static bool Awake(Settler s) => !s.Hiding && s.Activity is not (SettlerActivity.Resting or SettlerActivity.LyingIn or SettlerActivity.Fading or SettlerActivity.GoingHome);
}
