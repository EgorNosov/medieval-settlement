using Settlement.Core.Geometry;
using Settlement.Presentation.Noise;
using Settlement.Presentation.People;

namespace Settlement.Presentation.Interiors;

/// <summary>How people move about an opened room (interiors.json "walk"), game seconds and metres.</summary>
/// <param name="Every">How often somebody may leave their place; 0 = never.</param>
/// <param name="Speed">Metres a second.</param>
/// <param name="Stay">How long they stay where they went.</param>
public sealed record RoomWalkRule(double Every, double Speed, double Stay)
{
    /// <summary>Metres a second of those who go out: brisker, for outdoors they are on their way already.</summary>
    public double Leave { get; init; } = Speed;

    public static readonly RoomWalkRule None = new(0, 1, 0);
}

/// <summary>The floor of a room that people can stand on and walk over.</summary>
/// <param name="half">Half of the floor a person needs, metres.</param>
public sealed class RoomFloor(OrientedRect room, IReadOnlyList<RoomBlock> solids, double half = RoomPeople.Half)
{
    private readonly double _step = half < RoomPeople.Half ? 0.1 : 0.2; // narrow gaps need a finer look
    private readonly double _hw = room.Width / 2, _hd = room.Depth / 2;

    public static RoomFloor Of(OrientedRect room, IReadOnlyList<PlacedFurniture> furniture, IReadOnlyList<RoomBlock> stacks) =>
        new(room, [.. furniture.Where(p => !p.Item.Flat).Select(RoomPlanner.BlockOf), .. stacks]);

    /// <summary>The same floor with more things on it.</summary>
    public RoomFloor With(IEnumerable<RoomBlock> more) => new(room, [.. solids, .. more], half);

    /// <summary>The same floor for somebody who squeezes through sideways.</summary>
    public RoomFloor Narrow(double narrow) => new(room, solids, narrow);

    /// <summary>Whether a person fits there.</summary>
    public bool Free(double x, double y)
    {
        if (Math.Abs(x) > _hw - half || Math.Abs(y) > _hd - half) return false;
        var b = new RoomBlock(x - half, y - half, x + half, y + half, 0, 1.75);
        foreach (var s in solids)
            if (b.Overlaps(s)) return false;
        return true;
    }

