using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Climate;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Snow and ice underfoot (stage R10c). The climate's snow cover and ice decide the walking costs
/// in a few steps (climate.json "ground"), so paths change a few times a winter, not every tick:
/// deep snow slows everyone off the roads, and still water can be crossed while its ice holds.
/// When the ice breaks up, soldiers, enemies, parties and caravans still on it are put on the nearest
/// shore, and whoever's way led over it looks for another; settlers walk out by themselves.
/// </summary>
public sealed class GroundCoverSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var climate = w.Climate;
        var ground = w.Defs.Climate.Ground;
        var dayFraction = c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay - w.Day;
        var snow = StageOf(climate.SnowAt(dayFraction), ground);
        var ice = IceAfter(climate.IceState, climate.IceAt(dayFraction), ground);
        if (snow == climate.SnowStage && ice == climate.IceState) return;
        var broke = climate.IceState != IceState.None && ice == IceState.None;
        climate.SnowStage = snow;
        climate.IceState = ice;
        w.RefreshCover();
        if (broke) Ashore(w);
    }

    public static int StageOf(double snow, GroundCoverSettings ground) => ground.SnowStages.Count(x => snow >= x);

    /// <summary>Ice holds from iceHolds up; once it has held it is thin down to iceBreaks.</summary>
    public static IceState IceAfter(IceState before, double ice, GroundCoverSettings ground) =>
        ice >= ground.IceHolds ? IceState.Firm
        : ice >= ground.IceBreaks && before != IceState.None ? IceState.Thin
        : IceState.None;

    private static void Ashore(GameWorld w)
    {
        foreach (var s in w.Settlers.Where(s => s.Soldier is { OnDuty: true, GarrisonedIn: null } && !w.Nav.IsWalkable(s.Position)))
        {
            s.Position = s.PreviousPosition = Shore(w, s.Position);
            s.Path = null;
        }
        foreach (var e in w.Enemies)
        {
            if (!w.Nav.IsWalkable(e.Position)) e.Position = e.PreviousPosition = Shore(w, e.Position);
            else if (!Cut(w, e.Path, e.PathIndex)) continue;
            e.Path = null;
        }
        // Parties and caravans keep their way for days: they need a new one if it led over the ice.
        foreach (var p in w.Diplomacy.Parties)
        {
            if (!w.Nav.IsWalkable(p.Position)) p.Position = p.PreviousPosition = Shore(w, p.Position);
            else if (!Cut(w, p.Path, p.PathIndex)) continue;
            p.Path = null;
        }
        foreach (var v in w.Caravans)
        {
            if (!w.Nav.IsWalkable(v.Position)) v.Position = v.PreviousPosition = Shore(w, v.Position);
            else if (!Cut(w, v.Path, v.PathIndex)) continue;
            CaravanSystem.FindWay(w, v);
        }
    }

    private static Vec2 Shore(GameWorld w, Vec2 p) => SettlerSystem.NearestFreeCell(w, p) ?? p;

    private static bool Cut(GameWorld w, List<Vec2>? path, int index) => path is not null && path.Skip(index).Any(p => !w.Nav.IsWalkable(p));
}
