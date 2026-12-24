using Settlement.Core.Geometry;
using Settlement.Presentation.Noise;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>A sign drawn on the world map.</summary>
public enum Landmark { Tree, Hill, Mountain, Field }

/// <param name="Size">1 = the usual size of its kind.</param>
public readonly record struct MapSign(Landmark Kind, Vec2 At, double Size);

/// <summary>
/// The hand-drawn map of the wider world (factions stage Ф2), in leagues: a river, woods, hills, roads.
/// Only a picture: the simulation knows nothing but the places of the towns. It comes from the seed and the
/// towns alone, so it is the same whenever the window is opened.
/// </summary>
public sealed class WorldMapSketch
{
    private const double Cell = 4, FromTown = 4.2, FromRoad = 1.7, FromRiver = 2.4, Beyond = 0.6;
    private const int RoadSteps = 14;

    public double Width { get; }
    public double Height { get; }
    public IReadOnlyList<MapSign> Signs { get; }
    public IReadOnlyList<Vec2> River { get; }
    /// <summary>Roads as broken lines: each capital to the player, each town to its capital.</summary>
    public IReadOnlyList<IReadOnlyList<Vec2>> Roads { get; }

    public WorldMapSketch(GameWorld w, IReadOnlyDictionary<string, Landmark> lands)
    {
        var s = w.Defs.Diplomacy.World;
        (Width, Height) = (s.Width, s.Height);
        var seed = w.Seed ^ 0x5DEECE66DUL;
        var me = WorldMapRules.PlayerPlace(w.Defs);
        var known = w.Diplomacy.Factions.Concat(w.Diplomacy.Fallen).ToList(); // ruins stay where they were
        var towns = known.SelectMany(f => f.Towns.Select(t => (Faction: f.Id, t.Position))).ToList();
        var places = towns.Select(t => t.Position).Append(me).ToList();
        Roads = known.SelectMany(f => f.Towns.Select(t => Road(t.Position, t.Capital ? me : f.Capital.Position))).ToList();

        // Of some courses the one that keeps farthest from the towns.
        River = Enumerable.Range(0, 24).Select(i => Course(seed, i)).MaxBy(c => c.Min(p => places.Min(q => q.DistanceTo(p))))!;

        var signs = new List<MapSign>();
        // The country goes on beyond the map's edges: a window of another shape shows more of it.
        int across = (int)(Width * Beyond / Cell), down = (int)(Height * Beyond / Cell);
        for (var y = -down; y * Cell < Height * (1 + Beyond); y++)
            for (var x = -across; x * Cell < Width * (1 + Beyond); x++)
            {
                double Draw(ulong salt) => LatticeHash.Unit(x, y, seed + salt);
                var at = new Vec2((x + 0.15 + 0.7 * Draw(1)) * Cell, (y + 0.15 + 0.7 * Draw(2)) * Cell);
                if (places.Any(p => p.DistanceTo(at) < FromTown) || River.Any(p => p.DistanceTo(at) < FromRiver)
                    || Roads.Any(r => r.Any(p => p.DistanceTo(at) < FromRoad))) continue;
                // Near a faction the country is as it likes it, elsewhere woods and hills lie in patches.
                var near = towns.Count == 0 ? default : towns.MinBy(t => t.Position.DistanceTo(at));
                Landmark kind;
                if (towns.Count > 0 && near.Position.DistanceTo(at) < 11 && lands.TryGetValue(near.Faction, out var land))
                {
                    if (Draw(3) > 0.85) continue;
                    kind = land;
                }
                else
                {
                    var patch = Patch(at, seed);
                    if (patch is > 0.42 and < 0.58 || Draw(3) > 0.8) continue;
                    kind = patch > 0.5 ? Landmark.Tree : Landmark.Hill;
                }
                signs.Add(new MapSign(kind, at, 0.8 + 0.4 * Draw(4)));
            }
        Signs = signs.OrderBy(m => m.At.Y).ThenBy(m => m.At.X).ToList(); // the nearer ones over the farther
    }

    /// <summary>A point of the winding road between two places (0 = the first, 1 = the second); the same road both ways.</summary>
    public static Vec2 Along(Vec2 from, Vec2 to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (from.X > to.X || from.X == to.X && from.Y > to.Y) return Along(to, from, 1 - t);
        var way = to - from;
        var aside = new Vec2(-way.Y, way.X);
        var bend = LatticeHash.Unit((long)Math.Round((from.X + to.X) * 16), (long)Math.Round((from.Y + to.Y) * 16), 77) - 0.5;
        return from + way * t + aside * (Math.Sin(t * Math.PI) * bend * 0.24 + Math.Sin(t * Math.PI * 3) * 0.025);
    }

