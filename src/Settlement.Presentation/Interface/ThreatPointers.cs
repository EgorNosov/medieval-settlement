using Settlement.Core.Geometry;

namespace Settlement.Presentation.Interface;

/// <summary>A rectangle of the screen in interface pixels.</summary>
public readonly record struct ScreenArea(double X0, double Y0, double X1, double Y1)
{
    public Vec2 Centre => new((X0 + X1) / 2, (Y0 + Y1) / 2);
    public bool Contains(Vec2 p) => p.X >= X0 && p.X <= X1 && p.Y >= Y0 && p.Y <= Y1;
    public ScreenArea Grown(double by) => new(X0 - by, Y0 - by, X1 + by, Y1 + by);
}

/// <summary>An enemy on the screen: its band and where it is drawn (may be far outside the screen).</summary>
public readonly record struct ThreatSpot(int Band, int Enemy, Vec2 At);

/// <summary>An arrow at the edge of the screen: where it stands, which way it points, and the band's member it leads to.</summary>
public readonly record struct ThreatPointer(int Band, int Enemy, int Count, Vec2 At, Vec2 Direction);

/// <summary>
/// Arrows to the bands of enemies the player does not see: one per band, at the edge of the screen,
/// clear of the panels and of each other. Pure function.
/// </summary>
public static class ThreatPointers
{
    /// <param name="screen">The whole screen.</param>
    /// <param name="panels">What covers it: enemies behind a panel are not seen, and arrows keep off panels.</param>
    /// <param name="size">Half the size of an arrow.</param>
    public static IReadOnlyList<ThreatPointer> Place(ScreenArea screen, IReadOnlyList<ScreenArea> panels, IReadOnlyList<ThreatSpot> enemies, double size)
    {
        var result = new List<ThreatPointer>();
        var taken = panels.Select(p => p.Grown(size)).ToList();
        var centre = screen.Centre;
        foreach (var band in enemies.GroupBy(e => e.Band).OrderBy(b => b.Key))
        {
            if (band.Any(e => screen.Contains(e.At) && !panels.Any(p => p.Contains(e.At)))) continue;
            var nearest = band.OrderBy(e => e.At.DistanceTo(centre)).ThenBy(e => e.Enemy).First();
            if (Edge(screen.Grown(-size), taken, nearest.At, size) is not { } at) continue;
            var way = nearest.At - at;
            result.Add(new(band.Key, nearest.Enemy, band.Count(), at, way.Length < 1e-6 ? new Vec2(1, 0) : way * (1 / way.Length)));
            taken.Add(new ScreenArea(at.X, at.Y, at.X, at.Y).Grown(size * 2));
        }
        return result;
    }

    /// <summary>The free place furthest from the middle on the way to the target; null = all of the way is covered.</summary>
    private static Vec2? Edge(ScreenArea room, List<ScreenArea> taken, Vec2 target, double size)
    {
        var centre = room.Centre;
        var way = target - centre;
        if (way.Length < 1e-6 || room.X1 <= room.X0 || room.Y1 <= room.Y0) return null;
        var reach = Math.Min(1, Math.Min(
            Math.Abs(way.X) < 1e-9 ? double.PositiveInfinity : (room.X1 - room.X0) / 2 / Math.Abs(way.X),
            Math.Abs(way.Y) < 1e-9 ? double.PositiveInfinity : (room.Y1 - room.Y0) / 2 / Math.Abs(way.Y)));
        var steps = (int)Math.Ceiling(way.Length * reach / (size / 2));
        for (var i = steps; i > 0; i--)
        {
            var p = centre + way * (reach * i / steps);
            if (!taken.Any(t => t.Contains(p))) return p;
        }
        return null;
    }
}
