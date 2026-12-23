using Settlement.Core.Geometry;

namespace Settlement.Presentation.Interiors;

/// <summary>Somebody in an opened room as they are at this moment.</summary>
/// <param name="Walking">They have left their place (or have not reached it yet).</param>
/// <param name="Walked">Metres walked, null while they stand or sit.</param>
/// <param name="Load">The resource in their hands.</param>
public sealed record RoomActor(RoomFigure Figure, bool Walking, double? Walked, string? Load);

/// <summary>
/// The comings and goings in one opened room (stage R12f): who comes in walks from the door to
/// their place, who turns to something else walks from the place they had, and now and then
/// somebody goes to a shelf and back, with a thing in hand when it is really there. Time is given
/// from outside (game seconds), so on pause nobody moves. Looks only.
/// </summary>
public sealed class RoomTraffic(OrientedRect room, IReadOnlyList<PlacedFurniture> furniture, IReadOnlyList<RoomBlock> stacks, RoomWalkRule rule, ulong building, Func<string, bool> carried)
{
    /// <summary>People come through the door one after another, game seconds apart.</summary>
    private const double DoorPause = 0.7;
    private const double Shortest = 0.3;

    private readonly RoomFloor _floor = RoomFloor.Of(room, furniture, stacks);
    private readonly SortedDictionary<long, (RoomWalk Walk, double Start)> _walks = [];
    private double _time = double.NegativeInfinity, _door = double.NegativeInfinity;
    private long _turn = long.MinValue;
    private ulong _state;

    public IReadOnlyList<RoomPlace> Places { get; } = RoomPeople.Places(room, furniture, stacks);
    /// <summary>Everyone in the room with the place they have or go to.</summary>
    public IReadOnlyList<RoomFigure> Figures { get; private set; } = [];
    /// <summary>What stands on the shelves when nothing is in anybody's hands.</summary>
    public IReadOnlyList<StoredGoods> Stored { get; private set; } = [];
    public IEnumerable<RoomWalk> Walks => _walks.Values.Select(w => w.Walk);

    /// <summary>Just inside the door, in the middle of the front wall.</summary>
    public Vec2 Door { get; } = new(0, room.Depth / 2 - RoomPeople.Half - 0.02);

    /// <summary>Who is in the room now. True when something looks different.</summary>
    /// <param name="walk">Newcomers walk in; false = everyone is at their place at once (the room has just been opened).</param>
    public bool SetGuests(IReadOnlyList<RoomGuest> guests, bool walk)
    {
        var before = Figures.ToDictionary(f => f.Guest.Id);
        var figures = RoomPeople.Seat(Places, guests);
        var changed = !figures.SequenceEqual(Figures);
        var from = figures.Where(f => before.ContainsKey(f.Guest.Id)).ToDictionary(f => f.Guest.Id, f => Now(f.Guest.Id, before[f.Guest.Id].Place));
        Figures = figures;
        if (!walk || rule.Every <= 0)
        {
            changed |= _walks.Count > 0;
            _walks.Clear();
            return changed;
        }
        foreach (var id in _walks.Keys.Where(id => !from.ContainsKey(id)).ToList()) changed |= _walks.Remove(id);
        foreach (var f in figures)
        {
            if (before.TryGetValue(f.Guest.Id, out var old) && old.Place == f.Place) continue;
            var known = from.GetValueOrDefault(f.Guest.Id) is not null; // not when still behind the door
            changed |= _walks.Remove(f.Guest.Id);
            if (Way(from.GetValueOrDefault(f.Guest.Id), f) is not { } way) continue;
            var start = known ? _time : Math.Max(_time, _door + DoorPause);
            if (!known) _door = start;
            _walks[f.Guest.Id] = (way, start);
            changed = true;
        }
        return changed;
    }

    /// <summary>What is on the shelves now. True when something looks different.</summary>
    public bool SetGoods(IReadOnlyList<StoredGoods> goods)
    {
        if (goods.SequenceEqual(Stored)) return false;
        Stored = goods;
        // Gone before they came for it: they come back with empty hands.
        foreach (var (id, (w, start)) in _walks.ToList())
            if (w.Load is { } load && !w.Carries(_time - start) && !goods.Any(g => g.Piece == load.Piece && g.Resource == load.Resource))
                _walks[id] = (w with { Load = null }, start);
        return true;
    }

