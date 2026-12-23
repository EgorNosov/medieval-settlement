using Settlement.Core.Defs;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>One year of the settlement on a page (stage R12f+).</summary>
/// <param name="Year">1-based, as the top bar counts.</param>
/// <param name="Over">The year has ended.</param>
/// <param name="Summary">What came of the year, in a few lines.</param>
/// <param name="Events">The year's main events in the order they happened.</param>
/// <param name="Whole">False when the history no longer remembers the beginning of the year.</param>
public sealed record YearPage(int Year, bool Over, IReadOnlyList<string> Summary, IReadOnlyList<LogEntry> Events, bool Whole);

/// <summary>
/// A name a year may get (interface.json "years"), when the history of the year has at least
/// <paramref name="Least"/> such things.
/// </summary>
/// <param name="Event">Id of the lines; ending in ':' or '_' it stands for all that begin so.</param>
/// <param name="Bad">Only lines of trouble (a declared war, not a treaty).</param>
public sealed record YearNameRule(string Event, string Name, int Least, bool Bad)
{
    public bool Fits(IEnumerable<LogEntry> lines) => lines.Where(e => (!Bad || e.Bad)
        && (Event[^1] is ':' or '_' ? e.EventId.StartsWith(Event, StringComparison.Ordinal) : e.EventId == Event)).Sum(e => e.Count) >= Least;
}

/// <summary>
/// The chronicle of the settlement by years, read out of its history (<see cref="GameWorld.EventLog"/>):
/// nothing of it is kept anywhere else, so it goes back as far as the history does.
/// </summary>
public static class YearBook
{
    public const int MainEvents = 10;
    /// <summary>The end of a raid stands for its beginning too when it comes within so many days.</summary>
    private const int RaidDays = 3;

    /// <summary>Year of a day, 1-based.</summary>
    public static int YearOf(DefDatabase defs, long day) => (int)(day / defs.Calendar.DaysPerYear) + 1;

    /// <summary>The earliest year the history still tells of.</summary>
    public static int First(GameWorld w) =>
        w.EventLog.Count < w.Defs.Threats.LogSize ? 1 : YearOf(w.Defs, w.EventLog[0].Day);

    /// <summary>
    /// What people call a year that is over: the first rule that fits it. When the year before it
    /// had the same at its head, the next rule that fits, so wolves every autumn do not name every year.
    /// </summary>
    /// <param name="quiet">The name of a year no rule fits.</param>
    public static string NameOf(GameWorld w, int year, IReadOnlyList<YearNameRule> rules, string quiet)
    {
        var fit = Fitting(year);
        if (fit.Count == 0) return quiet;
        var before = year > First(w) ? Fitting(year - 1).FirstOrDefault() : null;
        return (fit.FirstOrDefault(r => r.Name != before?.Name) ?? fit[0]).Name;

        List<YearNameRule> Fitting(int y)
        {
            var lines = w.EventLog.Where(e => YearOf(w.Defs, e.Day) == y).ToList();
            return [.. rules.Where(r => r.Fits(lines))];
        }
    }

    public static YearPage Of(GameWorld w, int year)
    {
        var defs = w.Defs;
        long from = (year - 1L) * defs.Calendar.DaysPerYear, to = from + defs.Calendar.DaysPerYear;
        var lines = w.EventLog.Where(e => e.Day >= from && e.Day < to).ToList();
        var whole = w.EventLog.Count < defs.Threats.LogSize || w.EventLog[0].Day < from;

        var summary = new List<string>();
        int Count(string id) => lines.Where(e => e.EventId == id).Sum(e => e.Count);
        var (arrived, died) = (Count("arrived"), Count("died"));
        summary.Add($"Прибуло: {arrived}, померло: {died}.");
        var built = Named(Chronicle.Built, id => defs.Building(id).Name);
        if (built.Length > 0) summary.Add($"Збудовано: {built}.");
        var upgraded = Named(Chronicle.Upgraded, id => defs.Building(id).Name);
        if (upgraded.Length > 0) summary.Add($"Покращено: {upgraded}.");
        var techs = Named(Chronicle.Tech, id => defs.Tech(id).Name);
        if (techs.Length > 0) summary.Add($"Досліджено: {techs}.");

        // The weightiest first, of equals the earlier; then in the order they happened.
        var main = lines.Select((e, i) => (Entry: e, Index: i, Weight: Weigh(e, i)))
            .Where(x => x.Weight > 0).OrderByDescending(x => x.Weight).ThenBy(x => x.Index).Take(MainEvents)
            .OrderBy(x => x.Index).Select(x => x.Entry).ToList();
        return new YearPage(year, w.Day >= to, summary, main, whole);

        string Named(string prefix, Func<string, string> name) => string.Join(", ", lines
            .Where(e => e.EventId.StartsWith(prefix, StringComparison.Ordinal))
            .GroupBy(e => e.EventId[prefix.Length..]) // in the order of the first of each
            .Select(g => (Name: name(g.Key), Count: g.Sum(e => e.Count)))
            .Select(x => x.Count > 1 ? $"{x.Name} ×{x.Count}" : x.Name));

        int Weigh(LogEntry e, int index)
        {
            if (e.Major) return 9;
            if (e.EventId == "famine") return 9;
            var kind = defs.Threats.Events.FirstOrDefault(x => x.Id == e.EventId)?.Kind;
            if (kind == ThreatKind.Raid || e.EventId.StartsWith(LogEntry.War, StringComparison.Ordinal))
                return lines.Skip(index + 1).Any(l => l.EventId == e.EventId && l.Day - e.Day <= RaidDays) ? 0 : 8;
            if (e.EventId == Chronicle.Destroyed) return 7;
            if (e.EventId == "died") return 6;
            if (kind is ThreatKind.Fire or ThreatKind.Disease || e.EventId == Chronicle.FireEvent) return 5;
            if (kind == ThreatKind.Hail || e.EventId.StartsWith("lost:", StringComparison.Ordinal)) return 4;
            if (e.EventId.StartsWith(Chronicle.Built, StringComparison.Ordinal))
                return lines.FindIndex(l => l.EventId == e.EventId) == index ? 3 : 0; // the first of its kind this year
            if (kind == ThreatKind.Migrants || e.EventId.StartsWith(Chronicle.Tech, StringComparison.Ordinal)) return 2;
            return 0;
        }
    }
}
