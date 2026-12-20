using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.People;

/// <summary>One painted layer of a figure, cropped: straight RGBA8 and the anchor inside it (pixels).</summary>
internal sealed record PaintedSprite(int Width, int Height, byte[] Rgba, double AnchorX, double AnchorY)
{
    public static readonly PaintedSprite Empty = new(0, 0, [], 0, 0);
    public bool IsEmpty => Width == 0;
}

/// <summary>
/// Paints solid primitives (spheres, ellipsoids, boxes and swept capsules) seen through the iso
/// projection, with a depth buffer, sun shading and supersampling. A layer can be clipped by the
/// depth of an earlier one (the body), so clothes, hair and tools are hidden where the body is in
/// front of them, and the layers still line up when drawn on top of each other.
/// </summary>
internal sealed class FigureRaster
{
    public readonly int Width, Height, Supersample;
    /// <summary>Sample position of the world origin (the point between the feet).</summary>
    public readonly Vec2 Anchor;
    public readonly float[] Depth, R, G, B;
    private readonly IsoProjection _iso;
    private readonly SunLight _sun;
    private readonly double _k;
    private readonly Vec3 _view;
    private readonly double _spherePx;
    private float[]? _clip;
    private double _clipTolerance;
    private float[]? _clip2;
    private double _clip2Tolerance;
    // Samples written since the last clear (only they are cleared and resolved).
    private int _dirtyX0, _dirtyY0, _dirtyX1 = -1, _dirtyY1 = -1;
    private float[]? _alpha, _rgb;

    /// <param name="scale">Atlas pixels per projected pixel.</param>
    public FigureRaster(int width, int height, Vec2 anchor, IsoProjection iso, SunLight sun, int scale, int supersample)
    {
        Supersample = supersample;
        Width = width * supersample;
        Height = height * supersample;
        Anchor = anchor * supersample;
        _iso = iso;
        _sun = sun;
        _k = scale * supersample;
        _view = iso.ViewDirection;
        _spherePx = iso.PixelsPerMetre * Math.Sqrt(2) * _k;
        var n = Width * Height;
        Depth = new float[n]; R = new float[n]; G = new float[n]; B = new float[n];
        Clear();
    }

    public void Clear()
    {
        if (_dirtyX1 < 0) Array.Fill(Depth, float.NegativeInfinity);
        else
            for (var y = _dirtyY0; y <= _dirtyY1; y++)
                Array.Fill(Depth, float.NegativeInfinity, y * Width + _dirtyX0, _dirtyX1 - _dirtyX0 + 1);
        _dirtyX0 = Width; _dirtyY0 = Height; _dirtyX1 = 0; _dirtyY1 = 0;
        _clip = null;
        _clip2 = null;
    }

    /// <summary>Copies the depth of what is painted now (to clip later layers by).</summary>
    public void CopyDepthTo(float[] target)
    {
        Array.Fill(target, float.NegativeInfinity);
        if (_dirtyX1 < _dirtyX0) return;
        for (var y = _dirtyY0; y <= _dirtyY1; y++)
            Array.Copy(Depth, y * Width + _dirtyX0, target, y * Width + _dirtyX0, _dirtyX1 - _dirtyX0 + 1);
    }

    /// <summary>Only paint where this layer is not behind <paramref name="depth"/> by more than <paramref name="tolerance"/> metres (positive = must be that far in front).</summary>
    public void ClipBy(float[] depth, double tolerance) { _clip = depth; _clipTolerance = tolerance; }
    public void ClipAlsoBy(float[] depth, double tolerance) { _clip2 = depth; _clip2Tolerance = tolerance; }

    /// <summary>Sample position of a world point.</summary>
    public Vec2 Project(Vec3 p)
    {
        var s = _iso.Project(p.Ground, p.Z);
        return new Vec2(Anchor.X + s.X * _k, Anchor.Y + s.Y * _k);
    }

