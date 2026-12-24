using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Noise;
using Settlement.Presentation.Terrain;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Flora;

/// <summary>One natural object: where it stands and which drawing of its species it uses.</summary>
public readonly record struct FloraInstance(
    float X,
    float Y,
    ushort Species,
    byte Variant,
    bool Flip,
    /// <summary>Size multiplier around the variant's own size (≈0.88..1.12).</summary>
    float Scale,
    /// <summary>Brightness variation −1..1 (the view turns it into a small tint).</summary>
    float Tint,
    /// <summary>Per-object random bits, 31 of them: wind phase, season timing, <see cref="KeptAt"/>.</summary>
    uint Bits)
{
    /// <summary>Whether this one stays when only a share (0..1) of the plants is drawn; one kept at a share is kept at any larger.</summary>
    public bool KeptAt(double share) => share >= 1 || (Bits >> 15 & 0xFFFF) < share * 65536;

    public Vec2 Position => new(X, Y);
}

/// <summary>
/// Places natural objects deterministically from the seed. Every rule lays its own jittered grid
/// over the world; a grid point owns at most one plant, decided only by a hash of the point and
/// the ground painted there. So any rectangle can be scattered on its own (a changed tile is
/// re-scattered alone) and always gets exactly the plants the whole map would have there.
/// </summary>
public sealed class FloraScatter
{
    /// <summary>How far (cells) the painted blend of a cell's terrain reaches: warp plus the B-spline.</summary>
    private const int Reach = 4;

    private readonly TerrainMap _map;
    private readonly FloraLook _look;
    private readonly TerrainPainter _painter;
    private readonly bool[] _terrainIsWater;
    private readonly ulong _seed;
    private readonly ulong _variantSeed;
    private readonly ulong _depositSeed;
    private readonly ulong _clusterSeed;
    private readonly Dictionary<int, PerlinNoise> _fields = [];
    // Bit t set = terrain t lies within Reach cells (quick test before asking the painter).
    private readonly ulong[] _near;
    private ShoreField _shore;
    private readonly double _shoreReach;

    public FloraScatter(TerrainMap map, DefDatabase defs, FloraLook look, TerrainPainter painter, ulong seed)
    {
        if (defs.Terrains.Count > 64) throw new ArgumentException("At most 64 terrain types are supported.");
        _map = map;
        _look = look;
        _painter = painter;
        _terrainIsWater = defs.Terrains.Select(t => t.Water).ToArray();
        // Flora has its own stream, separate from the ground noise and from the simulation.
        var rng = new DeterministicRng(seed ^ 0xF10AA5CA77E12EEDUL);
        _seed = rng.NextULong();
        _variantSeed = rng.NextULong();
        _depositSeed = rng.NextULong();
        _clusterSeed = rng.NextULong();
        foreach (var c in look.Biomes.SelectMany(b => b).Select(r => r.Cluster).Concat(look.Shore.Select(r => r.Cluster)))
            if (!_fields.ContainsKey(c.Field)) _fields[c.Field] = new PerlinNoise(LatticeHash.Hash(c.Field, 0x6C, _clusterSeed));
        _near = new ulong[map.Width * map.Height];
        RebuildNear(0, 0, map.Width - 1, map.Height - 1);
        _shore = ShoreField.For(map, t => _terrainIsWater[t]);
        _shoreReach = look.Shore.Count == 0 ? 0 : look.Shore.Max(r => Math.Max(Math.Abs(r.From), Math.Abs(r.To))) + Reach * map.CellSize;
    }

    public FloraLook Look => _look;

    /// <summary>
    /// Re-reads a cell the simulation changed (forest cut, deposit used up). The caller re-scatters
    /// the region <see cref="AffectedRect"/> returns.
    /// </summary>
    public void CellChanged(int x, int y)
    {
        RebuildNear(x - Reach, y - Reach, x + Reach, y + Reach);
        var water = _terrainIsWater[_map.TerrainAt(x, y)];
        // The coast moved: shore plants follow (rare: digging or filling water).
        if (water != _shore.At(x, y) < 0) _shore = ShoreField.For(_map, t => _terrainIsWater[t]);
    }

    /// <summary>World rectangle whose plants a change of this cell can affect.</summary>
    public Aabb AffectedRect(int x, int y)
    {
        var cs = _map.CellSize;
        var r = (Reach + 1) * cs;
        return new Aabb(x * cs - r, y * cs - r, (x + 1) * cs + r, (y + 1) * cs + r);
    }

