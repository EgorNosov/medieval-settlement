using Settlement.Core.Geometry;

namespace Settlement.Presentation.Roads;

/// <summary>A straight road as the simulation stores it.</summary>
public readonly record struct RoadSegment(int Id, Vec2 Start, Vec2 End, double Width);

/// <summary>
/// A drawn stretch of road between two junctions or ends: a smooth polyline with the paving
/// share (1 = cobbles, 0 = dirt) at each point. Caps round off dead ends.
/// </summary>
public sealed record RoadPath(IReadOnlyList<Vec2> Points, IReadOnlyList<double> Paved, double Width, bool CapStart, bool CapEnd);

/// <summary>A place where three or more roads meet: drawn as a small open square.</summary>
public sealed record RoadJunction(Vec2 Centre, double Radius, double Paved, int Degree);

/// <summary>
/// Turns loose straight segments into a road network for drawing: ends that meet are joined,
/// a road ending on another splits it (T-junction), crossing roads meet in a junction, and
/// chains of segments become one smooth path with rounded corners. Deterministic: the result
/// depends only on the segments (taken in id order) and the look.
/// </summary>
public sealed class RoadNetworkShape
{
    private const double Epsilon = 1e-6;
    /// <summary>Longest step between path points, so paving can change gradually along a long straight road.</summary>
    public const double MaxStep = 2.0;

    private RoadNetworkShape(List<Vec2> nodes, int[] degrees, List<RoadPath> paths, List<RoadJunction> junctions)
    {
        Nodes = nodes;
        Degrees = degrees;
        Paths = paths;
        Junctions = junctions;
    }

    public IReadOnlyList<Vec2> Nodes { get; }
    /// <summary>Number of road edges at each node.</summary>
    public IReadOnlyList<int> Degrees { get; }
    public IReadOnlyList<RoadPath> Paths { get; }
    public IReadOnlyList<RoadJunction> Junctions { get; }