    /// <summary>Final-pixel offset of a world point from the anchor (for head and hand positions).</summary>
    public Vec2 Offset(Vec3 p)
    {
        var s = _iso.Project(p.Ground, p.Z);
        return new Vec2(s.X * _k / Supersample, s.Y * _k / Supersample);
    }

    private Vec3 RayOrigin(int x, int y)
    {
        var sx = (x + 0.5 - Anchor.X) / _k;
        var sy = (y + 0.5 - Anchor.Y) / _k;
        var g = _iso.Unproject(new Vec2(sx, sy));
        return new Vec3(g.X, g.Y, 0);
    }

    private (int X0, int Y0, int X1, int Y1) Box(Vec3 centre, double radius)
    {
        var c = Project(centre);
        var r = radius * _spherePx + 1;
        return (Math.Max(0, (int)Math.Floor(c.X - r)), Math.Max(0, (int)Math.Floor(c.Y - r)),
            Math.Min(Width - 1, (int)Math.Ceiling(c.X + r)), Math.Min(Height - 1, (int)Math.Ceiling(c.Y + r)));
    }

    private void Write(int i, double t, Vec3 normal, Vec3 point, Rgb colour)
    {
        if (t <= Depth[i]) return;
        if (_clip is { } clip && t < clip[i] + _clipTolerance) return;
        if (_clip2 is { } clip2 && t < clip2[i] + _clip2Tolerance) return;
        Depth[i] = (float)t;
        var x = i % Width;
        var y = i / Width;
        if (x < _dirtyX0) _dirtyX0 = x;
        if (x > _dirtyX1) _dirtyX1 = x;
        if (y < _dirtyY0) _dirtyY0 = y;
        if (y > _dirtyY1) _dirtyY1 = y;
        // Sun on 0..1, lifted so the shaded side keeps its colour (layers are multiplied by it later).
        var light = 0.68 + 0.44 * (_sun.Brightness(normal) - _sun.Ambient) / (1 - _sun.Ambient);
        // A little darker towards the ground: feet and hems read as standing in the scene.
        var ao = 0.86 + 0.14 * Math.Clamp(point.Z / 1.4, 0, 1);
        var c = colour * (light * ao);
        R[i] = (float)c.R; G[i] = (float)c.G; B[i] = (float)c.B;
    }