    /// <summary>
    /// Adds every plant whose position lies in [x0, x1) × [y0, y1) to <paramref name="output"/>,
    /// in a fixed order (rule by rule, row by row). Plants near buildings and roads are left out.
    /// </summary>
    public void Scatter(double x0, double y0, double x1, double y1, List<FloraInstance> output, FloraObstacles? obstacles = null)
    {
        obstacles ??= FloraObstacles.None;
        x0 = Math.Max(0, x0);
        y0 = Math.Max(0, y0);
        x1 = Math.Min(_map.WorldWidth, x1);
        y1 = Math.Min(_map.WorldHeight, y1);
        if (x1 <= x0 || y1 <= y0) return;

        var ruleId = 0UL;
        for (var t = 0; t < _look.Biomes.Count; t++)
            foreach (var rule in _look.Biomes[t])
                Grid(x0, y0, x1, y1, rule.Species, rule.Spacing, rule.Density, rule.Cluster, ++ruleId, output, obstacles,
                    (p, cell) => BiomeAccepts(t, rule, p, cell));
        foreach (var rule in _look.Shore)
            Grid(x0, y0, x1, y1, rule.Species, rule.Spacing, rule.Density, rule.Cluster, 0x5000 + ++ruleId, output, obstacles,
                (p, cell) => ShoreAccepts(rule, p, cell));
        Deposits(x0, y0, x1, y1, output, obstacles);
    }

    /// <summary>Plants on the whole map (tests and statistics; the view scatters tile by tile).</summary>
    public List<FloraInstance> ScatterAll(FloraObstacles? obstacles = null)
    {
        var all = new List<FloraInstance>();
        Scatter(0, 0, _map.WorldWidth, _map.WorldHeight, all, obstacles);
        return all;
    }

    private void Grid(double x0, double y0, double x1, double y1, int species, double spacing, double density,
        ClusterMask cluster, ulong salt, List<FloraInstance> output, FloraObstacles obstacles, Func<Vec2, int, double> accept)
    {
        var sp = _look.Species[species];
        var clearance = sp.Layer == FloraLayer.Standing ? _look.StandingClearance : _look.GroundClearance;
        var seed = _seed + salt * 0x9E3779B97F4A7C15UL;
        var gx0 = (long)Math.Floor(x0 / spacing);
        var gy0 = (long)Math.Floor(y0 / spacing);
        var gx1 = (long)Math.Floor(x1 / spacing);
        var gy1 = (long)Math.Floor(y1 / spacing);
        for (var gy = gy0; gy <= gy1; gy++)
        for (var gx = gx0; gx <= gx1; gx++)
        {
            var h = LatticeHash.Hash(gx, gy, seed);
            var roll = Unit(h);
            if (roll >= density) continue;
            // Jitter within the middle 80 % of the grid square keeps neighbours from touching.
            var p = new Vec2((gx + 0.1 + 0.8 * Unit16(h, 0)) * spacing, (gy + 0.1 + 0.8 * Unit16(h, 1)) * spacing);
            if (p.X < x0 || p.X >= x1 || p.Y < y0 || p.Y >= y1) continue;
            var (cx, cy) = _map.CellOf(p);
            if (!_map.InBounds(cx, cy)) continue;
            var mask = Cluster(cluster, p);
            if (roll >= density * mask) continue;
            var chance = accept(p, cy * _map.Width + cx);
            if (chance <= 0 || Unit16(h, 2) >= chance) continue;
            if (obstacles.IsBlocked(p, clearance)) continue;
            output.Add(Make(p, sp, LatticeHash.Hash(gx, gy, seed ^ _variantSeed)));
        }
    }

    /// <summary>Chance a grid point of a biome rule keeps its plant: how much of the biome is painted there.</summary>
    private double BiomeAccepts(int terrain, ScatterRule rule, Vec2 p, int cell)
    {
        if ((_near[cell] & (1UL << terrain)) == 0) return 0;
        if (rule.MaxElevation is { } maxE && _map.ElevationAt(cell % _map.Width, cell / _map.Width) > maxE) return 0;
        var share = _painter.ShareOf(p, terrain, out var shore);
        // Land plants stay off the drawn water and thin out over a biome border.
        var margin = _look.Species[rule.Species].Layer == FloraLayer.Standing ? 0.8 : 0.3;
        if (!_terrainIsWater[terrain] && shore < margin) return 0;
        return SmoothStep(0.2, 0.75, share);
    }

    private double ShoreAccepts(ShoreRule rule, Vec2 p, int cell)
    {
        var x = cell % _map.Width;
        var y = cell / _map.Width;
        if (Math.Abs(_shore.At(x, y)) > _shoreReach) return 0;
        var river = _look.RiverTerrain >= 0 && (_near[cell] & (1UL << _look.RiverTerrain)) != 0;
        if (rule.StillOnly && river) return 0;
        if (rule.RiverOnly && !river) return 0;
        _painter.ShareOf(p, _map.TerrainAt(x, y), out var shore);
        if (shore < rule.From || shore > rule.To) return 0;
        // Fade in over the first and last half metre of the band.
        var edge = Math.Min(shore - rule.From, rule.To - shore);
        return Math.Clamp(edge / 0.5, 0, 1);
    }

