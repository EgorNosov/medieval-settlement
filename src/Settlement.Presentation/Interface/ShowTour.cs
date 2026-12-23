using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>How the camera walks through the settlement by itself (interface.json "show").</summary>
/// <param name="Seconds">Real seconds at one place.</param>
/// <param name="NewsSeconds">News interrupts a quiet place no sooner than after so many seconds.</param>
/// <param name="Smooth">How softly the camera moves: seconds it lags behind.</param>
public sealed record ShowRules(double Seconds, double NewsSeconds, double Smooth, double OverviewZoom, double BuildingZoom, double PersonZoom, double NewsZoom)
{
    public static readonly ShowRules Default = new(9, 4, 1.6, 1, 3.7, 3.2, 2.4);
}

public enum ShowKind { Overview, Building, Person, News }

/// <summary>One place of the show: what to look at and how near.</summary>
/// <param name="Open">The building to show from inside.</param>
/// <param name="News">The line of the history the camera came for.</param>
public sealed record ShowStop(ShowKind Kind, EventPlace Place, double Zoom, BuildingId? Open = null, LogEntry? News = null);

/// <summary>
/// The show (stage R12h): chooses by itself what to look at next. News come first, trouble before
/// the rest; in quiet times it goes round the whole settlement, the buildings where people work
/// and the people at their work, and does not come back to a place while there are others. By real
/// time and with its own dice: it only reads the world and changes nothing in it.
/// </summary>
public sealed class ShowTour(GameWorld world, ShowRules rules)
{
    /// <summary>What comes after what in quiet times.</summary>
    private static readonly ShowKind[] Round = [ShowKind.Overview, ShowKind.Building, ShowKind.Person, ShowKind.Building, ShowKind.Person];

    private readonly DeterministicRng _dice = new(world.Seed);
    private readonly HashSet<int> _buildings = [], _people = []; // already shown; only asked, never gone through
    private LogEntry? _waiting;
    private double _shown;
    private int _next;

    public ShowStop? Stop { get; private set; }

    /// <summary>Lets real time pass. True when there is a new place to look at.</summary>
    public bool Advance(IReadOnlyList<LogEntry> news, double dt)
    {
        _shown += dt;
        foreach (var e in news.Where(e => e.Place is not null))
            if (_waiting is null || Weight(e) >= Weight(_waiting)) _waiting = e;
        if (_waiting is { } line && (Stop is null || _shown >= (Stop.Kind == ShowKind.News && Weight(line) <= Weight(Stop.News!) ? rules.Seconds : rules.NewsSeconds)))
        {
            _waiting = null;
            return Go(new ShowStop(ShowKind.News, line.Place!, rules.NewsZoom, News: line));
        }
        if (Stop is not null && _shown < rules.Seconds && !Gone(Stop)) return false;
        for (var tried = 0; tried < Round.Length; tried++)
        {
            var kind = Round[_next++ % Round.Length];
            var stop = kind switch
            {
                ShowKind.Building => Workplace(),
                ShowKind.Person => Person(),
                _ => new ShowStop(ShowKind.Overview, new EventPlace(Middle()), rules.OverviewZoom),
            };
            if (stop is not null) return Go(stop);
        }
        return false;
    }

    private bool Go(ShowStop stop)
    {
        Stop = stop;
        _shown = 0;
        return true;
    }

    private int Weight(LogEntry e) => AlarmCamera.IsAlarm(world, e) ? 3 : e.Bad ? 2 : e.Major ? 1 : 0;

    /// <summary>What the camera looked at is no more.</summary>
    private bool Gone(ShowStop stop) => stop.Kind switch
    {
        ShowKind.Person => world.GetSettler(stop.Place.Settler!.Value) is null,
        ShowKind.Building => world.GetBuilding(stop.Place.Building!.Value) is null,
        _ => false,
    };

    /// <summary>The middle of the buildings, or of the people while nothing stands.</summary>
    private Vec2 Middle()
    {
        var at = world.Buildings.Select(b => b.Position).ToList();
        if (at.Count == 0) at = [.. world.Settlers.Select(s => s.Position)];
        return at.Count == 0 ? world.Map.StartPosition : new Vec2(at.Average(p => p.X), at.Average(p => p.Y));
    }

    private ShowStop? Workplace()
    {
        var busy = world.Buildings.Where(b => world.GetState(b.Id) is { IsComplete: true } s
            && s.Workers.Select(world.GetSettler).Any(w => w is not null && AtWork(w))).ToList();
        // Nobody works (night, a feast): any house or hall will do.
        if (busy.Count == 0) busy = [.. world.Buildings.Where(b => world.GetState(b.Id) is { IsComplete: true, Residents.Count: > 0 })];
        return Pick(busy, b => b.Id.Value, _buildings) is { } at
            ? new ShowStop(ShowKind.Building, new EventPlace(at.Position, at.Id), rules.BuildingZoom, Open: at.Id) : null;
    }

    private ShowStop? Person()
    {
        var busy = world.Settlers.Where(s => AtWork(s) || s.HasCargo).ToList();
        // Nobody works: whoever there is.
        if (busy.Count == 0) busy = [.. world.Settlers];
        return Pick(busy, s => s.Id.Value, _people) is { } who
            ? new ShowStop(ShowKind.Person, new EventPlace(who.Position, Settler: who.Id), rules.PersonZoom) : null;
    }

    private static bool AtWork(Settler s) => s.Activity is SettlerActivity.Harvesting or SettlerActivity.Building or SettlerActivity.Producing
        or SettlerActivity.Sowing or SettlerActivity.Reaping or SettlerActivity.Researching or SettlerActivity.Treating
        or SettlerActivity.Extinguishing or SettlerActivity.FetchingWater or SettlerActivity.Fighting;

    /// <summary>One not shown yet; when all were, they begin anew.</summary>
    private T? Pick<T>(List<T> all, Func<T, int> id, HashSet<int> shown) where T : class
    {
        if (all.Count == 0) return null;
        var fresh = all.Where(x => !shown.Contains(id(x))).ToList();
        if (fresh.Count == 0)
        {
            shown.Clear();
            fresh = all;
        }
        var one = fresh[_dice.NextInt(0, fresh.Count)];
        shown.Add(id(one));
        return one;
    }
}
