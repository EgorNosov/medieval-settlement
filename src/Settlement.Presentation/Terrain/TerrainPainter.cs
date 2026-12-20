using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Noise;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Terrain;

/// <summary>
/// Paints the ground from the internal cells without showing them: borders are bent by a domain
/// warp and frayed by noise, neighbouring biomes blend over a short distance, coasts follow a
/// smooth distance field, and slopes are shaded by the sun. Every colour is a pure function of the
/// world point, the map and the seed, so any region can be re-baked and matches the rest exactly.
/// </summary>
public sealed class TerrainPainter
{
    private readonly TerrainMap _map;
    private readonly TerrainLook _look;
    private readonly bool[] _terrainIsWater;
    private readonly byte[] _cells;
    private ShoreField _shore;
    private readonly PerlinNoise _warpX;
    private readonly PerlinNoise _warpY;
    private readonly PerlinNoise _edge;
    private readonly PerlinNoise _patch;
    private readonly PerlinNoise _grain;
    private readonly ulong _speckleSeed;
    private readonly SunLight _sun;
    private readonly double _flatBrightness;

    public TerrainPainter(TerrainMap map, DefDatabase defs, TerrainLook look, ulong seed, SunLight? sun = null)
    {
        _map = map;
        _look = look;
        _sun = sun ?? SunLight.Default;
        _flatBrightness = _sun.Brightness(new Vec3(0, 0, 1));
        _terrainIsWater = defs.Terrains.Select(t => t.Water).ToArray();
        _cells = new byte[map.Width * map.Height];
        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
            _cells[y * map.Width + x] = (byte)map.TerrainAt(x, y);
        _shore = ShoreField.For(map, t => _terrainIsWater[t]);

        // Visual noise has its own stream: it never touches the simulation RNG.
        var rng = new DeterministicRng(seed ^ 0x7E44A1C0FFEE5EEDUL);
        _warpX = new PerlinNoise(rng.NextULong());
        _warpY = new PerlinNoise(rng.NextULong());
        _edge = new PerlinNoise(rng.NextULong());
        _patch = new PerlinNoise(rng.NextULong());
        _grain = new PerlinNoise(rng.NextULong());
        _speckleSeed = rng.NextULong();
    }

    public TerrainLook Look => _look;
    public int TexelsPerCell => _look.TexelsPerCell;
    public int TextureWidth => _map.Width * _look.TexelsPerCell;
    public int TextureHeight => _map.Height * _look.TexelsPerCell;
    /// <summary>World metres covered by one texel.</summary>
    public double TexelSize => _map.CellSize / _look.TexelsPerCell;

    /// <summary>World point at the centre of a texel.</summary>
    public Vec2 TexelCentre(int tx, int ty) => new((tx + 0.5) * TexelSize, (ty + 0.5) * TexelSize);

    /// <summary>
    /// Re-reads a cell after the simulation changed it. Returns true when the coast moved: the
    /// shore field is rebuilt and the whole texture should be re-baked (wet sand and water depth
    /// reach far); otherwise re-baking <see cref="TexelRectAround"/> is enough.
    /// </summary>
    public bool CellChanged(int x, int y)
    {
        var i = y * _map.Width + x;
        var now = (byte)_map.TerrainAt(x, y);
        var wasWater = _terrainIsWater[_cells[i]];
        _cells[i] = now;
        if (wasWater == _terrainIsWater[now]) return false;
        _shore = ShoreField.For(_map, t => _terrainIsWater[t]);
        return true;
    }