    /// <summary>One object per deposit cell that shows as an object (stone, ore, berries), and one young tree per planted cell.</summary>
    private void Deposits(double x0, double y0, double x1, double y1, List<FloraInstance> output, FloraObstacles obstacles)
    {
        var cs = _map.CellSize;
        var deposits = _map.Deposits;
        var cx0 = Math.Max(0, (int)Math.Floor(x0 / cs) - 1);
        var cy0 = Math.Max(0, (int)Math.Floor(y0 / cs) - 1);
        var cx1 = Math.Min(_map.Width - 1, (int)Math.Floor(x1 / cs) + 1);
        var cy1 = Math.Min(_map.Height - 1, (int)Math.Floor(y1 / cs) + 1);
        for (var y = cy0; y <= cy1; y++)
        for (var x = cx0; x <= cx1; x++)
        {
            var sapling = deposits.HasSapling(x, y);
            if (!sapling && !deposits.HasDeposit(x, y)) continue;
            var resource = deposits.ResourceAt(x, y);
            var species = sapling ? _look.Sapling : resource >= 0 && resource < _look.Deposits.Count ? _look.Deposits[resource] : -1;
            if (species < 0) continue;
            var h = LatticeHash.Hash(x, y, _depositSeed);
            var p = new Vec2((x + 0.25 + 0.5 * Unit16(h, 0)) * cs, (y + 0.25 + 0.5 * Unit16(h, 1)) * cs);
            // A deposit must stay visible on land: if the drawn coast bends over the jittered spot,
            // take the driest point of the cell (it stays in the shallows only if the whole cell is drawn wet).
            _painter.ShareOf(p, 0, out var shore);
            if (shore < 0.5)
            {
                for (var j = 0; j < 3; j++)
                for (var i = 0; i < 3; i++)
                {
                    var q = new Vec2((x + 0.2 + 0.3 * i) * cs, (y + 0.2 + 0.3 * j) * cs);
                    _painter.ShareOf(q, 0, out var s);
                    if (s > shore) (p, shore) = (q, s);
                }
            }
            if (p.X < x0 || p.X >= x1 || p.Y < y0 || p.Y >= y1) continue;
            var sp = _look.Species[species];
            if (obstacles.IsBlocked(p, sp.Layer == FloraLayer.Standing ? _look.StandingClearance * 0.5 : 0)) continue;
            output.Add(Make(p, sp, LatticeHash.Hash(x, y, _depositSeed ^ _variantSeed)));
        }
    }

    private static FloraInstance Make(Vec2 p, FloraSpecies sp, ulong h) => new(
        (float)p.X, (float)p.Y, (ushort)sp.Index,
        (byte)((h & 0xFFFF) % (ulong)sp.Variants),
        ((h >> 16) & 1) != 0,
        (float)(0.88 + 0.24 * ((h >> 17) & 0xFF) / 255.0),
        (float)(((h >> 25) & 0xFF) / 255.0 * 2 - 1),
        (uint)(h >> 33));

    /// <summary>Clump mask 0..1 at a point: even (1) when amount is 0, patches of plants when it is 1.</summary>
    private double Cluster(ClusterMask c, Vec2 p)
    {
        if (c.Amount <= 0) return 1;
        var noise = Field(c.Field);
        var n = Math.Clamp((noise.Fbm(p.X * c.Scale, p.Y * c.Scale, 3) - 0.5) * 2.2 + 0.5, 0, 1);
        if (c.Invert) n = 1 - n;
        return 1 - c.Amount + c.Amount * SmoothStep(0.4, 0.68, n);
    }

    // Filled once in the constructor and only read afterwards, so tiles can be scattered in parallel.
    private PerlinNoise Field(int field) => _fields[field];

    private void RebuildNear(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0);
        y0 = Math.Max(0, y0);
        x1 = Math.Min(_map.Width - 1, x1);
        y1 = Math.Min(_map.Height - 1, y1);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            ulong bits = 0;
            for (var j = Math.Max(0, y - Reach); j <= Math.Min(_map.Height - 1, y + Reach); j++)
            for (var i = Math.Max(0, x - Reach); i <= Math.Min(_map.Width - 1, x + Reach); i++)
                bits |= 1UL << _map.TerrainAt(i, j);
            _near[y * _map.Width + x] = bits;
        }
    }

    private static double Unit(ulong h) => (h >> 11) * (1.0 / (1UL << 53));

    /// <summary>One of several independent 0..1 values from 16-bit slices of a hash.</summary>
    private static double Unit16(ulong h, int slot)
    {
        var mixed = h * 0xD1B54A32D192ED03UL + (ulong)slot * 0x9E3779B97F4A7C15UL;
        mixed ^= mixed >> 29;
        return (mixed >> 48) / 65536.0;
    }

    private static double SmoothStep(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
