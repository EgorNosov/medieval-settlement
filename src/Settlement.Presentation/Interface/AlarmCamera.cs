using Settlement.Core.Defs;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>
/// Which news the camera should turn to by itself (stage R12d): raids and fires, not more often
/// than every <paramref name="seconds"/> real seconds, so a burning street does not throw it about.
/// </summary>
public sealed class AlarmCamera(double seconds)
{
    private double _wait;

    public static bool IsAlarm(GameWorld w, LogEntry e) => e is { Bad: true, Place: { } place }
        && (place.Raid is not null || e.EventId == Simulation.Engine.Chronicle.FireEvent
            || w.Defs.Threats.Events.Any(x => x.Id == e.EventId && x.Kind == ThreatKind.Fire));

    /// <summary>Lets time pass and picks the place to turn to: the newest alarm, a raid before a fire.</summary>
    public EventPlace? Next(GameWorld w, IReadOnlyList<LogEntry> news, double dt)
    {
        _wait = Math.Max(0, _wait - dt);
        if (_wait > 0) return null;
        var alarm = news.Where(e => IsAlarm(w, e)).OrderBy(e => e.Place!.Raid is null ? 0 : 1).ThenBy(e => e.Serial).LastOrDefault();
        if (alarm is not null) _wait = seconds;
        return alarm?.Place;
    }
}
