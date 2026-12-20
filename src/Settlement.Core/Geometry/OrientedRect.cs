namespace Settlement.Core.Geometry;

/// <summary>Axis-aligned bounding box.</summary>
public readonly record struct Aabb(double MinX, double MinY, double MaxX, double MaxY)
{
    public bool Overlaps(Aabb o) => MinX < o.MaxX && o.MinX < MaxX && MinY < o.MaxY && o.MinY < MaxY;
    public bool Contains(Vec2 p) => p.X >= MinX && p.X <= MaxX && p.Y >= MinY && p.Y <= MaxY;
}

/// <summary>
/// Rectangle with arbitrary rotation, used for building footprints and road segments.
/// Width runs along the local X axis, Depth along the local Y axis.
/// </summary>
public readonly record struct OrientedRect(Vec2 Center, double Width, double Depth, double Rotation)
{
    /// <summary>
    /// Overlap smaller than this (metres) is ignored, so rectangles that merely touch
    /// or share an edge are not treated as intersecting.
    /// </summary>
    public const double TouchTolerance = 1e-6;

    public Vec2 AxisX => new Vec2(1, 0).Rotated(Rotation);
    public Vec2 AxisY => new Vec2(0, 1).Rotated(Rotation);

    /// <summary>Corners in order: top-left, top-right, bottom-right, bottom-left (local space).</summary>
    public Vec2[] Corners()
    {
        var hx = AxisX * (Width / 2);
        var hy = AxisY * (Depth / 2);
        return
        [
            Center - hx - hy,
            Center + hx - hy,
            Center + hx + hy,
            Center - hx + hy,
        ];
    }

    public Aabb Bounds()
    {
        var c = Corners();
        double minX = c[0].X, maxX = c[0].X, minY = c[0].Y, maxY = c[0].Y;
        for (var i = 1; i < 4; i++)
        {
            minX = Math.Min(minX, c[i].X);
            maxX = Math.Max(maxX, c[i].X);
            minY = Math.Min(minY, c[i].Y);
            maxY = Math.Max(maxY, c[i].Y);
        }
        return new Aabb(minX, minY, maxX, maxY);
    }

    /// <summary>Converts a world point into this rectangle's local frame (centre at origin).</summary>
    public Vec2 ToLocal(Vec2 world)
    {
        var d = world - Center;
        return new Vec2(Vec2.Dot(d, AxisX), Vec2.Dot(d, AxisY));
    }

    public Vec2 ToWorld(Vec2 local) => Center + AxisX * local.X + AxisY * local.Y;

    public bool Contains(Vec2 point)
    {
        var l = ToLocal(point);
        return Math.Abs(l.X) <= Width / 2 && Math.Abs(l.Y) <= Depth / 2;
    }

    /// <summary>Shortest distance between the two rectangles (0 when they touch or overlap).</summary>
    public double GapTo(OrientedRect other)
    {
        if (Intersects(other)) return 0;
        var a = Corners();
        var b = other.Corners();
        var best = double.MaxValue;
        for (var i = 0; i < 4; i++)
        for (var j = 0; j < 4; j++)
        {
            best = Math.Min(best, PointToSegment(a[i], b[j], b[(j + 1) % 4]));
            best = Math.Min(best, PointToSegment(b[i], a[j], a[(j + 1) % 4]));
        }
        return best;
    }

    private static double PointToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var ab = b - a;
        var len2 = Vec2.Dot(ab, ab);
        var t = len2 <= 0 ? 0 : Math.Clamp(Vec2.Dot(p - a, ab) / len2, 0, 1);
        return p.DistanceTo(a + ab * t);
    }

    /// <summary>Separating-axis test. Touching edges do not count as intersection.</summary>
    public bool Intersects(OrientedRect other)
    {
        if (!Bounds().Overlaps(other.Bounds())) return false;

        var a = Corners();
        var b = other.Corners();
        Span<Vec2> axes = [AxisX, AxisY, other.AxisX, other.AxisY];
        foreach (var axis in axes)
        {
            Project(a, axis, out var minA, out var maxA);
            Project(b, axis, out var minB, out var maxB);
            var overlap = Math.Min(maxA, maxB) - Math.Max(minA, minB);
            if (overlap <= TouchTolerance) return false;
        }
        return true;
    }

    private static void Project(Vec2[] corners, Vec2 axis, out double min, out double max)
    {
        min = max = Vec2.Dot(corners[0], axis);
        for (var i = 1; i < corners.Length; i++)
        {
            var p = Vec2.Dot(corners[i], axis);
            if (p < min) min = p;
            if (p > max) max = p;
        }
    }

    /// <summary>Builds a rectangle covering the segment a→b with the given width.</summary>
    public static OrientedRect FromSegment(Vec2 a, Vec2 b, double width)
    {
        var d = b - a;
        var rotation = Math.Atan2(d.Y, d.X);
        return new OrientedRect((a + b) / 2, d.Length, width, rotation);
    }
}
