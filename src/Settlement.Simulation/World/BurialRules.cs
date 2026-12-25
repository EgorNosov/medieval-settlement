using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>The dead, their graves and the mourning (realism stage С2). Pure functions of the state.</summary>
public static class BurialRules
{
    /// <summary>Graves still free at a finished cemetery, those somebody is on the way to included as taken.</summary>
    public static int FreePlaces(GameWorld w, BuildingId id)
    {
        if (w.GetBuilding(id) is not { } b || !w.IsComplete(id) || w.Defs.Building(b.DefId).Graves is not (> 0 and var graves)) return 0;
        return graves - w.GetState(id)!.Graves.Count
            - w.Settlers.Count(s => s.Reservations.Any(r => r.Kind == ReservationKind.Burial && r.Building == id));
    }

    public static bool HasRoom(GameWorld w) => w.Buildings.Any(b => FreePlaces(w, b.Id) > 0);

    /// <summary>Bodies nobody is burying now.</summary>
    public static int Unburied(GameWorld w) => w.Bodies.Count(b => b.Bearer is null);

    /// <summary>Mood everybody loses because of the bodies lying about.</summary>
    public static double MoodLoss(GameWorld w, double now)
    {
        var rules = w.Defs.Threats.Burial;
        return Math.Min(rules.UnburiedMoodMost, rules.UnburiedMood * w.Bodies.Count(b => now - b.DiedAt >= rules.WorkersAfterDays));
    }

    /// <summary>Middle of the n-th grave of a cemetery: rows across the plot.</summary>
    public static Vec2 GraveSpot(BuildingDef def, OrientedRect plot, int index)
    {
        var columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(def.Graves * def.Width / def.Depth)));
        var rows = Math.Max(1, (def.Graves + columns - 1) / columns);
        var (x, y) = (index % columns, index / columns % rows);
        return plot.ToWorld(new Vec2(((x + 0.5) / columns - 0.5) * plot.Width, ((y + 0.5) / rows - 0.5) * plot.Depth));
    }
}
