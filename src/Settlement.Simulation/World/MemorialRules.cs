using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>The day of memory (ideas after С2): once a year everybody visits the graves. Pure functions of the state.</summary>
public static class MemorialRules
{
    public static bool IsDay(GameWorld w) => w.Defs.Threats.Memorial is { Season: not "" } rules
        && w.Season.Id == rules.Season && w.Defs.DayOfSeason(w.Day) == rules.Day;

    /// <summary>Cemeteries with somebody in them.</summary>
    public static IEnumerable<Building> Graveyards(GameWorld w) => w.Buildings.Where(b => w.GetState(b.Id) is { Graves.Count: > 0 } && w.IsComplete(b.Id));

    /// <summary>It is the day, there are graves to visit and no enemy about.</summary>
    public static bool Gathers(GameWorld w) => IsDay(w) && w.EnemyCount == 0 && Graveyards(w).Any();

    /// <summary>Has been at the graves this time.</summary>
    public static bool Remembered(GameWorld w, Settler s) => s.MemorialDay == w.Day;

    /// <summary>Mood of one who came to the graves lately.</summary>
    public static double Mood(GameWorld w, Settler s, double now) =>
        s.MemorialDay is { } day && now - day < w.Defs.Threats.Memorial.Days ? w.Defs.Threats.Memorial.Mood : 0;
}
