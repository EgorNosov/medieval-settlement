using Settlement.Core.Geometry;
using Settlement.Presentation.People;

namespace Settlement.Presentation.Interiors;

/// <summary>Somebody in an opened room as they are at this moment.</summary>
/// <param name="Walking">They have left their place (or have not reached it yet).</param>
/// <param name="Walked">Metres walked, null while they stand or sit.</param>
/// <param name="Load">The resource in their hands.</param>
public sealed record RoomActor(RoomFigure Figure, bool Walking, double? Walked, string? Load);

/// <summary>
/// The comings and goings in one opened room (stage R12f): who comes in walks from the door to
/// their place (in the cold by way of the burning hearth), who goes out walks to the door, who turns
/// to something else walks from the place they had, and now and then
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
    private readonly SortedDictionary<long, (RoomFigure Figure, RoomWalk Walk, double Start)> _leaving = [];
    private double _time = double.NegativeInfinity, _door = double.NegativeInfinity;
    private long _turn = long.MinValue;
    private ulong _state;

    public IReadOnlyList<RoomPlace> Places { get; } = RoomPeople.Places(room, furniture, stacks);
    /// <summary>Everyone in the room with the place they have or go to.</summary>
    public IReadOnlyList<RoomFigure> Figures { get; private set; } = [];
    /// <summary>What stands on the shelves when nothing is in anybody's hands.</summary>
    public IReadOnlyList<StoredGoods> Stored { get; private set; } = [];
    public IEnumerable<RoomWalk> Walks => _walks.Values.Select(w => w.Walk);

    /// <summary>Those on their way out, by id; they are no longer among <see cref="Figures"/>.</summary>
    public IReadOnlyCollection<long> Leaving => _leaving.Keys;

    /// <summary>Just inside the door, in the middle of the front wall.</summary>
    public Vec2 Door { get; } = new(0, room.Depth / 2 - RoomPeople.Half - 0.02);

    /// <summary>Who is in the room now. True when something looks different.</summary>
    /// <param name="walk">Newcomers walk in; false = everyone is at their place at once (the room has just been opened).</param>
    /// <param name="warm">It is cold outside and a fire burns: newcomers warm themselves first, one at a time.</param>
    /// <param name="leaves">Whether somebody no longer here walks out; null = everyone does (the dead do not).</param>
    public bool SetGuests(IReadOnlyList<RoomGuest> guests, bool walk, bool warm = false, Func<long, bool>? leaves = null)
    {
        var before = Figures.ToDictionary(f => f.Guest.Id);
        var figures = RoomPeople.Seat(Places, guests);
        var changed = !figures.SequenceEqual(Figures);
        var from = figures.Where(f => before.ContainsKey(f.Guest.Id)).ToDictionary(f => f.Guest.Id, f => Now(f.Guest.Id, before[f.Guest.Id].Place));
        var gone = before.Values.Where(b => figures.All(f => f.Guest.Id != b.Guest.Id)).Select(b => (Figure: b, From: Now(b.Guest.Id, b.Place))).ToList();
        Figures = figures;
        if (!walk || rule.Every <= 0)
        {
            changed |= _walks.Count + _leaving.Count > 0;
            _walks.Clear();
            _leaving.Clear();
            return changed;
        }
        foreach (var id in _walks.Keys.Where(id => !from.ContainsKey(id)).ToList()) changed |= _walks.Remove(id);
        foreach (var (figure, at) in gone)
        {
            if (at is null || leaves?.Invoke(figure.Guest.Id) == false) continue;
            if (Way(figure.Guest.Id, at, Threshold(1), rule with { Speed = rule.Leave }) is { } way) _leaving[figure.Guest.Id] = (figure, way, _time);
        }
        foreach (var f in figures)
        {
            if (before.TryGetValue(f.Guest.Id, out var old) && old.Place == f.Place) continue;
            var at = from.GetValueOrDefault(f.Guest.Id); // null also when still behind the door
            if (_leaving.Remove(f.Guest.Id, out var back)) at = back.Walk.At(_time - back.Start).Place; // turned round
            var known = at is not null;
            changed |= _walks.Remove(f.Guest.Id);
            var way = !known && warm && f.Guest.Task != RoomTask.Lie && Fireside() is { } fire
                ? Way(f.Guest.Id, Threshold(-1), fire, rule) is { } toFire ? toFire with { Pause = rule.Stay } : null : null;
            way ??= Way(f.Guest.Id, at ?? Threshold(-1), f.Place, rule);
            if (way is null) continue;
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
            _leaving.Clear();
            _door = double.NegativeInfinity;
        }
        _time = time;
        foreach (var (id, (w, start)) in _walks.ToList())
        {
            if (time - start < w.Seconds) continue;
            _walks.Remove(id);
            // Warm again: on to their own place.
            if (w.OneWay && Figures.FirstOrDefault(f => f.Guest.Id == id) is { } f && w.To != f.Place && Way(id, w.To, f.Place, rule) is { } on) _walks[id] = (on, time);
        }
        foreach (var (id, l) in _leaving.ToList())
            if (time - l.Start >= l.Walk.Seconds) _leaving.Remove(id);
        if (rule.Every > 0 && (long)Math.Floor(time / rule.Every) is var turn && turn != _turn)
        {
            _turn = turn;
            // One stroll at a time, and not while people are coming in: nobody walks into anybody.
            if (_walks.Count + _leaving.Count == 0 && RoomWalk.Plan(_floor, Places, Figures, rule, building, turn, furniture, Stored, carried) is { } next) _walks[next.Id] = (next, time);
        }
        var state = 14695981039346656037UL;
        foreach (var (id, (w, start)) in _walks)
            state = (state ^ (ulong)id * 4 ^ (w.Carries(time - start) ? 1UL : 0) ^ (time < start ? 2UL : 0)) * 1099511628211UL;
        foreach (var id in _leaving.Keys) state = (state ^ (ulong)id * 4 ^ 3UL) * 1099511628211UL;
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
        foreach (var (figure, walk, start) in _leaving.Values)
        {
            var (place, _, walked) = walk.At(_time - start);
            result.Add(new RoomActor(figure with { Place = place }, true, walked, null));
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

    /// <summary>The door as a place, looking in (-1) or out (1).</summary>
    private RoomPlace Threshold(int look) => new(RoomUseKind.Stand, Door.X, Door.Y, 0, new Vec2(0, look), false, null, 0);

    /// <summary>The place to warm oneself at, null when the room has none or somebody is there or on the way.</summary>
    private RoomPlace? Fireside() =>
        Places.FirstOrDefault(p => p.Use == RoomUseKind.Visit && p.Piece >= 0 && furniture[p.Piece].Item.Flame is not null) is { } p && _walks.Values.All(w => w.Walk.To != p) ? p : null;

    /// <summary>The way from one place to another; null when it is not worth walking or there is none.</summary>
    private RoomWalk? Way(long id, RoomPlace start, RoomPlace end, RoomWalkRule pace)
    {
        var (a, b) = (Foot(start), Foot(end));
        if (a.DistanceTo(b) < Shortest) return null;
        var others = _floor.With(Figures.Where(o => o.Guest.Id != id && o.Place.Use != RoomUseKind.Sleep && !_walks.ContainsKey(o.Guest.Id)).Select(o => o.Place.Block));
        // Past the others when there is a way.
        var path = Squeeze(others, a, b) ?? Squeeze(_floor, a, b);
        if (path is null) return null;
        // Into bed and out of it at its side.
        var points = path.ToList();
        if (end.Use == RoomUseKind.Sleep && points.Count > 2) points.RemoveAt(points.Count - 1);
        if (start.Use == RoomUseKind.Sleep && points.Count > 2) points.RemoveAt(0);
        return new RoomWalk(id, start, end, points, pace) { OneWay = true };
    }

    /// <summary>The way to a place past the furniture alone, null when there is none.</summary>
    public IReadOnlyList<Vec2>? PathFrom(Vec2 from, RoomPlace to) => Squeeze(_floor, from, Foot(to));

    /// <summary>Walking freely, else sideways between the furniture, over a bench or a corner at the end.</summary>
    private static IReadOnlyList<Vec2>? Squeeze(RoomFloor floor, Vec2 from, Vec2 to) =>
        floor.Path(from, to) ?? floor.Narrow(0.12).Path(from, to, 1.5) ?? floor.Narrow(0.06).Path(from, to, 1.5);

    /// <summary>Where one gets to a place: a bed by its middle.</summary>
    private static Vec2 Foot(RoomPlace p) => new Vec2(p.X, p.Y) + (p.Use == RoomUseKind.Sleep ? p.Facing * 0.7 : default);
}
