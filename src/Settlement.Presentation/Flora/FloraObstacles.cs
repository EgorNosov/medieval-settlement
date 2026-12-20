using Settlement.Core.Geometry;
using Settlement.Presentation.Roads;

namespace Settlement.Presentation.Flora;

/// <summary>
/// Where plants must not be drawn: building footprints and roads (with their junction squares).
/// Shapes are bucketed on a coarse grid, so a test looks only at the shapes near the point.
/// </summary>
public sealed class FloraObstacles
{
    private const double Bucket = 8;
    /// <summary>Largest clearance a query may ask for; shapes are bucketed with this margin.</summary>
    public const double MaxClearance = 3;

    private readonly List<OrientedRect> _rects = [];
    private readonly List<(Vec2 A, Vec2 B, double HalfWidth)> _segments = [];
    private readonly List<(Vec2 C, double R)> _discs = [];
    // Bucket key → indices into the shape list of that kind.
    private readonly Dictionary<long, List<int>> _rectBuckets = [];
    private readonly Dictionary<long, List<int>> _segmentBuckets = [];
    private readonly Dictionary<long, List<int>> _discBuckets = [];

    public static readonly FloraObstacles None = new([], null);

    public FloraObstacles(IEnumerable<OrientedRect> footprints, RoadNetworkShape? roads)
    {
        foreach (var f in footprints)
        {
            var b = f.Bounds();
            Add(_rectBuckets, _rects.Count, b.MinX, b.MinY, b.MaxX, b.MaxY);
            _rects.Add(f);
        }
        if (roads is null) return;
        foreach (var path in roads.Paths)
        {
            var half = path.Width / 2;
            for (var i = 1; i < path.Points.Count; i++)
            {
                var a = path.Points[i - 1];
                var c = path.Points[i];
                Add(_segmentBuckets, _segments.Count, Math.Min(a.X, c.X) - half, Math.Min(a.Y, c.Y) - half,
                    Math.Max(a.X, c.X) + half, Math.Max(a.Y, c.Y) + half);
                _segments.Add((a, c, half));
            }
        }
        foreach (var j in roads.Junctions)
        {
            Add(_discBuckets, _discs.Count, j.Centre.X - j.Radius, j.Centre.Y - j.Radius, j.Centre.X + j.Radius, j.Centre.Y + j.Radius);
            _discs.Add((j.Centre, j.Radius));
        }
    }

    public int ShapeCount => _rects.Count + _segments.Count + _discs.Count;

    /// <summary>Whether a point is within <paramref name="clearance"/> metres of a building or a road.</summary>
    public bool IsBlocked(Vec2 p, double clearance)
    {
        clearance = Math.Min(clearance, MaxClearance);
        var key = Key((long)Math.Floor(p.X / Bucket), (long)Math.Floor(p.Y / Bucket));
        if (_rectBuckets.TryGetValue(key, out var rects))
            foreach (var i in rects)
                if (RoadPaving.Distance(_rects[i], p) <= clearance) return true;
        if (_segmentBuckets.TryGetValue(key, out var segments))
            foreach (var i in segments)
            {
                var (a, b, half) = _segments[i];
                if (DistanceToSegment(p, a, b) <= half + clearance) return true;
            }
        if (_discBuckets.TryGetValue(key, out var discs))
            foreach (var i in discs)
                if (p.DistanceTo(_discs[i].C) <= _discs[i].R + clearance) return true;
        return false;
    }

    private static void Add(Dictionary<long, List<int>> buckets, int id, double minX, double minY, double maxX, double maxY)
    {
        var x0 = (long)Math.Floor((minX - MaxClearance) / Bucket);
        var y0 = (long)Math.Floor((minY - MaxClearance) / Bucket);
        var x1 = (long)Math.Floor((maxX + MaxClearance) / Bucket);
        var y1 = (long)Math.Floor((maxY + MaxClearance) / Bucket);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var key = Key(x, y);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
            list.Add(id);
        }
    }

    private static long Key(long x, long y) => (x << 32) ^ (y & 0xFFFFFFFF);

    private static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var ab = b - a;
        var len2 = ab.X * ab.X + ab.Y * ab.Y;
        var t = len2 <= 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2, 0, 1);
        return p.DistanceTo(a + ab * t);
    }
}
