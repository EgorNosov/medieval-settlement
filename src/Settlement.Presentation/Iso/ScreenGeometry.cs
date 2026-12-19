using Settlement.Core.Geometry;

namespace Settlement.Presentation.Iso;

/// <summary>Small 2D helpers for screen-space shapes (silhouettes and picking).</summary>
public static class ScreenGeometry
{
    /// <summary>Convex hull with every turn the same way (Andrew's monotone chain); see <see cref="ConvexContains"/>.</summary>
    public static Vec2[] ConvexHull(IEnumerable<Vec2> points)
    {
        var p = points.Distinct().OrderBy(v => v.X).ThenBy(v => v.Y).ToArray();
        if (p.Length < 3) return p;
        var hull = new Vec2[p.Length * 2];
        var k = 0;
        for (var i = 0; i < p.Length; i++)
        {
            while (k >= 2 && Cross(hull[k - 2], hull[k - 1], p[i]) <= 0) k--;
            hull[k++] = p[i];
        }
        for (int i = p.Length - 2, t = k + 1; i >= 0; i--)
        {
            while (k >= t && Cross(hull[k - 2], hull[k - 1], p[i]) <= 0) k--;
            hull[k++] = p[i];
        }
        return hull[..(k - 1)];
    }

    /// <summary>Whether a point lies inside or on a convex polygon from <see cref="ConvexHull"/>.</summary>
    public static bool ConvexContains(IReadOnlyList<Vec2> hull, Vec2 point)
    {
        if (hull.Count < 3) return false;
        for (var i = 0; i < hull.Count; i++)
            if (Cross(hull[i], hull[(i + 1) % hull.Count], point) < -1e-9) return false;
        return true;
    }

    private static double Cross(Vec2 o, Vec2 a, Vec2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
}