    public void Sphere(Vec3 c, double r, Rgb colour)
    {
        if (r <= 0) return;
        var (x0, y0, x1, y1) = Box(c, r);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var o = RayOrigin(x, y) - c;
            var b = Vec3.Dot(o, _view);
            var disc = b * b - (Vec3.Dot(o, o) - r * r);
            if (disc < 0) continue;
            var t = -b + Math.Sqrt(disc);
            var p = o + _view * t;
            Write(y * Width + x, t, p * (1 / r), p + c, colour);
        }
    }

    /// <summary>Ellipsoid with three perpendicular semi-axes (vectors; their lengths are the radii).</summary>
    public void Ellipsoid(Vec3 c, Vec3 a1, Vec3 a2, Vec3 a3, Rgb colour)
    {
        var r1 = a1.Length; var r2 = a2.Length; var r3 = a3.Length;
        if (r1 <= 0 || r2 <= 0 || r3 <= 0) return;
        var u1 = a1 * (1 / r1); var u2 = a2 * (1 / r2); var u3 = a3 * (1 / r3);
        var d1 = Vec3.Dot(_view, u1) / r1; var d2 = Vec3.Dot(_view, u2) / r2; var d3 = Vec3.Dot(_view, u3) / r3;
        var a = d1 * d1 + d2 * d2 + d3 * d3;
        var (x0, y0, x1, y1) = Box(c, Math.Max(r1, Math.Max(r2, r3)));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var o = RayOrigin(x, y) - c;
            var o1 = Vec3.Dot(o, u1) / r1; var o2 = Vec3.Dot(o, u2) / r2; var o3 = Vec3.Dot(o, u3) / r3;
            var b = o1 * d1 + o2 * d2 + o3 * d3;
            var cc = o1 * o1 + o2 * o2 + o3 * o3 - 1;
            var disc = b * b - a * cc;
            if (disc < 0) continue;
            var t = (-b + Math.Sqrt(disc)) / a;
            var l1 = o1 + d1 * t; var l2 = o2 + d2 * t; var l3 = o3 + d3 * t;
            var n = (u1 * (l1 / r1) + u2 * (l2 / r2) + u3 * (l3 / r3)).Normalized();
            Write(y * Width + x, t, n, o + _view * t + c, colour);
        }
    }

    /// <summary>Box with perpendicular unit axes and half sizes.</summary>
    public void Box(Vec3 c, Vec3 u1, double e1, Vec3 u2, double e2, Vec3 u3, double e3, Rgb colour)
    {
        if (e1 <= 0 || e2 <= 0 || e3 <= 0) return;
        Span<Vec3> axes = [u1.Normalized(), u2.Normalized(), u3.Normalized()];
        Span<double> ext = [e1, e2, e3];
        var (x0, y0, x1, y1) = Box(c, Math.Sqrt(e1 * e1 + e2 * e2 + e3 * e3));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var o = RayOrigin(x, y) - c;
            double tMin = double.NegativeInfinity, tMax = double.PositiveInfinity;
            var exitAxis = 0;
            var hit = true;
            for (var k = 0; k < 3; k++)
            {
                var oo = Vec3.Dot(o, axes[k]);
                var dd = Vec3.Dot(_view, axes[k]);
                if (Math.Abs(dd) < 1e-9)
                {
                    if (Math.Abs(oo) > ext[k]) { hit = false; break; }
                    continue;
                }
                var t1 = (-ext[k] - oo) / dd;
                var t2 = (ext[k] - oo) / dd;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tMin = Math.Max(tMin, t1);
                if (t2 < tMax) { tMax = t2; exitAxis = k; }
                if (tMin > tMax) { hit = false; break; }
            }
            if (!hit || double.IsInfinity(tMax)) continue;
            var normal = axes[exitAxis] * Math.Sign(Vec3.Dot(_view, axes[exitAxis]));
            Write(y * Width + x, tMax, normal, o + _view * tMax + c, colour);
        }
    }

    /// <summary>Tapered capsule from <paramref name="a"/> (radius r0) to <paramref name="b"/> (radius r1), swept from spheres.</summary>
    public void Capsule(Vec3 a, Vec3 b, double r0, double r1, Rgb colour)
    {
        var len = (b - a).Length;
        var step = Math.Max(1.0 / _spherePx, Math.Min(r0, r1) * 0.35);
        var n = Math.Max(1, (int)Math.Ceiling(len / step));
        for (var i = 0; i <= n; i++)
        {
            var t = (double)i / n;
            Sphere(a + (b - a) * t, r0 + (r1 - r0) * t, colour);
        }
    }

    /// <summary>A hanging elliptic tube (skirts, capes): slices from <paramref name="top"/> down <paramref name="down"/> metres, radii growing to the hem.</summary>
    public void Tube(Vec3 top, Vec3 axisDown, double length, Vec3 side, Vec3 front, double side0, double side1, double front0, double front1, Rgb colour)
    {
        if (length <= 0) return;
        var step = Math.Max(1.0 / _spherePx, Math.Min(front0, front1) * 0.3);
        var n = Math.Max(1, (int)Math.Ceiling(length / step));
        var down = axisDown.Normalized();
        for (var i = 0; i <= n; i++)
        {
            var t = (double)i / n;
            var c = top + down * (length * t);
            Ellipsoid(c, side * (side0 + (side1 - side0) * t), front * (front0 + (front1 - front0) * t), down * (step * 1.2), colour);
        }
    }

    /// <summary>
    /// Averages the samples down to atlas pixels, darkens the near side of every depth edge (a soft
    /// contour that separates arms from the body and the figure from the ground), crops to the
    /// painted area and spreads colour into the empty border (no dark fringes when filtered).
    /// </summary>
    public PaintedSprite Resolve(double edgeDepth = 0.05, double edgeDarken = 0.34)
    {
        var ss = Supersample;
        var w = Width / ss;
        var h = Height / ss;
        if (_dirtyX1 < _dirtyX0) return PaintedSprite.Empty;
        var a = _alpha ??= new float[w * h];
        var rgb = _rgb ??= new float[w * h * 3];
        int minX = w, minY = h, maxX = -1, maxY = -1;
        var reach = Math.Max(1, ss * 2 / 3);
        // The region looked at: the written samples and one pixel round them.
        var rx0 = Math.Max(0, _dirtyX0 / ss - 1);
        var ry0 = Math.Max(0, _dirtyY0 / ss - 1);
        var rx1 = Math.Min(w - 1, _dirtyX1 / ss + 1);
        var ry1 = Math.Min(h - 1, _dirtyY1 / ss + 1);
        for (var y = ry0; y <= ry1; y++)
        for (var x = rx0; x <= rx1; x++)
        {
            a[y * w + x] = 0;
            double cr = 0, cg = 0, cb = 0;
            var covered = 0;
            var edges = 0;
            for (var sy = 0; sy < ss; sy++)
            for (var sx = 0; sx < ss; sx++)
            {
                var px = x * ss + sx;
                var py = y * ss + sy;
                var i = py * Width + px;
                var d = Depth[i];
                if (float.IsNegativeInfinity(d)) continue;
                covered++;
                cr += R[i]; cg += G[i]; cb += B[i];
                if (IsEdge(px, py, d, reach, edgeDepth)) edges++;
            }
            if (covered == 0) continue;
            var k = 1 - edgeDarken * edges / covered;
            var o = y * w + x;
            a[o] = (float)covered / (ss * ss);
            rgb[o * 3] = (float)(cr / covered * k);
            rgb[o * 3 + 1] = (float)(cg / covered * k);
            rgb[o * 3 + 2] = (float)(cb / covered * k);
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        if (maxX < 0) return PaintedSprite.Empty;

        // One pixel of border for filtering.
        minX = Math.Max(rx0, minX - 1); minY = Math.Max(ry0, minY - 1);
        maxX = Math.Min(rx1, maxX + 1); maxY = Math.Min(ry1, maxY + 1);
        var cw = maxX - minX + 1;
        var ch = maxY - minY + 1;
        var bytes = new byte[cw * ch * 4];
        for (var y = 0; y < ch; y++)
        for (var x = 0; x < cw; x++)
        {
            var o = (minY + y) * w + minX + x;
            double r = 0, g = 0, b = 0;
            if (a[o] > 0) { r = rgb[o * 3]; g = rgb[o * 3 + 1]; b = rgb[o * 3 + 2]; }
            else
            {
                // Bleed: average of painted neighbours.
                var n = 0;
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var nx = minX + x + dx; var ny = minY + y + dy;
                    if (nx < rx0 || nx > rx1 || ny < ry0 || ny > ry1) continue;
                    var q = ny * w + nx;
                    if (a[q] <= 0) continue;
                    r += rgb[q * 3]; g += rgb[q * 3 + 1]; b += rgb[q * 3 + 2]; n++;
                }
                if (n > 0) { r /= n; g /= n; b /= n; }
            }
            var p = (y * cw + x) * 4;
            bytes[p] = ToByte(r); bytes[p + 1] = ToByte(g); bytes[p + 2] = ToByte(b); bytes[p + 3] = ToByte(a[o]);
        }
        return new PaintedSprite(cw, ch, bytes, Anchor.X / ss - minX, Anchor.Y / ss - minY);
    }

    private bool IsEdge(int x, int y, float d, int reach, double edgeDepth)
    {
        for (var k = 0; k < 4; k++)
        {
            var nx = x + (k == 0 ? reach : k == 1 ? -reach : 0);
            var ny = y + (k == 2 ? reach : k == 3 ? -reach : 0);
            if ((uint)nx >= (uint)Width || (uint)ny >= (uint)Height) return true;
            if (Depth[ny * Width + nx] < d - edgeDepth) return true;
        }
        return false;
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
}
