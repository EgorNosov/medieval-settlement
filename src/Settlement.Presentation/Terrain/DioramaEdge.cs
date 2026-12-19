using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Terrain;

/// <summary>A band of soil or rock in the cut-away side of the map.</summary>
public sealed record SoilLayer(Rgb Color, double Thickness);

/// <summary>
/// How the map ends: a block of earth cut along the near edges, like a diorama on a table.
/// Layer thicknesses are metres; the last layer fills down to <see cref="Depth"/>.
/// </summary>
public sealed record DioramaLook(
    double Depth,
    double Step,
    double Wobble,
    double WobbleScale,
    double Turf,
    double WaterDepth,
    IReadOnlyList<SoilLayer> Layers,
    Rgb Background,
    Rgb Shadow)
{
    public static readonly DioramaLook Default = new(12, 2, 0.6, 0.12, 0.4, 1.2,
        [
            new SoilLayer(new Rgb(0.33, 0.24, 0.16), 1.2),
            new SoilLayer(new Rgb(0.47, 0.35, 0.23), 3.0),
            new SoilLayer(new Rgb(0.55, 0.50, 0.44), 4.0),
            new SoilLayer(new Rgb(0.42, 0.40, 0.37), 1.0),
        ],
        new Rgb(0.11, 0.115, 0.13), new Rgb(0.05, 0.05, 0.06));
}

/// <summary>One polygon of the cut-away side, in world metres (z negative = below the ground).</summary>
public sealed record EdgeFace(Vec3[] Points, Rgb Color, Vec3 Normal);

/// <summary>
/// Builds the cut-away sides along the two map edges that face the viewer (x = width and
/// y = height): turf in the colour of the ground above, wavy soil layers and rock, shaded by the
/// sun. Water at the edge shows as a band of water. The waves come from the seed.
/// </summary>
public static class DioramaEdge
{
    public static List<EdgeFace> Build(TerrainMap map, DioramaLook look, Func<Vec2, Rgb> groundColour,
        Func<int, int, bool> isWater, ulong seed, SunLight? sun = null)
    {
        sun ??= SunLight.Default;
        var noise = new PerlinNoise(seed ^ 0xD10A4A5EDCE11UL);
        var faces = new List<EdgeFace>();
        var w = map.WorldWidth;
        var h = map.WorldHeight;
        // Near edge along +y (the bottom-left side on screen), then along +x (bottom-right).
        AddSide(faces, map, look, groundColour, isWater, noise, sun, new Vec2(0, h), new Vec2(1, 0), w, new Vec3(0, 1, 0), 0);
        AddSide(faces, map, look, groundColour, isWater, noise, sun, new Vec2(w, 0), new Vec2(0, 1), h, new Vec3(1, 0, 0), 500);
        return faces;
    }

    private static void AddSide(List<EdgeFace> faces, TerrainMap map, DioramaLook look, Func<Vec2, Rgb> groundColour,
        Func<int, int, bool> isWater, PerlinNoise noise, SunLight sun, Vec2 origin, Vec2 along, double length, Vec3 normal, double noiseOffset)
    {
        var light = sun.Brightness(normal);
        var steps = Math.Max(1, (int)Math.Ceiling(length / look.Step));
        var layerCount = look.Layers.Count;
        // Depth of the boundary below the top for each layer edge; boundary 0 is the turf base.
        double Boundary(int k, double t)
        {
            if (k > layerCount) return look.Depth;
            double depth = 0;
            for (var i = 0; i < k; i++) depth += look.Layers[i].Thickness;
            var wave = noise.Fbm(t * look.WobbleScale + noiseOffset, k * 13.7, 3) - 0.5;
            return Math.Min(look.Depth, depth + wave * 2 * look.Wobble * Math.Min(1, k));
        }

        for (var s = 0; s < steps; s++)
        {
            var t0 = s * look.Step;
            var t1 = Math.Min(length, t0 + look.Step);
            var a = origin + along * t0;
            var b = origin + along * t1;
            var mid = origin + along * ((t0 + t1) / 2) - new Vec2(normal.X, normal.Y) * 0.25;
            var (cx, cy) = map.CellOf(mid);
            var water = isWater(cx, cy);
            var top = groundColour(mid);
            // Turf (or a band of water) in the colour of the ground above it.
            var cap = water ? look.WaterDepth : look.Turf;
            var capColour = water ? top * 0.8 : top * 0.85;
            faces.Add(Quad(a, b, 0, 0, cap, cap, capColour * light, normal));

            for (var k = 0; k < layerCount; k++)
            {
                var top0 = Math.Max(cap, Boundary(k, t0) + cap);
                var top1 = Math.Max(cap, Boundary(k, t1) + cap);
                var bottom0 = k == layerCount - 1 ? look.Depth : Math.Max(top0, Boundary(k + 1, t0) + cap);
                var bottom1 = k == layerCount - 1 ? look.Depth : Math.Max(top1, Boundary(k + 1, t1) + cap);
                if (bottom0 - top0 < 1e-6 && bottom1 - top1 < 1e-6) continue;
                // Slight variation along the side so long bands do not look painted.
                var jitter = 1 + noise.Sample((t0 + t1) * 0.15 + noiseOffset, k * 5.1) * 0.04;
                faces.Add(Quad(a, b, top0, top1, bottom0, bottom1, look.Layers[k].Color * (light * jitter), normal));
            }
        }
    }

    /// <summary>Quad on a vertical side between two edge points, depths positive downwards.</summary>
    private static EdgeFace Quad(Vec2 a, Vec2 b, double top0, double top1, double bottom0, double bottom1, Rgb colour, Vec3 normal) =>
        new([
            new Vec3(a.X, a.Y, -top0), new Vec3(b.X, b.Y, -top1),
            new Vec3(b.X, b.Y, -bottom1), new Vec3(a.X, a.Y, -bottom0),
        ], colour.Clamped(), normal);
}