    /// <summary>Goes on to a time (game seconds). True when somebody set out, arrived, took something or put it down.</summary>
    public bool Advance(double time)
    {
        if (time < _time)
        {
            _walks.Clear(); // another game was loaded
            _door = double.NegativeInfinity;
        }
        _time = time;
        foreach (var (id, (w, start)) in _walks.ToList())
            if (time - start >= w.Seconds) _walks.Remove(id);
        if (rule.Every > 0 && (long)Math.Floor(time / rule.Every) is var turn && turn != _turn)
        {
            _turn = turn;
            // One stroll at a time, and not while people are coming in: nobody walks into anybody.
            if (_walks.Count == 0 && RoomWalk.Plan(_floor, Places, Figures, rule, building, turn, furniture, Stored, carried) is { } next) _walks[next.Id] = (next, time);
        }
        var state = 14695981039346656037UL;
        foreach (var (id, (w, start)) in _walks)
            state = (state ^ (ulong)id * 4 ^ (w.Carries(time - start) ? 1UL : 0) ^ (time < start ? 2UL : 0)) * 1099511628211UL;
        if (state == _state) return false;
        _state = state;
        return true;
    }

    /// <summary>Everyone to be seen now; those who wait behind the door are not.</summary>
    public IReadOnlyList<RoomActor> Actors()
    {
        var result = new List<RoomActor>();
        foreach (var f in Figures)
        {
            if (!_walks.TryGetValue(f.Guest.Id, out var w)) { result.Add(new RoomActor(f, false, null, null)); continue; }
            var t = _time - w.Start;
            if (t < 0) continue;
            var (place, moving, walked) = w.Walk.At(t);
            result.Add(new RoomActor(f with { Place = place }, true, moving ? walked : null, w.Walk.Carries(t) ? w.Walk.Load!.Resource : null));
        }
        return result;
    }

    /// <summary>What is seen on the shelves: a thing in somebody's hands is not there at the same time.</summary>
    public IReadOnlyList<StoredGoods> Goods()
    {
        var goods = Stored.ToList();
        foreach (var (w, start) in _walks.Values)
            if (w.Carries(_time - start) && goods.FindLastIndex(g => g.Piece == w.Load!.Piece && g.Resource == w.Load.Resource) is >= 0 and var i) goods.RemoveAt(i);
        return goods;
    }

    /// <summary>Where they are; null while they wait behind the door.</summary>
    private RoomPlace? Now(long id, RoomPlace place) => !_walks.TryGetValue(id, out var w) ? place : _time < w.Start ? null : w.Walk.At(_time - w.Start).Place;

    /// <summary>The way to one's place from another or (null) from the door; null when it is not worth walking or there is none.</summary>
    private RoomWalk? Way(RoomPlace? from, RoomFigure f)
    {
        var start = from is null ? new RoomPlace(RoomUseKind.Stand, Door.X, Door.Y, 0, new Vec2(0, -1), false, null, 0) : from;
        var (a, b) = (Foot(start), Foot(f.Place));
        if (a.DistanceTo(b) < Shortest) return null;
        var others = _floor.With(Figures.Where(o => o.Guest.Id != f.Guest.Id && o.Place.Use != RoomUseKind.Sleep && !_walks.ContainsKey(o.Guest.Id)).Select(o => o.Place.Block));
        // Past the others when there is a way.
        var path = Squeeze(others, a, b) ?? Squeeze(_floor, a, b);
        if (path is null) return null;
        // Into bed and out of it at its side.
        var points = path.ToList();
        if (f.Place.Use == RoomUseKind.Sleep && points.Count > 2) points.RemoveAt(points.Count - 1);
        if (start.Use == RoomUseKind.Sleep && points.Count > 2) points.RemoveAt(0);
        return new RoomWalk(f.Guest.Id, start, f.Place, points, rule) { OneWay = true };
    }

    /// <summary>The way to a place past the furniture alone, null when there is none.</summary>
    public IReadOnlyList<Vec2>? PathFrom(Vec2 from, RoomPlace to) => Squeeze(_floor, from, Foot(to));

    /// <summary>Walking freely, else sideways between the furniture, over a bench or a corner at the end.</summary>
    private static IReadOnlyList<Vec2>? Squeeze(RoomFloor floor, Vec2 from, Vec2 to) =>
        floor.Path(from, to) ?? floor.Narrow(0.12).Path(from, to, 1.5) ?? floor.Narrow(0.06).Path(from, to, 1.5);

    /// <summary>Where one gets to a place: a bed by its middle.</summary>
    private static Vec2 Foot(RoomPlace p) => new Vec2(p.X, p.Y) + (p.Use == RoomUseKind.Sleep ? p.Facing * 0.7 : default);
}