    /// <summary>Whether a person can walk straight from one point to the other.</summary>
    private bool Clear(Vec2 a, Vec2 b)
    {
        var n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / 0.05));
        for (var i = 0; i <= n; i++)
        {
            var p = a + (b - a) * ((double)i / n);
            if (!Free(p.X, p.Y)) return false;
        }
        return true;
    }

    /// <summary>
    /// The way between two places round the furniture, both ends included; null when there is none.
    /// A place on a bench is left by the nearest free floor, at most <paramref name="reach"/> metres away.
    /// </summary>
    public IReadOnlyList<Vec2>? Path(Vec2 from, Vec2 to, double reach = 1)
    {
        var (startFree, endFree) = (Free(from.X, from.Y), Free(to.X, to.Y));
        if (startFree && endFree && Clear(from, to)) return [from, to];
        var nx = Math.Max(1, (int)((_hw - half) * 2 / _step) + 1);
        var ny = Math.Max(1, (int)((_hd - half) * 2 / _step) + 1);
        Vec2 At(int i) => new((i % nx - (nx - 1) / 2.0) * _step, (i / nx - (ny - 1) / 2.0) * _step);
        var free = new bool[nx * ny];
        for (var i = 0; i < free.Length; i++) free[i] = At(i) is var p && Free(p.X, p.Y);
        if (Nearest(from, startFree) is not { } start || Nearest(to, endFree) is not { } goal) return null;

        var cost = new double[free.Length];
        Array.Fill(cost, double.PositiveInfinity);
        var back = new int[free.Length];
        var queue = new PriorityQueue<int, (double, int)>();
        (cost[start], back[start]) = (0, -1);
        queue.Enqueue(start, (0, start));
        while (queue.TryDequeue(out var i, out var at) && i != goal)
        {
            if (at.Item1 > cost[i]) continue;
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var (x, y) = (i % nx + dx, i / nx + dy);
                    if ((dx == 0 && dy == 0) || x < 0 || y < 0 || x >= nx || y >= ny) continue;
                    var j = y * nx + x;
                    if (!free[j] || !free[i + dx] || !free[i + dy * nx]) continue; // no cutting of corners
                    var c = cost[i] + (dx != 0 && dy != 0 ? 1.4142 : 1);
                    if (c >= cost[j]) continue;
                    (cost[j], back[j]) = (c, i);
                    queue.Enqueue(j, (c, j));
                }
        }
        if (double.IsInfinity(cost[goal])) return null;
        var nodes = new List<Vec2>();
        for (var i = goal; i >= 0; i = back[i]) nodes.Add(At(i));
        nodes.Reverse();
        if (startFree) nodes.Insert(0, from);
        if (endFree) nodes.Add(to);
        // Straight wherever the floor allows.
        var path = new List<Vec2> { nodes[0] };
        for (var i = 0; i < nodes.Count - 1;)
        {
            var next = nodes.Count - 1;
            while (next > i + 1 && !Clear(nodes[i], nodes[next])) next--;
            path.Add(nodes[next]);
            i = next;
        }
        if (!startFree) path.Insert(0, from);
        if (!endFree) path.Add(to);
        return path;

        int? Nearest(Vec2 p, bool standing)
        {
            int? best = null;
            var least = reach;
            for (var i = 0; i < free.Length; i++)
                if (free[i] && At(i).DistanceTo(p) is var d && d < least - 1e-9 && (!standing || Clear(p, At(i)))) (best, least) = (i, d);
            return best;
        }
    }
}

/// <summary>A thing somebody carries between a shelf and their place (stage R12f).</summary>
/// <param name="Piece">Number of the furniture it is taken from or put on.</param>
/// <param name="Out">What the workshop has made, brought to its shelf; otherwise fetched from there.</param>
public sealed record RoomLoad(string Resource, int Piece, bool Out);

/// <summary>
/// Somebody on the way in an opened room: to another tool, a shelf or the fire, a little stay and
/// back (stage R11e), or <see cref="OneWay"/> to their place from the door or the place they had
/// (stage R12f). Looks only; a pure function of its inputs.
/// </summary>
public sealed record RoomWalk(long Id, RoomPlace From, RoomPlace To, IReadOnlyList<Vec2> Path, RoomWalkRule Rule)
{
    private const double MinDistance = 0.8;
    private const double Gap = 0.45;

    public bool OneWay { get; init; }
    public RoomLoad? Load { get; init; }
    /// <summary>Game seconds they stay at the end of a <see cref="OneWay"/> walk before they go on (warming at the fire).</summary>
    public double Pause { get; init; }

    public double Length { get; } = Path.Zip(Path.Skip(1), (a, b) => a.DistanceTo(b)).Sum();

    /// <summary>The whole walk, game seconds: there, the stay and back.</summary>
    public double Seconds => OneWay ? Length / Rule.Speed + Pause : 2 * Length / Rule.Speed + Rule.Stay;