    /// <summary>Texel rectangle (x, y, w, h) whose colours a change of this cell can affect.</summary>
    public (int X, int Y, int W, int H) TexelRectAround(int cx, int cy)
    {
        // Warp and blending reach about one cell plus the warp distance.
        var reach = 3 + (int)Math.Ceiling(_look.Warp.Amount / _map.CellSize);
        var x0 = Math.Max(0, cx - reach) * TexelsPerCell;
        var y0 = Math.Max(0, cy - reach) * TexelsPerCell;
        var x1 = Math.Min(_map.Width, cx + reach + 1) * TexelsPerCell;
        var y1 = Math.Min(_map.Height, cy + reach + 1) * TexelsPerCell;
        return (x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>
    /// Bakes a texel rectangle into 8-bit RGB, row by row (3 bytes a texel, <paramref name="w"/> texels a row).
    /// Rows are independent, so they are painted in parallel; the result does not depend on scheduling.
    /// </summary>
    public void Bake(int x0, int y0, int w, int h, byte[] rgb)
    {
        if (rgb.Length < w * h * 3) throw new ArgumentException("Buffer too small", nameof(rgb));
        Parallel.For(0, h, row =>
        {
            var o = row * w * 3;
            for (var col = 0; col < w; col++)
            {
                var c = Sample(TexelCentre(x0 + col, y0 + row)).Clamped();
                rgb[o++] = (byte)Math.Round(c.R * 255);
                rgb[o++] = (byte)Math.Round(c.G * 255);
                rgb[o++] = (byte)Math.Round(c.B * 255);
            }
        });
    }

    /// <summary>Ground colour at a world point (before the season tint).</summary>
    public Rgb Sample(Vec2 p)
    {
        Span<int> terrain = stackalloc int[16];
        Span<double> weight = stackalloc double[16];
        var s = Gather(p, terrain, weight);
        var elevation = Elevation(p, out var slopeX, out var slopeY);
        var shoreLook = _look.Shore;
        // Land share: smooth step across the water line, frayed like the other borders.
        var land = SmoothStep(-shoreLook.Softness, shoreLook.Softness, FrayedShore(p, s));

        var colour = Rgb.Black;
        if (land > 0)
        {
            var ground = Blend(p, terrain, weight, water: false, elevation, s);
            // Damp sand along the water line.
            if (s < shoreLook.WetWidth) ground *= 1 - shoreLook.WetDarken * (1 - SmoothStep(0, shoreLook.WetWidth, Math.Max(0, s)));
            ground *= Relief(slopeX, slopeY);
            colour += ground * land;
        }
        if (land < 1)
        {
            var water = Blend(p, terrain, weight, water: true, elevation, s);
            if (-s < shoreLook.FoamWidth * 1.5)
            {
                var ripple = 0.6 + 0.4 * _grain.Sample(p.X * 1.7 + 11, p.Y * 1.7 - 5);
                var foam = (1 - SmoothStep(0, shoreLook.FoamWidth, Math.Max(0, -s))) * shoreLook.FoamStrength * ripple;
                water = water.Lerp(shoreLook.FoamColor, Math.Clamp(foam, 0, 1));
            }
            colour += water * (1 - land);
        }
        return colour;
    }

    /// <summary>
    /// The 4×4 cells around the warped point with cubic B-spline weights: smoothed shares round the
    /// corners of the cell grid, so borders never show its stair steps. Returns the smooth signed
    /// distance to the water line (m, positive on land).
    /// </summary>
    private double Gather(Vec2 p, Span<int> terrain, Span<double> weight)
    {
        var cs = _map.CellSize;
        var q = Warped(p);
        var u = q.X / cs - 0.5;
        var v = q.Y / cs - 0.5;
        var ix = (int)Math.Floor(u);
        var iy = (int)Math.Floor(v);
        Span<double> bu = stackalloc double[4];
        Span<double> bv = stackalloc double[4];
        Span<double> unused = stackalloc double[4];
        Basis(u - ix, bu, unused);
        Basis(v - iy, bv, unused);
        double s = 0;
        for (var j = 0; j < 4; j++)
        {
            var cy = Math.Clamp(iy - 1 + j, 0, _map.Height - 1);
            for (var i = 0; i < 4; i++)
            {
                var cx = Math.Clamp(ix - 1 + i, 0, _map.Width - 1);
                var k = j * 4 + i;
                terrain[k] = _cells[cy * _map.Width + cx];
                weight[k] = bu[i] * bv[j];
                s += weight[k] * _shore.At(cx, cy); // a B-spline reproduces the linear distance exactly
            }
        }
        return s;
    }

    /// <summary>Shore distance with the same fraying as the other borders (where the drawn coast is).</summary>
    private double FrayedShore(Vec2 p, double s)
    {
        var cs = _map.CellSize;
        var amount = _look.EdgeNoise.Amount * cs;
        if (Math.Abs(s) >= _look.Shore.Softness + amount) return s;
        return s + _edge.Sample(p.X * _look.EdgeNoise.Scale + 71.3, p.Y * _look.EdgeNoise.Scale - 19.1) * amount;
    }

    /// <summary>
    /// What the ground at a point is made of, as painted: the share (0..1) of one terrain among the
    /// land (or water) blend there, and the signed distance to the drawn water line (m, positive on
    /// land). Natural objects use it so they grow exactly where their biome is drawn.
    /// </summary>
    public double ShareOf(Vec2 p, int terrainIndex, out double shore)
    {
        Span<int> terrain = stackalloc int[16];
        Span<double> weight = stackalloc double[16];
        shore = FrayedShore(p, Gather(p, terrain, weight));
        Span<int> ids = stackalloc int[16];
        Span<double> share = stackalloc double[16];
        var count = Shares(p, terrain, weight, _terrainIsWater[terrainIndex], ids, share);
        for (var j = 0; j < count; j++) if (ids[j] == terrainIndex) return share[j];
        return 0;
    }

    /// <summary>Point after the domain warp: where on the cell grid this point takes its terrain from.</summary>
    public Vec2 Warped(Vec2 p)
    {
        var w = _look.Warp;
        if (w.Amount == 0) return p;
        // Two octaves; raw gradient noise rarely leaves ±0.6, so scale it to about ±1 of the amount.
        double Two(PerlinNoise n) =>
            (n.Sample(p.X * w.Scale, p.Y * w.Scale) * 0.6
             + n.Sample(p.X * w.Scale * 2.3 + 5.2, p.Y * w.Scale * 2.3 - 1.7) * 0.28
             + n.Sample(p.X * w.Scale * 6.1 - 3.3, p.Y * w.Scale * 6.1 + 8.9) * 0.12) * 1.7;
        return new Vec2(p.X + Two(_warpX) * w.Amount, p.Y + Two(_warpY) * w.Amount);
    }

    /// <summary>Blends the land (or water) terrains among the nearby cells by sharpened, frayed weights.</summary>
    private Rgb Blend(Vec2 p, ReadOnlySpan<int> terrain, ReadOnlySpan<double> weight, bool water, double elevation, double shore)
    {
        Span<int> ids = stackalloc int[16];
        Span<double> share = stackalloc double[16];
        var count = Shares(p, terrain, weight, water, ids, share);
        // No cell of this kind nearby (its share of the pixel is zero anyway): nearest material of the kind.
        if (count == 0) return Material(water ? WaterFallback() : terrain[0], p, elevation, shore);
        if (count == 1) return Material(ids[0], p, elevation, shore);
        var colour = Rgb.Black;
        for (var j = 0; j < count; j++)
            if (share[j] > 0) colour += Material(ids[j], p, elevation, shore) * share[j];
        return colour;
    }

    /// <summary>
    /// Shares of the land (or water) terrains among the weighted cells, frayed by edge noise and
    /// sharpened, summing to 1. Returns how many terrains were found.
    /// </summary>
    private int Shares(Vec2 p, ReadOnlySpan<int> terrain, ReadOnlySpan<double> weight, bool water, Span<int> ids, Span<double> share)
    {
        var count = 0;
        for (var k = 0; k < terrain.Length; k++)
        {
            if (_terrainIsWater[terrain[k]] != water) continue;
            var found = -1;
            for (var j = 0; j < count; j++) if (ids[j] == terrain[k]) found = j;
            if (found < 0) { ids[count] = terrain[k]; share[count] = 0; found = count++; }
            share[found] += weight[k];
        }
        if (count <= 1)
        {
            if (count == 1) share[0] = 1;
            return count;
        }

        var edge = _look.EdgeNoise;
        double total = 0;
        for (var j = 0; j < count; j++)
        {
            var n = _edge.Sample(p.X * edge.Scale + ids[j] * 37.1, p.Y * edge.Scale - ids[j] * 23.7);
            share[j] = Math.Pow(Math.Max(0, share[j] + n * edge.Amount), _look.BlendSharpness);
            total += share[j];
        }
        if (total <= 0)
        {
            for (var j = 0; j < count; j++) share[j] = j == 0 ? 1 : 0;
            return count;
        }
        for (var j = 0; j < count; j++) share[j] /= total;
        return count;
    }

    private int WaterFallback()
    {
        for (var t = 0; t < _terrainIsWater.Length; t++) if (_terrainIsWater[t]) return t;
        return 0;
    }

    /// <summary>Colour of one material at a point: ramp from patches, grain, bands and depth, then speckles and snow.</summary>
    private Rgb Material(int t, Vec2 p, double elevation, double shore)
    {
        var m = _look.Materials[t];
        var ox = t * 101.3;
        var oy = t * -57.9;
        var patch = _patch.Fbm(p.X * m.Patch.Scale + ox, p.Y * m.Patch.Scale + oy, 3) - 0.5; // ~±0.35
        var grain = _grain.Sample(p.X * m.Grain.Scale + oy, p.Y * m.Grain.Scale + ox);      // ~±1
        var x = 0.5 + patch * 2 * m.Patch.Amount + grain * m.Grain.Amount;
        if (_terrainIsWater[t])
        {
            // Water darkens with distance from the shore; patches read as currents.
            var depth = Math.Clamp(-shore / _look.Shore.DepthForDarkest, 0, 1);
            x += 0.5 - depth;
        }
        if (m.Strata is { } strata)
        {
            var h = elevation * _look.ReliefHeight * strata.Scale + patch * 1.5;
            x += Math.Sin(h * Math.Tau) * strata.Amount;
        }
        var colour = m.Ramp(x);

        for (var i = 0; i < m.Speckles.Count; i++)
        {
            var sp = m.Speckles[i];
            var gx = (long)Math.Floor(p.X / sp.Size);
            var gy = (long)Math.Floor(p.Y / sp.Size);
            if (LatticeHash.Unit(gx, gy, _speckleSeed + (ulong)(t * 16 + i)) < sp.Density)
                colour = colour.Lerp(sp.Color, sp.Strength);
        }

        if (m.Puddles is { } pd)
        {
            // Two octaves of patch noise: water fills the lowest share `Cover` of it, with a dark wet rim.
            var n = _patch.Fbm(p.X * pd.Scale - oy * 0.3 + 40, p.Y * pd.Scale + ox * 0.3 - 40, 2);
            var level = 0.5 + (pd.Cover - 0.5) * 0.55;
            var wet = SmoothStep(level, level - 0.03, n);
            var rim = SmoothStep(level + 0.07, level, n) * (1 - wet);
            colour *= 1 - 0.25 * rim;
            if (wet > 0)
            {
                var sheen = 0.9 + 0.2 * _grain.Sample(p.X * 0.7 + 3, p.Y * 0.7 - 8);
                colour = colour.Lerp(pd.Color * sheen, wet);
            }
        }

        if (m.Snow is { } snow)
        {
            var cover = SmoothStep(snow.Above - snow.Softness, snow.Above + snow.Softness, elevation + patch * 0.08);
            if (cover > 0) colour = colour.Lerp(snow.Color, cover);
        }
        return colour;
    }

    /// <summary>Sun shading of the slope relative to flat ground, blended by the relief strength.</summary>
    private double Relief(double slopeX, double slopeY)
    {
        if (_look.ReliefStrength == 0) return 1;
        var normal = new Vec3(-slopeX, -slopeY, 1);
        var lit = _sun.Brightness(normal) / _flatBrightness;
        return 1 + (Math.Clamp(lit, 0.45, 1.35) - 1) * _look.ReliefStrength;
    }

    /// <summary>
    /// Map elevation (0..1) at a point from a cubic B-spline over the cell centres, with its slope in
    /// metres of height per metre: smooth enough that shading shows hills, not cells.
    /// </summary>
    public double Elevation(Vec2 p, out double slopeX, out double slopeY)
    {
        var cs = _map.CellSize;
        var u = p.X / cs - 0.5;
        var v = p.Y / cs - 0.5;
        var ix = (int)Math.Floor(u);
        var iy = (int)Math.Floor(v);
        Span<double> bu = stackalloc double[4];
        Span<double> du = stackalloc double[4];
        Span<double> bv = stackalloc double[4];
        Span<double> dv = stackalloc double[4];
        Basis(u - ix, bu, du);
        Basis(v - iy, bv, dv);
        double e = 0, ex = 0, ey = 0;
        for (var j = 0; j < 4; j++)
        {
            var cy = Math.Clamp(iy - 1 + j, 0, _map.Height - 1);
            for (var i = 0; i < 4; i++)
            {
                var cx = Math.Clamp(ix - 1 + i, 0, _map.Width - 1);
                var z = _map.ElevationAt(cx, cy);
                e += z * bu[i] * bv[j];
                ex += z * du[i] * bv[j];
                ey += z * bu[i] * dv[j];
            }
        }
        var k = _look.ReliefHeight / cs;
        slopeX = ex * k;
        slopeY = ey * k;
        return e;
    }

    private static void Basis(double t, Span<double> b, Span<double> d)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        var r = 1 - t;
        b[0] = r * r * r / 6;
        b[1] = (3 * t3 - 6 * t2 + 4) / 6;
        b[2] = (-3 * t3 + 3 * t2 + 3 * t + 1) / 6;
        b[3] = t3 / 6;
        d[0] = -r * r / 2;
        d[1] = (3 * t2 - 4 * t) / 2;
        d[2] = (-3 * t2 + 2 * t + 1) / 2;
        d[3] = t2 / 2;
    }

    private static double SmoothStep(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
