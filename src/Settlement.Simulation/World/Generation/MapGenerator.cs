using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;

namespace Settlement.Simulation.World.Generation;

/// <summary>
/// Procedural terrain: elevation + moisture noise → terrain bands, then rivers
/// flowing downhill. Fully determined by the seed and worldgen.json.
/// </summary>
public static class MapGenerator
{
    private static readonly (int Dx, int Dy)[] Neighbours8 =
        [(-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1)];

    public static TerrainMap Generate(DefDatabase defs, ulong seed)
    {
        var s = defs.WorldGen;
        var rng = new DeterministicRng(seed);
        var elevationNoise = new PerlinNoise(rng.NextULong());
        var moistureNoise = new PerlinNoise(rng.NextULong());
        var riverRng = rng.Fork();

        var map = new TerrainMap(s.Width, s.Height, s.CellSize);
        var t = Indices.From(defs);

        for (var y = 0; y < s.Height; y++)
        for (var x = 0; x < s.Width; x++)
        {
            var e = elevationNoise.Fbm(x * s.Elevation.Scale, y * s.Elevation.Scale, s.Elevation.Octaves, s.Elevation.Persistence);
            var m = moistureNoise.Fbm(x * s.Moisture.Scale + 1000, y * s.Moisture.Scale + 1000, s.Moisture.Octaves, s.Moisture.Persistence);
            map.SetElevation(x, y, (float)e);
            map.SetTerrain(x, y, Classify(e, m, s, t));
            // Wetter ground is richer: soil quality 0.5..1 follows moisture.
            map.SetSoil(x, y, (float)Math.Clamp(0.5 + m * 0.6, 0.5, 1.0));
        }

        CarveRivers(map, s, t, riverRng, defs);
        PlaceDeposits(map, defs, rng.Fork());
        map.StartPosition = FindStartPosition(map, s, defs);
        ClearDepositsAround(map, map.StartPosition, s.StartAreaSize / 2);
        return map;
    }

    private static void PlaceDeposits(TerrainMap map, DefDatabase defs, DeterministicRng rng)
    {
        // Several rules may share a terrain: one roll per cell, chances stacked in file order.
        var rules = new Dictionary<int, List<(int Resource, DepositRule Rule)>>();
        foreach (var rule in defs.WorldGen.Deposits)
        {
            var resourceIndex = defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == rule.Resource).i;
            var terrain = defs.TerrainIndexOf(rule.Terrain);
            if (!rules.TryGetValue(terrain, out var list)) rules[terrain] = list = [];
            list.Add((resourceIndex, rule));
        }