    /// <summary>Who goes where this time; null when nobody can.</summary>
    /// <param name="turn">Each turn draws its own.</param>
    /// <param name="goods">What stands on the shelves now: only that is carried, and only by those at work.</param>
    /// <param name="carried">Whether a resource is a thing to take in one's hands; null = none is.</param>
    public static RoomWalk? Plan(RoomFloor floor, IReadOnlyList<RoomPlace> places, IReadOnlyList<RoomFigure> figures, RoomWalkRule rule, ulong building, long turn,
        IReadOnlyList<PlacedFurniture>? furniture = null, IReadOnlyList<StoredGoods>? goods = null, Func<string, bool>? carried = null)
    {
        foreach (var f in figures.Where(f => MayWalk(f.Guest)).OrderBy(f => LatticeHash.Hash(f.Guest.Id, turn, building)).ThenBy(f => f.Guest.Id).Take(3))
        {
            var others = figures.Where(o => o.Guest.Id != f.Guest.Id).ToList();
            var here = new Vec2(f.Place.X, f.Place.Y);
            var open = floor.With(others.Where(o => o.Place.Use != RoomUseKind.Sleep).Select(o => o.Place.Block));
            if (!f.Place.Seat && !open.Free(here.X, here.Y)) continue; // squeezed in a crowd
            var goals = places.Select((p, i) => (Place: p, Index: i))
                .Where(x => !x.Place.Seat && (x.Place.Use == RoomUseKind.Visit || (x.Place.Use == RoomUseKind.Work && f.Guest.Task == RoomTask.Work))
                    && here.DistanceTo(new Vec2(x.Place.X, x.Place.Y)) >= MinDistance
                    && others.All(o => Math.Abs(o.Place.X - x.Place.X) >= Gap || Math.Abs(o.Place.Y - x.Place.Y) >= Gap))
                .OrderBy(x => LatticeHash.Hash(x.Index, turn, building ^ (ulong)f.Guest.Id)).ThenBy(x => x.Index).Take(4);
            foreach (var (goal, _) in goals)
                if (open.Free(goal.X, goal.Y) && open.Path(here, new Vec2(goal.X, goal.Y)) is { } path)
                    return new RoomWalk(f.Guest.Id, f.Place, goal, path, rule) { Load = LoadAt(goal, f.Guest) };
        }
        return null;

        RoomLoad? LoadAt(RoomPlace goal, RoomGuest who)
        {
            if (who.Task != RoomTask.Work || goal.Use != RoomUseKind.Visit || goal.Piece < 0 || furniture is null || goods is null || carried is null) return null;
            var there = goods.Where(g => g.Piece == goal.Piece && carried(g.Resource)).Select(g => g.Resource).Distinct().Order(StringComparer.Ordinal).ToList();
            if (there.Count == 0) return null;
            return new RoomLoad(there[(int)(LatticeHash.Hash(who.Id, turn, building + 1) % (ulong)there.Count)], goal.Piece, furniture[goal.Piece].Item.Goods == GoodsSource.Output);
        }
    }

    private static bool MayWalk(RoomGuest g) => g.Task is RoomTask.Work or RoomTask.Stand || (g.Task == RoomTask.Rest && !g.Asleep);

    /// <summary>Whether the load is in their hands after so many seconds.</summary>
    public bool Carries(double seconds)
    {
        if (Load is null || OneWay) return false;
        var there = Length / Rule.Speed;
        return Load.Out ? seconds < there : seconds >= there + Rule.Stay && seconds < Seconds;
    }

    /// <summary>Where they are after so many seconds, whether on the way, and how far they have walked.</summary>
    public (RoomPlace Place, bool Moving, double Walked) At(double seconds)
    {
        var there = Length / Rule.Speed;
        if (OneWay && seconds >= there) return (To, false, Length);
        if (seconds >= Seconds) return (From, false, 2 * Length);
        if (seconds >= there && seconds < there + Rule.Stay) return (To, false, Length);
        var back = seconds >= there;
        var walked = Math.Max(0, back ? Length + (seconds - there - Rule.Stay) * Rule.Speed : seconds * Rule.Speed);
        var along = back ? 2 * Length - walked : walked;
        for (var i = 1; i < Path.Count; i++)
        {
            var leg = Path[i - 1].DistanceTo(Path[i]);
            if (along > leg && i < Path.Count - 1)
            {
                along -= leg;
                continue;
            }
            var toward = leg < 1e-9 ? default : (Path[i] - Path[i - 1]) * (1 / leg);
            var p = Path[i - 1] + toward * Math.Min(along, leg);
            return (new RoomPlace(RoomUseKind.Stand, p.X, p.Y, 0, back ? toward * -1 : toward, false, null, 0), true, walked);
        }
        return (From, false, walked);
    }
}
