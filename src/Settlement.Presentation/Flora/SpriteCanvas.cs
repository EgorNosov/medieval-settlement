using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Flora;

/// <summary>
/// A small float RGBA canvas for painting one natural object in the iso view, with two extra
/// channels for later stages: foliage (what turns with the seasons) and up-facing (where snow
/// settles). World points are given in metres relative to the object's foot.
/// </summary>
internal sealed class SpriteCanvas
{
    public readonly int Width;
    public readonly int Height;
    public readonly float[] R, G, B, A, Foliage, Up;
    /// <summary>
    /// Order in which foliage falls (0 = last to go, 1 = first), per leafy clump: a crown thins
    /// clump by clump, not all at once. Written with the foliage.
    /// </summary>
    public readonly float[] Rank;
    /// <summary>Where blossom shows in spring (a share of the foliage pixels).</summary>
    public readonly float[] Bloom;
    /// <summary>Rank given to the foliage painted next (<see cref="Rank"/>).</summary>
    public double CurrentRank;
    /// <summary>Painting the leafless drawing of a tree or bush: crowns become branches and twigs.</summary>
    public bool Bare;
    /// <summary>Canvas pixel of the foot (world origin of the object).</summary>
    public readonly Vec2 Anchor;
    private readonly IsoProjection _iso;
    private readonly double _scale;
    private readonly SunLight _sun;
    private readonly Vec3 _right;
    private readonly Vec3 _up;
    private readonly Vec3 _toViewer;
    private readonly double _flat;

    public SpriteCanvas(int width, int height, Vec2 anchor, IsoProjection iso, double scale, SunLight sun)
    {
        Width = width;
        Height = height;
        Anchor = anchor;
        _iso = iso;
        _scale = scale;
        _sun = sun;
        var n = width * height;
        R = new float[n]; G = new float[n]; B = new float[n]; A = new float[n]; Foliage = new float[n]; Up = new float[n];
        Rank = new float[n]; Bloom = new float[n];
        // Screen axes in the world: right along (1, −1, 0), towards the viewer, and up = right × view.
        _toViewer = iso.ViewDirection;
        _right = new Vec3(1, -1, 0).Normalized();
        _up = Vec3.Cross(_right, _toViewer).Normalized();
        if (_up.Z < 0) _up = -_up;
        _flat = sun.Brightness(new Vec3(0, 0, 1));
    }

    /// <summary>Canvas pixels per metre of a sphere's diameter (true scale of the orthographic view).</summary>
    public double PixelsPerMetre => _iso.PixelsPerMetre * Math.Sqrt(2) * _scale;

    public Vec3 ToViewer => _toViewer;

    /// <summary>Canvas position of a world point (metres from the foot).</summary>
    public Vec2 Project(Vec3 p)
    {
        var s = _iso.Project(p.Ground, p.Z) * _scale;
        return new Vec2(Anchor.X + s.X, Anchor.Y + s.Y);
    }

    /// <summary>Ground point (metres from the foot) under a canvas position.</summary>
    public Vec2 Unproject(double px, double py)
    {
        var u = (px - Anchor.X) / (_iso.PixelsPerMetre * _scale);
        var v = (py - Anchor.Y) / (_iso.PixelsPerMetre * _scale);
        // u = x − y, v = (x + y) / 2.
        return new Vec2((u + 2 * v) / 2, (2 * v - u) / 2);
    }

    /// <summary>World normal of a direction given in screen terms (right, up, towards the viewer).</summary>
    public Vec3 ScreenNormal(double right, double up, double toViewer) =>
        (_right * right + _up * up + _toViewer * toViewer).Normalized();

    /// <summary>Sun light on a normal: 0 = deepest shade .. 1 = full sun.</summary>
    public double Light(Vec3 normal) => (_sun.Brightness(normal) - _sun.Ambient) / (1 - _sun.Ambient);

    /// <summary>Light on flat ground in the same 0..1 terms.</summary>
    public double FlatLight => (_flat - _sun.Ambient) / (1 - _sun.Ambient);

