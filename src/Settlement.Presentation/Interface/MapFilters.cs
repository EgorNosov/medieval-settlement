using Settlement.Core.Geometry;
using Settlement.Presentation.Iso;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>What the colour of the buildings on the map tells (stage R12d).</summary>
public enum MapFilter { None, Wear, Mood, Stock }

/// <summary>A building under a filter: how well it does, 0 (bad) .. 1 (good), and the number to show.</summary>
public readonly record struct FilterValue(double Good, string Text);

/// <summary>Values of the map filters. Only reads the world.</summary>
public static class MapFilters
{
    /// <summary>A workshop with inputs for this many rounds of work has plenty.</summary>
    public const int PlentyOfRounds = 3;

    /// <summary>Null: the filter says nothing about this building.</summary>
    public static FilterValue? Of(GameWorld w, BuildingId id, MapFilter filter)
    {
        if (filter == MapFilter.None || w.GetState(id) is not { IsComplete: true } state || w.GetBuilding(id) is not { } b) return null;
        switch (filter)
        {
            case MapFilter.Wear:
                // Fields and other bare ground do not wear.
                return w.Defs.Building(b.DefId).Walkable ? null : Share(1 - state.Wear, state.Wear);
            case MapFilter.Mood:
                var people = state.Residents.Select(w.GetSettler).OfType<Simulation.Population.Settler>().ToList();
                if (people.Count == 0) return null;
                var mood = people.Average(s => s.Mood);
                return Share(mood, mood);
            default:
                if (state.Storage is { Capacity: > 0 } store) return Share(1 - (double)store.Total / store.Capacity, (double)store.Total / store.Capacity);
                if (state.Input is not { } input || w.Defs.RecipeFor(b.DefId) is not { Inputs.Count: > 0 } recipe) return null;
                var rounds = recipe.Inputs.Min(i => input.Amount(i.Key) / Math.Max(1, i.Value));
                return new FilterValue(Math.Min(1, (double)rounds / PlentyOfRounds), $"×{rounds}");
        }
    }

    private static FilterValue Share(double good, double shown) => new(Math.Clamp(good, 0, 1), $"{Math.Clamp(shown, 0, 1) * 100:0}%");
}

/// <summary>One mark for several things near each other: how many of each kind.</summary>
public sealed record KindMark(Vec2 At, IReadOnlyList<(string Kind, int Count)> Kinds)
{
    public int Count => Kinds.Sum(k => k.Count);
    public bool Equals(KindMark? other) => other is not null && At == other.At && Kinds.SequenceEqual(other.Kinds);
    public override int GetHashCode() => HashCode.Combine(At, Kinds.Count);
}

/// <summary>Marks that would lie on each other from afar, gathered (stage R12d).</summary>
public static class MarkClusters
{
    /// <summary>
    /// Goes through the points in order: each joins the first group that began within
    /// <paramref name="radius"/> of it or begins its own. A group stands at the middle of its points.
    /// </summary>
    public static List<(Vec2 At, int Count)> Of(IReadOnlyList<Vec2> points, double radius)
    {
        var groups = new List<(Vec2 First, Vec2 Sum, int Count)>();
        foreach (var p in points)
        {
            var at = groups.FindIndex(g => g.First.DistanceTo(p) <= radius);
            if (at < 0) groups.Add((p, p, 1));
            else groups[at] = (groups[at].First, groups[at].Sum + p, groups[at].Count + 1);
        }
        return [.. groups.Select(g => (g.Sum * (1.0 / g.Count), g.Count))];
    }

    /// <summary>The same for points of several kinds: a group tells how many there are of each, in the order they came.</summary>
    public static List<KindMark> OfKinds(IReadOnlyList<(Vec2 At, string Kind)> points, double radius)
    {
        var groups = new List<(Vec2 First, Vec2 Sum, int Count, List<(string Kind, int Count)> Kinds)>();
        foreach (var (at, kind) in points)
        {
            var i = groups.FindIndex(g => g.First.DistanceTo(at) <= radius);
            if (i < 0) groups.Add((at, at, 1, [(kind, 1)]));
            else
            {
                var g = groups[i];
                var k = g.Kinds.FindIndex(x => x.Kind == kind);
                if (k < 0) g.Kinds.Add((kind, 1));
                else g.Kinds[k] = (kind, g.Kinds[k].Count + 1);
                groups[i] = g with { Sum = g.Sum + at, Count = g.Count + 1 };
            }
        }
        return [.. groups.Select(g => new KindMark(g.Sum * (1.0 / g.Count), g.Kinds))];
    }
}

/// <summary>The whole map as a small diamond, seen from the same side as the world (stage R12d).</summary>
public sealed class MinimapProjection
{
    private readonly IsoProjection _iso;
    private readonly double _left;

    public MinimapProjection(double worldWidth, double worldHeight, double width)
    {
        _iso = new IsoProjection(width / (worldWidth + worldHeight));
        _left = worldHeight * _iso.PixelsPerMetre;
        (WorldWidth, WorldHeight, Width, Height) = (worldWidth, worldHeight, width, width / 2);
    }

    public double WorldWidth { get; }
    public double WorldHeight { get; }
    public double Width { get; }
    public double Height { get; }

    /// <summary>Pixels of a metre along a ground axis across the screen.</summary>
    public double Scale => _iso.PixelsPerMetre;

    public Vec2 ToMap(Vec2 world) => _iso.Project(world) + new Vec2(_left, 0);

    /// <summary>The place under a point of the small map, kept on the ground.</summary>
    public Vec2 ToWorld(Vec2 map)
    {
        var p = _iso.Unproject(map - new Vec2(_left, 0));
        return new Vec2(Math.Clamp(p.X, 0, WorldWidth), Math.Clamp(p.Y, 0, WorldHeight));
    }
}