    public static RoadNetworkShape Build(IEnumerable<RoadSegment> segments, RoadLook look, Func<Vec2, double>? paving = null)
    {
        paving ??= _ => 0;
        var segs = segments.Where(s => s.Start.DistanceTo(s.End) > Epsilon).OrderBy(s => s.Id).ToList();
        var splits = segs.Select(_ => new List<(double T, Vec2 P)>()).ToList();
        // Endpoints that end on another road's side: (segment, end) → point on that road.
        var forced = new Dictionary<(int Segment, int End), Vec2>();

        for (var i = 0; i < segs.Count; i++)
        for (var j = i + 1; j < segs.Count; j++)
            if (Cross(segs[i], segs[j]) is { } hit)
            {
                splits[i].Add((hit.Ti, hit.P));
                splits[j].Add((hit.Tj, hit.P));
            }

        for (var i = 0; i < segs.Count; i++)
        for (var j = 0; j < segs.Count; j++)
        {
            if (i == j) continue;
            for (var end = 0; end < 2; end++)
            {
                var e = end == 0 ? segs[j].Start : segs[j].End;
                var merge = MergeDistance(segs[i], segs[j], look);
                if (e.DistanceTo(segs[i].Start) <= merge || e.DistanceTo(segs[i].End) <= merge) continue;
                var (t, p) = Project(segs[i], e);
                if (t <= Epsilon || t >= 1 - Epsilon) continue;
                if (e.DistanceTo(p) > segs[i].Width / 2 + look.JoinTolerance) continue;
                if (forced.ContainsKey((j, end))) continue; // already joined to an earlier road
                forced[(j, end)] = p;
                splits[i].Add((t, p));
            }
        }

        // Nodes: split points first (so a T-junction keeps the through road straight), then ends.
        var nodes = new List<Vec2>();
        var mergeTolerance = Math.Max(look.JoinTolerance, segs.Count == 0 ? 0 : segs.Min(s => s.Width) / 2);
        int NodeAt(Vec2 p)
        {
            for (var n = 0; n < nodes.Count; n++)
                if (nodes[n].DistanceTo(p) <= mergeTolerance) return n;
            nodes.Add(p);
            return nodes.Count - 1;
        }
        var splitNodes = new List<List<(double T, int Node)>>();
        for (var i = 0; i < segs.Count; i++)
            splitNodes.Add(splits[i].OrderBy(s => s.T).Select(s => (s.T, NodeAt(s.P))).ToList());
        var endNodes = new (int A, int B)[segs.Count];
        for (var i = 0; i < segs.Count; i++)
        {
            var a = NodeAt(forced.TryGetValue((i, 0), out var fa) ? fa : segs[i].Start);
            var b = NodeAt(forced.TryGetValue((i, 1), out var fb) ? fb : segs[i].End);
            endNodes[i] = (a, b);
        }

        // Edges between consecutive nodes along each segment.
        var edges = new List<(int A, int B, double Width)>();
        var seen = new HashSet<(int, int)>();
        for (var i = 0; i < segs.Count; i++)
        {
            var chain = new List<int> { endNodes[i].A };
            chain.AddRange(splitNodes[i].Select(s => s.Node));
            chain.Add(endNodes[i].B);
            for (var k = 0; k + 1 < chain.Count; k++)
            {
                var (a, b) = (chain[k], chain[k + 1]);
                if (a == b || !seen.Add((Math.Min(a, b), Math.Max(a, b)))) continue;
                edges.Add((a, b, segs[i].Width));
            }
        }

        var incident = nodes.Select(_ => new List<int>()).ToArray();
        for (var e = 0; e < edges.Count; e++)
        {
            incident[edges[e].A].Add(e);
            incident[edges[e].B].Add(e);
        }
        var degrees = incident.Select(l => l.Count).ToArray();

        var paths = new List<RoadPath>();
        var used = new bool[edges.Count];
        void Walk(int start, int firstEdge)
        {
            var points = new List<Vec2> { nodes[start] };
            var width = 0.0;
            var current = start;
            var edge = firstEdge;
            while (true)
            {
                used[edge] = true;
                width = Math.Max(width, edges[edge].Width);
                var next = edges[edge].A == current ? edges[edge].B : edges[edge].A;
                points.Add(nodes[next]);
                current = next;
                if (degrees[current] != 2 || current == start) break;
                var other = incident[current].FirstOrDefault(x => !used[x], -1);
                if (other < 0) break;
                edge = other;
            }
            var smooth = Densify(Smooth(points, look.TurnRadius), MaxStep);
            paths.Add(new RoadPath(smooth, smooth.Select(paving).ToList(), width,
                degrees[start] == 1, degrees[current] == 1));
        }
        for (var n = 0; n < nodes.Count; n++)
            if (degrees[n] != 2)
                foreach (var e in incident[n])
                    if (!used[e]) Walk(n, e);
        // Closed loops have only degree-2 nodes.
        for (var e = 0; e < edges.Count; e++)
            if (!used[e]) Walk(edges[e].A, e);

        var junctions = new List<RoadJunction>();
        for (var n = 0; n < nodes.Count; n++)
        {
            if (degrees[n] < 3) continue;
            var width = incident[n].Max(e => edges[e].Width);
            junctions.Add(new RoadJunction(nodes[n], width / 2 * look.JunctionScale, paving(nodes[n]), degrees[n]));
        }
        return new RoadNetworkShape(nodes, degrees, paths, junctions);
    }

    /// <summary>Ends of two roads closer than this are one node.</summary>
    private static double MergeDistance(RoadSegment a, RoadSegment b, RoadLook look) =>
        Math.Max(look.JoinTolerance, Math.Min(a.Width, b.Width) / 2);

    /// <summary>Rounds every corner of a polyline with a quadratic curve of up to <paramref name="radius"/> metres.</summary>
    public static List<Vec2> Smooth(IReadOnlyList<Vec2> points, double radius)
    {
        var result = new List<Vec2> { points[0] };
        for (var i = 1; i < points.Count - 1; i++)
        {
            var (a, b, c) = (points[i - 1], points[i], points[i + 1]);
            var ab = a - b;
            var cb = c - b;
            var r = Math.Min(radius, Math.Min(ab.Length, cb.Length) / 2);
            var cos = Vec2.Dot(ab.Normalized(), cb.Normalized());
            var turn = Math.PI - Math.Acos(Math.Clamp(cos, -1, 1));
            if (r < Epsilon || turn < 0.05)
            {
                result.Add(b);
                continue;
            }
            var p0 = b + ab.Normalized() * r;
            var p1 = b + cb.Normalized() * r;
            var steps = Math.Clamp((int)Math.Ceiling(turn / (Math.PI / 12)), 2, 8);
            for (var s = 0; s <= steps; s++)
            {
                var t = (double)s / steps;
                result.Add(p0 * ((1 - t) * (1 - t)) + b * (2 * (1 - t) * t) + p1 * (t * t));
            }
        }
        result.Add(points[^1]); // a closed loop keeps its start point sharp: loops are rare and short
        return result;
    }

