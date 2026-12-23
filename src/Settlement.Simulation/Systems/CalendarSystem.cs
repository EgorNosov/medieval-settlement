using Settlement.Simulation.Economy;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Advances the game day from the tick count and closes the day's economy statistics
/// (production, consumption, population, mood, food stock).
/// </summary>
public sealed class CalendarSystem : ISimulationSystem
{
    public int Interval => 1;

    /// <summary>Day number (0-based) for a game time in seconds.</summary>
    public static long DayAt(double gameSeconds, double secondsPerDay) => (long)Math.Floor(gameSeconds / secondsPerDay + 1e-9);

    public void Tick(SimContext c)
    {
        var w = c.World;
        var cal = w.Defs.Calendar;
        var day = DayAt(c.Tick * c.Dt, cal.SecondsPerDay);
        while (w.Day < day)
        {
            var settlers = w.Settlers.ToList();
            var record = w.Stats.CloseDay(
                w.Day,
                settlers.Count,
                settlers.Count == 0 ? 0 : settlers.Average(s => s.Mood),
                settlers.Count == 0 ? 0 : settlers.Average(s => s.Health),
                w.StockValueFor(w.Defs.NeedSettings.FoodNeed),
                new SortedDictionary<string, int>(w.Defs.Resources.ToDictionary(r => r.Id, r => w.StockTotal(r.Id)), StringComparer.Ordinal),
                cal.StatsDays);
            w.Day++;
            c.Events.Publish(new DayEnded(record));
        }
    }
}