    public void Paint(int x, int y, Rgb c, double alpha, double foliage, double up)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || alpha <= 0) return;
        var i = y * Width + x;
        var a = (float)Math.Clamp(alpha, 0, 1);
        var keep = 1 - a;
        var outA = a + A[i] * keep;
        if (outA <= 0) return;
        // Straight-alpha "over".
        R[i] = (float)((c.R * a + R[i] * A[i] * keep) / outA);
        G[i] = (float)((c.G * a + G[i] * A[i] * keep) / outA);
        B[i] = (float)((c.B * a + B[i] * A[i] * keep) / outA);
        if (foliage > 0) Rank[i] = (float)(CurrentRank * a + Rank[i] * keep);
        Foliage[i] = (float)(foliage * a + Foliage[i] * keep);
        Up[i] = (float)(up * a + Up[i] * keep);
        A[i] = outA;
    }

    /// <summary>
    /// A leafy clump: a (possibly squashed) sphere with a ragged leafy edge, lit by the sun. The
    /// normal leans towards <paramref name="crownCentre"/>'s outward direction, so a crown of
    /// many clumps is lit as one mass.
    /// </summary>
    public void Clump(Vec3 centre, double radius, double squash, Vec3 crownCentre, double crownRadius,
        Func<double, Rgb> ramp, double shade, ulong seed, double leafSize, double rough = 0.22, double foliage = 1)
    {
        var c = Project(centre);
        var rx = radius * PixelsPerMetre;
        var ry = rx * squash;
        var leafPx = Math.Max(1.2, leafSize * PixelsPerMetre);
        var x0 = (int)Math.Floor(c.X - rx - 1);
        var x1 = (int)Math.Ceiling(c.X + rx + 1);
        var y0 = (int)Math.Floor(c.Y - ry - 1);
        var y1 = (int)Math.Ceiling(c.Y + ry + 1);
        var outward = centre - crownCentre;
        var crownBias = crownRadius > 0 ? Math.Min(1, outward.Length / crownRadius) : 0;
        var crownDir = outward.Length > 1e-9 ? outward.Normalized() : new Vec3(0, 0, 1);
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        for (var x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
        {
            var du = (x + 0.5 - c.X) / rx;
            var dv = (y + 0.5 - c.Y) / ry;
            var d2 = du * du + dv * dv;
            if (d2 > 1.05) continue;
            var leaf = Value(x / leafPx, y / leafPx, seed);
            var leaf2 = Value(x / (leafPx * 2.7) + 17, y / (leafPx * 2.7) - 5, seed + 1);
            var edge = 1 - rough * (0.35 + 0.65 * leaf) * (0.6 + 0.8 * leaf2);
            var d = Math.Sqrt(d2);
            if (d > edge) continue;
            var nz = Math.Sqrt(Math.Max(0, 1 - Math.Min(1, d2)));
            var local = ScreenNormal(du, -dv, nz);
            var n = (local * (1 - 0.45 * crownBias) + crownDir * (0.45 * crownBias)).Normalized();
            var t = Light(n);
            t += (leaf - 0.5) * 0.55 + (leaf2 - 0.5) * 0.25;
            t -= shade;
            if (d > edge - 0.12) t -= 0.12; // darker rim separates clumps
            var alpha = Math.Clamp((edge - d) * rx * 0.9, 0, 1);
            Paint(x, y, ramp(t), alpha, foliage, Math.Max(0, n.Z));
        }
    }

    /// <summary>A vertical tapered cylinder (trunk) from z0 to z1 at a ground point.</summary>
    public void Trunk(Vec2 ground, double z0, double z1, double r0, double r1, Rgb colour, double barkNoise, ulong seed,
        Func<int, int, double>? marks = null)
    {
        var a = Project(new Vec3(ground, z0));
        var b = Project(new Vec3(ground, z1));
        var w0 = r0 * PixelsPerMetre;
        var w1 = r1 * PixelsPerMetre;
        var y0 = (int)Math.Floor(b.Y);
        var y1 = (int)Math.Ceiling(a.Y + w0 * 0.5);
        for (var y = Math.Max(0, y0); y <= Math.Min(Height - 1, y1); y++)
        {
            var t = Math.Clamp((a.Y - (y + 0.5)) / Math.Max(1e-6, a.Y - b.Y), 0, 1);
            var half = Math.Max(0.6, w0 + (w1 - w0) * t);
            var cx = a.X + (b.X - a.X) * t;
            for (var x = (int)Math.Floor(cx - half - 1); x <= (int)Math.Ceiling(cx + half + 1); x++)
            {
                var du = (x + 0.5 - cx) / half;
                if (Math.Abs(du) > 1.05) continue;
                // The foot is round: below the base point the trunk ends in a half ellipse.
                if (y + 0.5 > a.Y)
                {
                    var dv = (y + 0.5 - a.Y) / (half * 0.5);
                    if (du * du + dv * dv > 1) continue;
                }
                var n = ScreenNormal(du, 0, Math.Sqrt(Math.Max(0, 1 - du * du)));
                var light = 0.55 + 0.6 * Light(n) - 0.2;
                light += (Value(x / 1.5, y / 5.0, seed) - 0.5) * barkNoise;
                var c = colour;
                if (marks is not null) c = c.Lerp(new Rgb(0.12, 0.1, 0.09), marks(x, y));
                var alpha = Math.Clamp((1.05 - Math.Abs(du)) * half, 0, 1);
                Paint(x, y, (c * light).Clamped(), alpha, 0, 0);
            }
        }
    }

    /// <summary>A stroke between two world points, tapering from w0 to w1 metres; colour by position 0..1.</summary>
    public void Stroke(Vec3 from, Vec3 to, double w0, double w1, Func<double, Rgb> colour, double foliage, double alpha = 1, double minPx = 0.8)
    {
        var a = Project(from);
        var b = Project(to);
        var p0 = Math.Max(minPx, w0 * PixelsPerMetre) / 2;
        var p1 = Math.Max(minPx, w1 * PixelsPerMetre) / 2;
        var r = Math.Max(p0, p1) + 1;
        var ab = b - a;
        var len2 = Math.Max(1e-9, ab.LengthSquared);
        for (var y = (int)Math.Floor(Math.Min(a.Y, b.Y) - r); y <= (int)Math.Ceiling(Math.Max(a.Y, b.Y) + r); y++)
        for (var x = (int)Math.Floor(Math.Min(a.X, b.X) - r); x <= (int)Math.Ceiling(Math.Max(a.X, b.X) + r); x++)
        {
            var p = new Vec2(x + 0.5, y + 0.5);
            var t = Math.Clamp(Vec2.Dot(p - a, ab) / len2, 0, 1);
            var d = p.DistanceTo(a + ab * t);
            var half = p0 + (p1 - p0) * t;
            var cover = Math.Clamp(half - d + 0.5, 0, 1);
            if (cover <= 0) continue;
            Paint(x, y, colour(t), cover * alpha, foliage, 0.3);
        }
    }

    // ----- Solid primitives for placed objects (props): flat facets, boxes, cylinders, blobs -----

    /// <summary>
    /// A flat convex polygon in world metres (from the foot), shaded per pixel by
    /// <paramref name="paint"/>(u, v, light): u along the facet's horizontal, v up it, in metres
    /// from its lowest point; light 0..1 from the sun on its normal. Edges are antialiased.
    /// Facets turned away from the viewer are skipped.
    /// </summary>
    public void Facet(Vec3[] points, Func<double, double, double, Rgb> paint, double alpha = 1, double foliage = 0)
    {
        if (points.Length < 3) return;
        var n = Vec3.Cross(points[1] - points[0], points[2] - points[0]);
        if (n.Length < 1e-12) return;
        n = n.Normalized();
        var facing = Vec3.Dot(n, _toViewer);
        if (Math.Abs(facing) < 1e-6) return;
        if (facing < 0) n = -n; // either winding: the side towards the viewer
        var light = Light(n);
        // Plane basis for (u, v).
        var across = Vec3.Cross(new Vec3(0, 0, 1), n);
        if (across.Length < 1e-6) across = new Vec3(1, -1, 0);
        across = across.Normalized();
        var slope = Vec3.Cross(n, across).Normalized();
        if (slope.Z < 0 || (Math.Abs(slope.Z) < 1e-9 && Vec3.Dot(slope, _up) < 0)) slope = -slope;
        var origin = points.MinBy(p => p.Z);
        // Screen = Project(origin) + e·d for a world offset d; solve for d on the plane per pixel.
        var o2 = Project(origin);
        var e1 = Project(origin + new Vec3(1, 0, 0)) - o2;
        var e2 = Project(origin + new Vec3(0, 1, 0)) - o2;
        var e3 = Project(origin + new Vec3(0, 0, 1)) - o2;
        // Rows: screen x, screen y, plane constraint n·d = 0.
        double[,] m = { { e1.X, e2.X, e3.X }, { e1.Y, e2.Y, e3.Y }, { n.X, n.Y, n.Z } };
        if (!Invert(m, out var inv)) return;
        var pts = points.Select(Project).ToArray();
        // Convex polygon: the sign of its area orients the edge distances (positive inside).
        double area = 0;
        for (var i = 0; i < pts.Length; i++) area += pts[i].X * pts[(i + 1) % pts.Length].Y - pts[(i + 1) % pts.Length].X * pts[i].Y;
        var orient = area >= 0 ? -1.0 : 1.0;
        var minX = (int)Math.Floor(pts.Min(p => p.X)) - 1;
        var maxX = (int)Math.Ceiling(pts.Max(p => p.X)) + 1;
        var minY = (int)Math.Floor(pts.Min(p => p.Y)) - 1;
        var maxY = (int)Math.Ceiling(pts.Max(p => p.Y)) + 1;
        for (var y = Math.Max(0, minY); y <= Math.Min(Height - 1, maxY); y++)
        for (var x = Math.Max(0, minX); x <= Math.Min(Width - 1, maxX); x++)
        {
            var px = x + 0.5;
            var py = y + 0.5;
            // Signed distance to the polygon (positive inside), in pixels.
            var dist = double.MaxValue;
            for (var i = 0; i < pts.Length; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Length];
                var ex = b.X - a.X;
                var ey = b.Y - a.Y;
                var len = Math.Sqrt(ex * ex + ey * ey);
                if (len < 1e-9) continue;
                var d = ((px - a.X) * ey - (py - a.Y) * ex) / len;
                dist = Math.Min(dist, orient * d);
            }
            var cover = Math.Clamp(dist + 0.5, 0, 1);
            if (cover <= 0) continue;
            var sx = px - o2.X;
            var sy = py - o2.Y;
            var dx = inv[0, 0] * sx + inv[0, 1] * sy;
            var dy = inv[1, 0] * sx + inv[1, 1] * sy;
            var dz = inv[2, 0] * sx + inv[2, 1] * sy;
            var d3 = new Vec3(dx, dy, dz);
            Paint(x, y, paint(Vec3.Dot(d3, across), Vec3.Dot(d3, slope), light), alpha * cover, foliage, Math.Max(0, n.Z));
        }
    }

    /// <summary>
    /// A box standing on <paramref name="bottom"/> (centre of its base), turned by
    /// <paramref name="rotation"/> about the vertical; <paramref name="paint"/>(face, u, v, light)
    /// with faces 0..3 = sides (−Y, +X, +Y, −X in its own frame) and 4 = top.
    /// </summary>
    public void Box(Vec3 bottom, double sizeX, double sizeY, double sizeZ, double rotation, Func<int, double, double, double, Rgb> paint, double alpha = 1)
    {
        var cos = Math.Cos(rotation);
        var sin = Math.Sin(rotation);
        Vec3 P(double lx, double ly, double z) => new(bottom.X + lx * cos - ly * sin, bottom.Y + lx * sin + ly * cos, bottom.Z + z);
        var hx = sizeX / 2;
        var hy = sizeY / 2;
        (double X, double Y)[] c = [(-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)];
        var centre = P(0, 0, sizeZ / 2);
        for (var i = 0; i < 4; i++)
        {
            var (ax, ay) = c[i];
            var (bx, by) = c[(i + 1) % 4];
            Vec3[] quad = [P(ax, ay, 0), P(bx, by, 0), P(bx, by, sizeZ), P(ax, ay, sizeZ)];
            if (!Faces(quad, centre)) continue;
            var face = i;
            Facet(quad, (u, v, l) => paint(face, u, v, l), alpha);
        }
        Vec3[] top = [P(-hx, -hy, sizeZ), P(hx, -hy, sizeZ), P(hx, hy, sizeZ), P(-hx, hy, sizeZ)];
        Facet(top, (u, v, l) => paint(4, u, v, l), alpha);
    }

    /// <summary>
    /// A cylinder from <paramref name="from"/> along <paramref name="axis"/> (unit) for
    /// <paramref name="length"/>; <paramref name="paint"/>(cap, around 0..1, along metres, light).
    /// </summary>
    public void Cylinder(Vec3 from, Vec3 axis, double length, double radius, Func<bool, double, double, double, Rgb> paint, int sides = 14, double alpha = 1)
    {
        axis = axis.Normalized();
        var helper = Math.Abs(axis.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
        var a = Vec3.Cross(axis, helper).Normalized();
        var b = Vec3.Cross(axis, a).Normalized();
        var centre = from + axis * (length / 2);
        var ring = new Vec3[sides];
        for (var i = 0; i < sides; i++)
        {
            var t = Math.Tau * i / sides;
            ring[i] = a * (Math.Cos(t) * radius) + b * (Math.Sin(t) * radius);
        }
        for (var i = 0; i < sides; i++)
        {
            var p0 = ring[i];
            var p1 = ring[(i + 1) % sides];
            Vec3[] quad = [from + p0, from + p1, from + p1 + axis * length, from + p0 + axis * length];
            if (!Faces(quad, centre)) continue;
            var around = (double)i / sides;
            Facet(quad, (u, v, l) => paint(false, around, v, l), alpha);
        }
        foreach (var end in new[] { from, from + axis * length })
        {
            var cap = ring.Select(p => end + p).ToArray();
            if (!Faces(cap, centre)) continue;
            Facet(cap, (u, v, l) => paint(true, u, v, l), alpha);
        }
    }

    /// <summary>A smooth lit ellipsoid (sacks, hay, domes): <paramref name="ramp"/>(t) gives the colour for light t.</summary>
    public void Blob(Vec3 centre, double radius, double squash, Func<double, Rgb> ramp, ulong seed, double rough = 0.06, double alpha = 1)
    {
        var c = Project(centre);
        var rx = radius * PixelsPerMetre;
        var ry = rx * Math.Max(0.35, squash * 0.9 + 0.1);
        for (var y = (int)Math.Floor(c.Y - ry - 1); y <= (int)Math.Ceiling(c.Y + ry + 1); y++)
        for (var x = (int)Math.Floor(c.X - rx - 1); x <= (int)Math.Ceiling(c.X + rx + 1); x++)
        {
            var du = (x + 0.5 - c.X) / rx;
            var dv = (y + 0.5 - c.Y) / ry;
            var d = Math.Sqrt(du * du + dv * dv);
            var edge = 1 - rough * Value(x / 2.0, y / 2.0, seed);
            if (d > edge) continue;
            var z = Math.Sqrt(Math.Max(0, 1 - d * d));
            var n = ScreenNormal(du, -dv, z);
            var t = Light(n) * 0.85 + 0.1 + (Value(x / 1.5, y / 1.5, seed + 3) - 0.5) * 0.12;
            Paint(x, y, ramp(t), alpha * Math.Clamp((edge - d) * rx, 0, 1), 0, Math.Max(0, n.Z));
        }
    }

    /// <summary>Whether a polygon of a convex solid with this centre faces the viewer.</summary>
    private bool Faces(Vec3[] polygon, Vec3 solidCentre)
    {
        var n = Vec3.Cross(polygon[1] - polygon[0], polygon[2] - polygon[0]);
        var mid = new Vec3(polygon.Average(p => p.X), polygon.Average(p => p.Y), polygon.Average(p => p.Z));
        if (Vec3.Dot(n, mid - solidCentre) < 0) n = -n;
        return Vec3.Dot(n, _toViewer) > 1e-9;
    }

    private static bool Invert(double[,] m, out double[,] inv)
    {
        inv = new double[3, 3];
        var det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                  + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        if (Math.Abs(det) < 1e-12) return false;
        var k = 1 / det;
        inv[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) * k;
        inv[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) * k;
        inv[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) * k;
        inv[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) * k;
        inv[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) * k;
        inv[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) * k;
        inv[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) * k;
        inv[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) * k;
        inv[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) * k;
        return true;
    }

    /// <summary>A soft blob lying on the ground (moss, lily pads): an ellipse in the view.</summary>
    public void GroundBlob(Vec2 centre, double radius, Func<int, int, double, Rgb?> colour, double alpha, double foliage, ulong seed, double rough = 0.25)
    {
        var c = Project(new Vec3(centre, 0));
        var rx = radius * PixelsPerMetre;
        var ry = rx / 2;
        for (var y = (int)Math.Floor(c.Y - ry - 1); y <= (int)Math.Ceiling(c.Y + ry + 1); y++)
        for (var x = (int)Math.Floor(c.X - rx - 1); x <= (int)Math.Ceiling(c.X + rx + 1); x++)
        {
            var du = (x + 0.5 - c.X) / rx;
            var dv = (y + 0.5 - c.Y) / ry;
            var d = Math.Sqrt(du * du + dv * dv);
            var edge = 1 - rough * Value(x / 2.2, y / 1.4, seed);
            if (d > edge) continue;
            var col = colour(x, y, d);
            if (col is null) continue;
            Paint(x, y, col.Value, alpha * Math.Clamp((edge - d) * rx * 0.7, 0, 1), foliage, 1);
        }
    }

    /// <summary>A dark contour round the opaque shape, so objects read against busy ground.</summary>
    public void Outline(Rgb colour, double strength)
    {
        var add = new float[Width * Height];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            if (A[i] > 0.6) continue;
            var m = 0f;
            if (x > 0) m = Math.Max(m, A[i - 1]);
            if (x < Width - 1) m = Math.Max(m, A[i + 1]);
            if (y > 0) m = Math.Max(m, A[i - Width]);
            if (y < Height - 1) m = Math.Max(m, A[i + Width]);
            add[i] = m;
        }
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            if (add[i] <= 0.6) continue;
            // Behind what is there: only fills transparent pixels.
            var a = (float)(strength * add[i]) * (1 - A[i]);
            var outA = A[i] + a;
            R[i] = (float)((R[i] * A[i] + colour.R * a) / outA);
            G[i] = (float)((G[i] * A[i] + colour.G * a) / outA);
            B[i] = (float)((B[i] * A[i] + colour.B * a) / outA);
            A[i] = outA;
        }
    }

    /// <summary>Smooth value noise 0..1 on a pixel lattice.</summary>
    public static double Value(double x, double y, ulong seed)
    {
        var ix = (long)Math.Floor(x);
        var iy = (long)Math.Floor(y);
        var fx = x - ix;
        var fy = y - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = LatticeHash.Unit(ix, iy, seed);
        var b = LatticeHash.Unit(ix + 1, iy, seed);
        var c = LatticeHash.Unit(ix, iy + 1, seed);
        var d = LatticeHash.Unit(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Bounding box of pixels with any alpha: (x, y, w, h); empty canvas gives a 1×1 box.</summary>
    public (int X, int Y, int W, int H) Bounds(float threshold = 0.01f)
    {
        int x0 = Width, y0 = Height, x1 = -1, y1 = -1;
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            if (A[y * Width + x] <= threshold) continue;
            if (x < x0) x0 = x;
            if (x > x1) x1 = x;
            if (y < y0) y0 = y;
            if (y > y1) y1 = y;
        }
        return x1 < 0 ? (0, 0, 1, 1) : (x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }
}