    /// <summary>Inserts points so no step is longer than <paramref name="step"/>.</summary>
    public static List<Vec2> Densify(IReadOnlyList<Vec2> points, double step)
    {
        var result = new List<Vec2> { points[0] };
        for (var i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / step));
            for (var k = 1; k <= n; k++) result.Add(a + (b - a) * ((double)k / n));
        }
        return result;
    }

    private static (double T, Vec2 P) Project(RoadSegment s, Vec2 p)
    {
        var d = s.End - s.Start;
        var t = Math.Clamp(Vec2.Dot(p - s.Start, d) / d.LengthSquared, 0, 1);
        return (t, s.Start + d * t);
    }

    /// <summary>Proper crossing of two segments away from their ends.</summary>
    private static (double Ti, double Tj, Vec2 P)? Cross(RoadSegment a, RoadSegment b)
    {
        var r = a.End - a.Start;
        var s = b.End - b.Start;
        var denom = r.X * s.Y - r.Y * s.X;
        if (Math.Abs(denom) < Epsilon) return null;
        var q = b.Start - a.Start;
        var t = (q.X * s.Y - q.Y * s.X) / denom;
        var u = (q.X * r.Y - q.Y * r.X) / denom;
        // Crossings close to an end are joins, handled by end merging and T-junctions.
        var ta = a.Width / r.Length;
        var tb = b.Width / s.Length;
        if (t <= ta || t >= 1 - ta || u <= tb || u >= 1 - tb) return null;
        return (t, u, a.Start + r * t);
    }
}

/// <summary>Where roads are cobbled: close to buildings (inside the settlement), fading to dirt outside.</summary>
public static class RoadPaving
{
    /// <summary>Paving share at a point from the distance to the nearest footprint.</summary>
    public static Func<Vec2, double> NearFootprints(IReadOnlyList<OrientedRect> footprints, RoadLook look) => p =>
    {
        if (footprints.Count == 0) return 0;
        var nearest = double.MaxValue;
        foreach (var f in footprints) nearest = Math.Min(nearest, Distance(f, p));
        var t = Math.Clamp((nearest - look.PavedRadius) / look.PavedFade, 0, 1);
        return 1 - t * t * (3 - 2 * t);
    };

    /// <summary>Distance from a point to a rectangle (0 inside).</summary>
    public static double Distance(OrientedRect rect, Vec2 p)
    {
        var local = rect.ToLocal(p);
        var dx = Math.Max(0, Math.Abs(local.X) - rect.Width / 2);
        var dy = Math.Max(0, Math.Abs(local.Y) - rect.Depth / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>Helps the road tool join roads: a point near a road end or side moves onto it.</summary>
public static class RoadSnapping
{
    public static Vec2 Snap(Vec2 p, IEnumerable<RoadSegment> roads, double radius)
    {
        Vec2? bestEnd = null;
        var bestEndDistance = radius;
        Vec2? bestSide = null;
        var bestSideDistance = radius;
        foreach (var r in roads.OrderBy(r => r.Id))
        {
            foreach (var e in new[] { r.Start, r.End })
            {
                var d = e.DistanceTo(p);
                if (d <= bestEndDistance) { bestEnd = e; bestEndDistance = d; }
            }
            var dir = r.End - r.Start;
            if (dir.LengthSquared < 1e-12) continue;
            var t = Math.Clamp(Vec2.Dot(p - r.Start, dir) / dir.LengthSquared, 0, 1);
            var q = r.Start + dir * t;
            var ds = q.DistanceTo(p);
            if (ds < bestSideDistance) { bestSide = q; bestSideDistance = ds; }
        }
        return bestEnd ?? bestSide ?? p;
    }
}