        for (var y = 0; y < map.Height; y++)
        for (var x = 0; x < map.Width; x++)
        {
            var roll = rng.NextDouble(); // always drawn, so changing one rule does not reshuffle the rest
            if (!rules.TryGetValue(map.TerrainAt(x, y), out var list)) continue;
            var threshold = 0.0;
            foreach (var r in list)
            {
                threshold += r.Rule.Chance;
                if (roll < threshold) { map.Deposits.Set(x, y, r.Resource, r.Rule.Amount); break; }
            }
        }
    }

    /// <summary>The starting area is kept free of bushes and boulders so the first buildings fit.</summary>
    private static void ClearDepositsAround(TerrainMap map, Vec2 centre, double halfSize)
    {
        var (x0, y0) = map.CellOf(new Vec2(centre.X - halfSize, centre.Y - halfSize));
        var (x1, y1) = map.CellOf(new Vec2(centre.X + halfSize, centre.Y + halfSize));
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
            map.Deposits.Clear(x, y);
    }

    private static int Classify(double e, double m, WorldGenSettings s, Indices t)
    {
        var l = s.Levels;
        if (e < l.DeepWater) return t.DeepWater;
        if (e < l.Water) return t.Water;
        if (e < l.Beach) return t.Beach;
        if (e >= l.Mountain) return t.Mountain;
        if (e >= l.Hills) return t.Hills;
        if (s.Marsh is { } marsh && e < marsh.MaxElevation && m >= marsh.MinMoisture) return t.Marsh;
        return m >= s.ForestMoisture ? t.Forest : t.Grass;
    }

    private static void CarveRivers(TerrainMap map, WorldGenSettings s, Indices t, DeterministicRng rng, DefDatabase defs)
    {
        var r = s.Rivers;
        var carved = 0;
        var attempts = r.Count * 30;
        var waterLevel = (float)s.Levels.Water;

        while (carved < r.Count && attempts-- > 0)
        {
            var sx = rng.NextInt(0, map.Width);
            var sy = rng.NextInt(0, map.Height);
            if (map.ElevationAt(sx, sy) < r.MinSourceHeight) continue;

            var path = TraceRiver(map, sx, sy, r.MaxLength, rng, defs, out var reachedOutlet);
            if (!reachedOutlet || path.Count < r.MinLength) continue;

            foreach (var (x, y) in path)
            {
                // Two cells wide (~4 m with default settings).
                foreach (var (cx, cy) in new[] { (x, y), (x + 1, y) })
                {
                    if (!map.InBounds(cx, cy)) continue;
                    if (defs.Terrain(map.TerrainAt(cx, cy)).Water) continue;
                    map.SetTerrain(cx, cy, t.River);
                    map.SetElevation(cx, cy, Math.Min(map.ElevationAt(cx, cy), waterLevel));
                }
            }
            carved++;
        }
    }

    /// <summary>Steepest descent with a little jitter; stops at existing water or the map edge.</summary>
    private static List<(int X, int Y)> TraceRiver(TerrainMap map, int x, int y, int maxLength,
        DeterministicRng rng, DefDatabase defs, out bool reachedOutlet)
    {
        var path = new List<(int, int)>();
        var visited = new HashSet<(int, int)>();
        reachedOutlet = false;

        for (var step = 0; step < maxLength; step++)
        {
            path.Add((x, y));
            visited.Add((x, y));

            if (step > 0 && defs.Terrain(map.TerrainAt(x, y)).Water) { reachedOutlet = true; break; }
            if (x == 0 || y == 0 || x == map.Width - 1 || y == map.Height - 1) { reachedOutlet = true; break; }

            var best = (X: -1, Y: -1);
            var bestValue = double.MaxValue;
            foreach (var (dx, dy) in Neighbours8)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (!map.InBounds(nx, ny) || visited.Contains((nx, ny))) continue;
                var value = map.ElevationAt(nx, ny) + rng.NextDouble() * 0.004;
                if (value < bestValue)
                {
                    bestValue = value;
                    best = (nx, ny);
                }
            }
            if (best.X < 0) break; // boxed in by its own path
            (x, y) = best;
        }
        return path;
    }

    /// <summary>Searches outward from the map centre for a fully buildable square.</summary>
    private static Vec2 FindStartPosition(TerrainMap map, WorldGenSettings s, DefDatabase defs)
    {
        var half = Math.Max(1, (int)Math.Ceiling(s.StartAreaSize / map.CellSize / 2));
        var cx = map.Width / 2;
        var cy = map.Height / 2;
        var maxRadius = Math.Max(map.Width, map.Height) / 2;

        for (var radius = 0; radius <= maxRadius; radius += 2)
        for (var dy = -radius; dy <= radius; dy += 2)
        for (var dx = -radius; dx <= radius; dx += 2)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue; // ring only
            var x = cx + dx;
            var y = cy + dy;
            if (AreaBuildable(map, x, y, half, defs)) return map.CellCenter(x, y);
        }
        return map.CellCenter(cx, cy);
    }

    private static bool AreaBuildable(TerrainMap map, int x, int y, int half, DefDatabase defs)
    {
        for (var j = y - half; j <= y + half; j++)
        for (var i = x - half; i <= x + half; i++)
        {
            if (!map.InBounds(i, j)) return false;
            if (!defs.Terrain(map.TerrainAt(i, j)).Buildable) return false;
        }
        return true;
    }

    private readonly record struct Indices(int DeepWater, int Water, int Beach, int Grass, int Forest, int Hills, int Mountain, int River, int Marsh)
    {
        public static Indices From(DefDatabase d)
        {
            var m = d.WorldGen.Terrain;
            return new Indices(
                d.TerrainIndexOf(m.DeepWater), d.TerrainIndexOf(m.Water), d.TerrainIndexOf(m.Beach),
                d.TerrainIndexOf(m.Grass), d.TerrainIndexOf(m.Forest), d.TerrainIndexOf(m.Hills),
                d.TerrainIndexOf(m.Mountain), d.TerrainIndexOf(m.River),
                d.WorldGen.Marsh is null ? -1 : d.TerrainIndexOf(m.Marsh));
        }
    }
}