    private static List<Vec2> Road(Vec2 from, Vec2 to) => Enumerable.Range(0, RoadSteps + 1).Select(i => Along(from, to, (double)i / RoadSteps)).ToList();

    /// <summary>How far people on the road have come (0..1) at a time in game days.</summary>
    public static double Progress(Journey j, double days) => Math.Clamp((days - j.StartDay) / Math.Max(1, j.ArrivesDay - j.StartDay), 0, 1);

    public static Vec2 Place(Journey j, double days) => Along(j.From, j.To, Progress(j, days));

    /// <summary>Where the player's embassy is; it takes the same road there and back.</summary>
    public static Vec2 Place(Simulation.World.GameWorld w, Embassy e, double days) =>
        Along(e.Place, Simulation.World.WorldMapRules.PlayerPlace(w.Defs), 1 - Simulation.World.EmbassyRules.Reached(e, days));

    /// <summary>Where an ally's warriors are who go along: from their own capital to the town, and back.</summary>
    public static Vec2? Place(Simulation.World.GameWorld w, Embassy e, AllyForce ally, double days) =>
        w.Diplomacy.Get(ally.Faction) is { } f ? Along(f.Capital.Position, e.Place, Simulation.World.EmbassyRules.Reached(e, days)) : null;

    /// <summary>Days until they arrive, at least one while they are on the road.</summary>
    public static int DaysLeft(Journey j, double days) => Math.Max(1, (int)Math.Ceiling(j.ArrivesDay - days - 1e-9));

    private List<Vec2> Course(ulong seed, int number)
    {
        double Draw(int n) => LatticeHash.Unit(number, n, seed + 9);
        var (top, bottom) = (Draw(0) * Width, Draw(1) * Width);
        var (a, b) = (Draw(2) * Math.Tau, Draw(3) * Math.Tau);
        return Enumerable.Range(-24, 89).Select(i =>
        {
            var t = i / 40.0;
            var x = top + (bottom - top) * t + 4 * Math.Sin(t * 9 + a) + 1.6 * Math.Sin(t * 23 + b);
            return new Vec2(x, t * Height);
        }).ToList();
    }

    private static double Patch(Vec2 at, ulong seed)
    {
        const double size = 17;
        var (x, y) = (at.X / size, at.Y / size);
        var (ix, iy) = ((long)Math.Floor(x), (long)Math.Floor(y));
        var (u, v) = (x - ix, y - iy);
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        double At(long i, long j) => LatticeHash.Unit(i, j, seed + 5);
        return (At(ix, iy) * (1 - u) + At(ix + 1, iy) * u) * (1 - v) + (At(ix, iy + 1) * (1 - u) + At(ix + 1, iy + 1) * u) * v;
    }
}

/// <summary>A name to write at a place of the map: its size, how far from the place it must keep, pixels.</summary>
public readonly record struct MapName(Vec2 At, double Width, double Height, double Gap);

/// <summary>Finds room for the names of a map, so that none lies on another or on a town.</summary>
public static class NamePlacer
{
    /// <summary>The upper left corner for each name, the weightiest first; null = no room, the name is left out.</summary>
    public static List<Vec2?> Place(IReadOnlyList<MapName> names, double width, double height)
    {
        var taken = names.Select(n => (Left: n.At.X - n.Gap, Top: n.At.Y - n.Gap, Right: n.At.X + n.Gap, Bottom: n.At.Y + n.Gap)).ToList();
        var result = new List<Vec2?>();
        foreach (var n in names)
        {
            Vec2? found = null;
            foreach (var at in new Vec2[]
                     {
                         new(n.At.X - n.Width / 2, n.At.Y + n.Gap), new(n.At.X - n.Width / 2, n.At.Y - n.Gap - n.Height),
                         new(n.At.X + n.Gap, n.At.Y - n.Height / 2), new(n.At.X - n.Gap - n.Width, n.At.Y - n.Height / 2),
                     })
            {
                var x = Math.Clamp(at.X, 2, Math.Max(2, width - n.Width - 2)); // near the edge a name moves inwards
                var (right, bottom) = (x + n.Width, at.Y + n.Height);
                if (at.Y < 0 || bottom > height || taken.Any(t => x < t.Right && right > t.Left && at.Y < t.Bottom && bottom > t.Top)) continue;
                taken.Add((x, at.Y, right, bottom));
                found = new Vec2(x, at.Y);
                break;
            }
            result.Add(found);
        }
        return result;
    }
}
