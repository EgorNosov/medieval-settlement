using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Flora;

/// <summary>Where one drawing lies in the atlas and where its foot is (pixels inside the rectangle).</summary>
public readonly record struct AtlasRect(int X, int Y, int Width, int Height, double AnchorX, double AnchorY, double PixelsPerScreenPixel)
{
    public bool IsEmpty => Width == 0;
}

/// <summary>
/// One variant of a species: the object itself, for standing ones its shadow on the ground, and
/// for deciduous trees and bushes the same object without leaves (<see cref="Bare"/>: same size
/// and foot as the body, so the shader can fade from one into the other; empty otherwise).
/// </summary>
public sealed record FloraSprite(int Species, int Variant, AtlasRect Body, AtlasRect Shadow, AtlasRect Bare = default)
{
    public bool HasBare => !Bare.IsEmpty;
}

/// <summary>
/// All flora drawings packed into one texture (premultiplied RGBA) with a parallel four-channel
/// mask: R = foliage (what the seasons recolour), G = up-facing (where snow settles), B = leaf
/// rank (in which order the foliage falls: 1 first), A = blossom.
/// </summary>
public sealed class FloraAtlas
{
    private readonly int[] _firstSprite;

    internal FloraAtlas(int width, int height, byte[] rgba, byte[] mask, FloraSprite[] sprites, int[] firstSprite)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
        Mask = mask;
        Sprites = sprites;
        _firstSprite = firstSprite;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Premultiplied RGBA8, row-major, 4 bytes a pixel.</summary>
    public byte[] Rgba { get; }
    /// <summary>RGBA8 (foliage, up-facing, leaf rank, blossom), 4 bytes a pixel.</summary>
    public byte[] Mask { get; }
    public IReadOnlyList<FloraSprite> Sprites { get; }

    public FloraSprite Sprite(int species, int variant) => Sprites[_firstSprite[species] + variant];
}

/// <summary>
/// Paints every flora species procedurally: several variants each, lit by the same sun as the
/// ground, with a contour and a separate soft shadow. Pure function of the look, the projection
/// and the seed, so it can be swapped for hand-drawn sprites species by species later.
/// </summary>
public static partial class FloraSprites
{
    private const int AtlasWidth = 2048;
    private const int Padding = 2;
    /// <summary>Shadow length relative to the true one for the sun direction.</summary>
    private const double ShadowLength = 0.55;

    public static FloraAtlas Paint(FloraLook look, IsoProjection iso, ulong seed, SunLight? sun = null)
    {
        sun ??= SunLight.Default;
        var jobs = new List<(int Species, int Variant)>();
        foreach (var sp in look.Species)
            for (var v = 0; v < sp.Variants; v++) jobs.Add((sp.Index, v));

        // Each drawing is independent: paint in parallel, pack in a fixed order. A leafless
        // drawing repeats the plan and the random draws of its leafy one, so trunk and branches
        // match pixel for pixel.
        var bodies = new SpriteCanvas[jobs.Count];
        var bares = new SpriteCanvas?[jobs.Count];
        var shadows = new SpriteCanvas?[jobs.Count];
        Parallel.For(0, jobs.Count * 2, kk =>
        {
            var k = kk >> 1;
            var bare = (kk & 1) == 1;
            var (s, v) = jobs[k];
            var sp = look.Species[s];
            if (bare && !sp.HasBare) return;
            var rng = new DeterministicRng(LatticeHash.Hash(s * 31 + 7, v, seed ^ 0x5B17E5A1A5UL));
            var shape = Plan(sp, rng, v);
            var canvas = PaintBody(sp, shape, iso, look.SpriteScale, sun, rng.NextULong(), bare);
            if (bare)
            {
                bares[k] = canvas;
                return;
            }
            bodies[k] = canvas;
            shadows[k] = sp.Layer == FloraLayer.Standing && (shape.Casters.Count > 0 || shape.TrunkRadius > 0)
                ? PaintShadow(shape, iso, look.SpriteScale / 2.0, sun)
                : null;
        });

        // Shelf packing, tallest first (ties by job order: deterministic). The leafless drawing
        // takes its leafy one's box (same size, same foot).
        var items = new List<(int Job, int Kind, SpriteCanvas Canvas, (int X, int Y, int W, int H) Box)>();
        for (var k = 0; k < jobs.Count; k++)
        {
            var box = bodies[k].Bounds();
            items.Add((k, 0, bodies[k], box));
            if (shadows[k] is { } sh) items.Add((k, 1, sh, sh.Bounds()));
            if (bares[k] is { } b) items.Add((k, 2, b, box));
        }
        var order = items.Select((it, i) => (it, i)).OrderByDescending(p => p.it.Box.H).ThenBy(p => p.i).Select(p => p.it).ToList();
        var places = new Dictionary<(int, int), (int X, int Y)>();
        int cx = Padding, cy = Padding, shelf = 0;
        foreach (var it in order)
        {
            if (cx + it.Box.W + Padding > AtlasWidth)
            {
                cx = Padding;
                cy += shelf + Padding;
                shelf = 0;
            }
            places[(it.Job, it.Kind)] = (cx, cy);
            cx += it.Box.W + Padding;
            shelf = Math.Max(shelf, it.Box.H);
        }
        var height = 1;
        while (height < cy + shelf + Padding) height *= 2;

        var rgba = new byte[AtlasWidth * height * 4];
        var mask = new byte[AtlasWidth * height * 4];
        var rects = new Dictionary<(int, int), AtlasRect>();
        foreach (var it in items)
        {
            var (px, py) = places[(it.Job, it.Kind)];
            Blit(it.Canvas, it.Box, px, py, rgba, mask, it.Kind == 1);
            var scale = it.Kind == 1 ? look.SpriteScale / 2.0 : look.SpriteScale;
            rects[(it.Job, it.Kind)] = new AtlasRect(px, py, it.Box.W, it.Box.H,
                it.Canvas.Anchor.X - it.Box.X, it.Canvas.Anchor.Y - it.Box.Y, scale);
        }

        var sprites = new FloraSprite[jobs.Count];
        var first = new int[look.Species.Count];
        for (var k = 0; k < jobs.Count; k++)
        {
            var (s, v) = jobs[k];
            if (v == 0) first[s] = k;
            sprites[k] = new FloraSprite(s, v, rects[(k, 0)], rects.GetValueOrDefault((k, 1)), rects.GetValueOrDefault((k, 2)));
        }
        return new FloraAtlas(AtlasWidth, height, rgba, mask, sprites, first);
    }

    private static void Blit(SpriteCanvas c, (int X, int Y, int W, int H) box, int px, int py, byte[] rgba, byte[] mask, bool shadow)
    {
        for (var y = 0; y < box.H; y++)
        for (var x = 0; x < box.W; x++)
        {
            var i = (box.Y + y) * c.Width + box.X + x;
            var o = (py + y) * AtlasWidth + px + x;
            var a = Math.Clamp(c.A[i], 0, 1);
            if (shadow)
            {
                rgba[o * 4 + 3] = (byte)Math.Round(a * 255);
                continue;
            }
            rgba[o * 4] = (byte)Math.Round(Math.Clamp(c.R[i], 0, 1) * a * 255);
            rgba[o * 4 + 1] = (byte)Math.Round(Math.Clamp(c.G[i], 0, 1) * a * 255);
            rgba[o * 4 + 2] = (byte)Math.Round(Math.Clamp(c.B[i], 0, 1) * a * 255);
            rgba[o * 4 + 3] = (byte)Math.Round(a * 255);
            mask[o * 4] = (byte)Math.Round(Math.Clamp(c.Foliage[i], 0, 1) * 255);
            mask[o * 4 + 1] = (byte)Math.Round(Math.Clamp(c.Up[i], 0, 1) * 255);
            // Leaf rank: the clump's, roughened per pixel so a clump frays before it goes.
            var grain = SpriteCanvas.Value((box.X + x) / 1.7, (box.Y + y) / 1.7, 0xFA11UL);
            mask[o * 4 + 2] = (byte)Math.Round(Math.Clamp(c.Rank[i] * 0.8 + grain * 0.2, 0, 1) * 255);
            mask[o * 4 + 3] = (byte)Math.Round(Math.Clamp(c.Bloom[i], 0, 1) * 255);
        }
    }

    // ----- Shape plans: sizes and the spheres that cast the shadow -----

    private sealed record Caster(Vec3 Centre, double Radius, double Squash);

    private sealed class ShapePlan
    {
        public double Height;
        public double Width;
        public double TrunkTop;
        public double TrunkRadius;
        /// <summary>Turn of a prop about the vertical, radians.</summary>
        public double Yaw;
        public readonly List<Caster> Casters = [];
    }

    private static ShapePlan Plan(FloraSpecies sp, DeterministicRng rng, int variant)
    {
        var plan = new ShapePlan { Height = sp.Height.At(rng.NextDouble()), Width = sp.Width.At(rng.NextDouble()), Yaw = sp.VariantYaw(variant) };
        if (sp.Prop)
        {
            // Props: one squashed sphere for the shadow (flat ones cast none).
            if (sp.Layer == FloraLayer.Standing)
                plan.Casters.Add(new Caster(new Vec3(0, 0, plan.Height * 0.45), plan.Width * 0.45, Math.Clamp(plan.Height / plan.Width, 0.3, 2)));
            return plan;
        }
        var h = plan.Height;
        var w = plan.Width;
        switch (sp.Shape)
        {
            case FloraShape.Broadleaf:
                plan.TrunkTop = h * 0.5; plan.TrunkRadius = w * 0.055;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h - h * 0.3), w * 0.5, 0.62 * h / w));
                break;
            case FloraShape.Birch:
                plan.TrunkTop = h * 0.92; plan.TrunkRadius = w * 0.045;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.68), w * 0.45, 0.75 * h / w));
                break;
            case FloraShape.Conifer:
            case FloraShape.Juniper:
                plan.TrunkTop = h * 0.15; plan.TrunkRadius = w * 0.06;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.4), w * 0.48, 0.9 * h / w));
                break;
            case FloraShape.Pine:
                plan.TrunkTop = h * 0.78; plan.TrunkRadius = w * 0.05;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.82), w * 0.5, 0.35));
                break;
            case FloraShape.Poplar:
                plan.TrunkTop = h * 0.2; plan.TrunkRadius = w * 0.08;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.55), w * 0.5, 0.9 * h / w));
                break;
            case FloraShape.Willow:
                plan.TrunkTop = h * 0.5; plan.TrunkRadius = w * 0.06;
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.62), w * 0.5, 0.55 * h / w));
                break;
            case FloraShape.Snag:
                plan.TrunkTop = h; plan.TrunkRadius = w * 0.07;
                break;
            case FloraShape.Bush:
            case FloraShape.BerryBush:
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.45), w * 0.5, h / w));
                break;
            case FloraShape.Reed:
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.3), w * 0.3, 1));
                break;
            case FloraShape.Boulder:
                plan.Casters.Add(new Caster(new Vec3(0, 0, h * 0.35), w * 0.5, 0.7 * h / w));
                break;
        }
        return plan;
    }

    // ----- Bodies -----

    private static SpriteCanvas PaintBody(FloraSpecies sp, ShapePlan plan, IsoProjection iso, int scale, SunLight sun, ulong seed, bool bare = false)
    {
        var k = iso.PixelsPerMetre * Math.Sqrt(2) * scale;
        var w = (int)Math.Ceiling(plan.Width * k * 1.35) + 8;
        var hpx = (int)Math.Ceiling((plan.Height * iso.HeightScale * iso.PixelsPerMetre + plan.Width * iso.PixelsPerMetre) * scale) + 12;
        var c = new SpriteCanvas(w, hpx, new Vec2(w / 2.0, hpx - plan.Width * iso.PixelsPerMetre * scale * 0.6 - 5), iso, scale, sun) { Bare = bare };
        var rng = new DeterministicRng(seed);
        Rgb Ramp(double t) => RampOf(sp, t);

        switch (sp.Shape)
        {
            case FloraShape.Broadleaf: Broadleaf(c, sp, plan, rng, Ramp); break;
            case FloraShape.Birch: Birch(c, sp, plan, rng, Ramp); break;
            case FloraShape.Conifer: Conifer(c, sp, plan, rng, Ramp, tiers: 5 + rng.NextInt(0, 3), jag: 0.3); break;
            case FloraShape.Juniper: Conifer(c, sp, plan, rng, Ramp, tiers: 3, jag: 0.18); break;
            case FloraShape.Pine: Pine(c, sp, plan, rng, Ramp); break;
            case FloraShape.Poplar: Poplar(c, sp, plan, rng, Ramp); break;
            case FloraShape.Willow: Willow(c, sp, plan, rng, Ramp); break;
            case FloraShape.Snag: Snag(c, sp, plan, rng, Ramp); break;
            case FloraShape.Bush: Bush(c, sp, plan, rng, Ramp, berries: null); break;
            case FloraShape.BerryBush: Bush(c, sp, plan, rng, Ramp, berries: sp.Accents[0]); break;
            case FloraShape.Reed: Reed(c, sp, plan, rng, Ramp); break;
            case FloraShape.Grass: Grass(c, plan, rng, Ramp, blades: 14 + rng.NextInt(0, 10), flowers: null); break;
            case FloraShape.Flowers:
                Grass(c, plan, rng, Ramp, blades: 7 + rng.NextInt(0, 6), flowers: sp.Accents[rng.NextInt(0, sp.Accents.Count)]);
                break;
            case FloraShape.Fern: Fern(c, plan, rng, Ramp); break;
            case FloraShape.Mushroom: Mushrooms(c, sp, plan, rng); break;
            case FloraShape.Moss: Moss(c, plan, rng, Ramp); break;
            case FloraShape.Lily: Lily(c, sp, plan, rng, Ramp); break;
            case FloraShape.Boulder: Boulder(c, sp, new Vec2(0, 0), plan.Width / 2, plan.Height, rng); break;
            case FloraShape.Stones: Stones(c, sp, plan, rng); break;
            case FloraShape.LeafPile: LeafPile(c, sp, plan, rng, Ramp); break;
            default: PaintProp(c, sp, plan, rng); break;
        }
        if (sp.Layer == FloraLayer.Standing) c.Outline(bare ? sp.Trunk * 0.4 : sp.Dark * 0.45, 0.7);
        if (!bare && sp.Seasons.Blossom is not null) MarkBlossom(c, seed);
        return c;
    }

    /// <summary>Blossom spots over the leafy pixels (the shader paints them in spring).</summary>
    private static void MarkBlossom(SpriteCanvas c, ulong seed)
    {
        var px = Math.Max(1.1, 0.12 * c.PixelsPerMetre);
        for (var y = 0; y < c.Height; y++)
        for (var x = 0; x < c.Width; x++)
        {
            var i = y * c.Width + x;
            if (c.Foliage[i] < 0.3) continue;
            var v = SpriteCanvas.Value(x / px, y / px, seed ^ 0xB1055UL);
            c.Bloom[i] = (float)(Math.Clamp((v - 0.58) * 6, 0, 1) * c.Foliage[i]);
        }
    }

    private static Rgb RampOf(FloraSpecies sp, double t)
    {
        if (t < 0) return sp.Dark * Math.Max(0.4, 1 + t * 0.9);
        if (t > 1) return sp.Light.Lerp(Rgb.White, Math.Min(0.25, (t - 1) * 0.5));
        return t < 0.5 ? sp.Dark.Lerp(sp.Base, t * 2) : sp.Base.Lerp(sp.Light, (t - 0.5) * 2);
    }

    private static Vec3 RandomInEllipsoid(DeterministicRng rng, Vec3 centre, double rx, double rz, double shell)
    {
        // Mostly near the surface, so the crown reads as a mass with a lumpy outline.
        var theta = rng.NextDouble() * Math.Tau;
        var z = rng.NextDouble() * 2 - 1;
        var r = Math.Sqrt(1 - z * z);
        var depth = shell + (1 - shell) * Math.Sqrt(rng.NextDouble());
        return centre + new Vec3(Math.Cos(theta) * r * rx * depth, Math.Sin(theta) * r * rx * depth, z * rz * depth);
    }

    /// <summary>
    /// Clumps sorted far to near, lower ones in more shade. Each clump gets its own leaf rank (the
    /// order its leaves fall in). In the leafless drawing every clump becomes a limb from
    /// <paramref name="from"/> (the trunk; at most just under the clump) with a spray of twigs
    /// filling the clump's sphere, in <paramref name="wood"/>.
    /// </summary>
    private static void Crown(SpriteCanvas c, List<(Vec3 P, double R, double Squash)> clumps, Vec3 centre, double rz,
        Func<double, Rgb> ramp, ulong seed, double leaf, double rough, Vec3 from, Rgb wood, double limb, double shadeBase = 0)
    {
        var view = c.ToViewer;
        var bottom = centre.Z - rz;
        var i = 0;
        foreach (var (p, r, squash) in clumps.OrderBy(cl => Vec3.Dot(cl.P, view)))
        {
            var clumpSeed = seed + (ulong)i++ * 7919;
            var lowness = 1 - Math.Clamp((p.Z - bottom) / (2 * rz), 0, 1);
            if (c.Bare)
            {
                Branches(c, from, p, r * squash, wood, limb, lowness, clumpSeed);
                continue;
            }
            c.CurrentRank = SpriteCanvas.Value(i * 3.7, 1.3, seed ^ 0x7A11UL);
            c.Clump(p, r, squash, centre, rz * 1.2, ramp, shadeBase + 0.28 * lowness, clumpSeed, leaf, rough);
        }
        c.CurrentRank = 0;
    }

    /// <summary>One limb from the trunk into a clump's place and a spray of twigs, lit from above.</summary>
    private static void Branches(SpriteCanvas c, Vec3 from, Vec3 clump, double radius, Rgb wood, double limb, double shade, ulong seed)
    {
        var rng = new DeterministicRng(seed ^ 0xB4AEUL);
        var start = new Vec3(from.X, from.Y, Math.Min(from.Z, clump.Z - radius * 0.4));
        var lit = 0.85 - 0.3 * shade;
        Rgb Wood(double t) => wood * (lit + 0.2 * t);
        c.Stroke(start, clump, limb, limb * 0.45, Wood, 0);
        var twigs = 5 + rng.NextInt(0, 4);
        for (var k = 0; k < twigs; k++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var up = 0.2 + 0.8 * rng.NextDouble();
            var dir = new Vec3(Math.Cos(a) * (1 - up * 0.5), Math.Sin(a) * (1 - up * 0.5), up).Normalized();
            var root = start + (clump - start) * (0.55 + 0.45 * rng.NextDouble());
            var tip = root + dir * radius * (0.6 + 0.35 * rng.NextDouble());
            c.Stroke(root, tip, limb * 0.4, 0.012, t => wood * (lit + 0.25 * t), 0, 0.95, 0.7);
            // A fork near the tip.
            var mid = root + (tip - root) * 0.6;
            var b = a + (rng.NextDouble() - 0.5) * 1.6;
            var fork = mid + new Vec3(Math.Cos(b), Math.Sin(b), 0.6).Normalized() * radius * 0.35;
            c.Stroke(mid, fork, limb * 0.2, 0.01, t => wood * (lit + 0.3 * t), 0, 0.8, 0.6);
        }
    }

    private static void Broadleaf(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        var rz = h * 0.31;
        var centre = new Vec3((rng.NextDouble() - 0.5) * rx * 0.15, (rng.NextDouble() - 0.5) * rx * 0.15, h - rz);
        c.Trunk(new Vec2(0, 0), 0, plan.TrunkTop + rz * 0.3, plan.TrunkRadius, plan.TrunkRadius * 0.55, sp.Trunk, 0.35, rng.NextULong());
        var top = new Vec3(0, 0, plan.TrunkTop);
        for (var b = 0; b < 3; b++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var end = centre + new Vec3(Math.Cos(a) * rx * 0.55, Math.Sin(a) * rx * 0.55, -rz * 0.1);
            c.Stroke(top, end, plan.TrunkRadius * 1.1, plan.TrunkRadius * 0.4, _ => sp.Trunk * 0.8, 0);
        }
        var clumps = new List<(Vec3, double, double)>();
        var n = 11 + rng.NextInt(0, 6);
        for (var i = 0; i < n; i++)
            clumps.Add((RandomInEllipsoid(rng, centre, rx * 0.62, rz * 0.6, 0.45), rx * (0.36 + 0.16 * rng.NextDouble()), 0.92));
        Crown(c, clumps, centre, rz, ramp, rng.NextULong(), 0.16, 0.24, top, sp.Trunk * 0.85, plan.TrunkRadius * 0.55);
    }

    private static void Birch(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        var lean = new Vec2((rng.NextDouble() - 0.5) * 0.4, (rng.NextDouble() - 0.5) * 0.4);
        var markSeed = rng.NextULong();
        c.Trunk(lean * 0, 0, plan.TrunkTop, plan.TrunkRadius, plan.TrunkRadius * 0.4, sp.Trunk, 0.15, rng.NextULong(),
            (x, y) => SpriteCanvas.Value(x / 2.5, y / 1.4, markSeed) > 0.74 ? 0.85 : 0);
        var clumps = new List<(Vec3, double, double)>();
        var groups = 3 + rng.NextInt(0, 3);
        var centre = new Vec3(0, 0, h * 0.66);
        for (var g = 0; g < groups; g++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var z = h * (0.45 + 0.45 * g / Math.Max(1, groups - 1));
            var spread = rx * (1.0 - 0.4 * g / Math.Max(1, groups - 1));
            var gc = new Vec3(Math.Cos(a) * spread * 0.35, Math.Sin(a) * spread * 0.35, z);
            c.Stroke(new Vec3(0, 0, z - h * 0.08), gc, plan.TrunkRadius * 0.6, plan.TrunkRadius * 0.2, _ => sp.Trunk * 0.55, 0);
            var m = 4 + rng.NextInt(0, 3);
            for (var i = 0; i < m; i++)
                clumps.Add((RandomInEllipsoid(rng, gc, spread * 0.5, h * 0.1, 0.3), spread * (0.4 + 0.14 * rng.NextDouble()), 0.85));
        }
        Crown(c, clumps, centre, h * 0.3, ramp, rng.NextULong(), 0.11, 0.34, new Vec3(0, 0, plan.TrunkTop), sp.Trunk * 0.45, plan.TrunkRadius * 0.45);
    }

    private static void Conifer(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp, int tiers, double jag)
    {
        var h = plan.Height;
        var baseZ = plan.TrunkTop;
        c.Trunk(new Vec2(0, 0), 0, baseZ + h * 0.1, plan.TrunkRadius, plan.TrunkRadius * 0.8, sp.Trunk, 0.3, rng.NextULong());
        var k = c.PixelsPerMetre;
        var seed = rng.NextULong();
        var apex = c.Project(new Vec3(0, 0, h));
        for (var i = 0; i < tiers; i++)
        {
            var f = (double)i / tiers;
            var z = baseZ + (h - baseZ) * f * 0.92;
            var halfW = plan.Width / 2 * Math.Pow(1 - f, 0.85) * (0.92 + 0.16 * rng.NextDouble()) + 0.12;
            var top = i == tiers - 1 ? h : Math.Min(h, z + (h - baseZ) / tiers * 2.1);
            var b = c.Project(new Vec3(0, 0, z));
            var a = i == tiers - 1 ? apex : c.Project(new Vec3(0, 0, top));
            var wpx = halfW * k;
            var vpx = wpx * 0.5;
            var teeth = 5 + rng.NextInt(0, 4);
            var phase = rng.NextDouble();
            for (var y = (int)Math.Floor(a.Y); y <= (int)Math.Ceiling(b.Y + vpx + 2); y++)
            for (var x = (int)Math.Floor(b.X - wpx - 2); x <= (int)Math.Ceiling(b.X + wpx + 2); x++)
            {
                var py = y + 0.5;
                var dx = x + 0.5 - b.X;
                var u = dx / wpx;
                if (Math.Abs(u) > 1) continue;
                // Bottom edge: the half ellipse of the tier's base circle, cut into drooping tufts.
                var tooth = Math.Abs(Math.Sin((u + phase) * teeth * Math.PI));
                var bottom = b.Y + vpx * Math.Sqrt(1 - u * u) * (1 - jag * tooth) + vpx * 0.25;
                if (py > bottom) continue;
                var along = (py - a.Y) / Math.Max(1, b.Y - a.Y);
                var noise = SpriteCanvas.Value(x / 1.6, y / 3.5, seed + (ulong)i);
                var ragged = 1 - jag * 0.6 * noise;
                if (Math.Abs(dx) > wpx * Math.Min(1, Math.Max(0, along)) * ragged + 0.6) continue;
                var n = c.ScreenNormal(u * 0.85, 0.5, Math.Sqrt(Math.Max(0.05, 1 - u * u * 0.72)));
                var t = c.Light(n) + (noise - 0.5) * 0.6;
                t -= 0.3 * Math.Clamp(1 - along * 1.6, 0, 1) * (i == tiers - 1 ? 0 : 1); // under the tier above
                t -= 0.18 * (1 - f);
                var edgeA = Math.Clamp(bottom - py + 0.5, 0, 1);
                // Snow lies on the upper side of each tier of branches, thinning down it.
                c.Paint(x, y, ramp(t), edgeA, 1, Math.Max(0, n.Z) * Math.Pow(1 - Math.Clamp(along, 0, 1), 1.6));
            }
        }
    }

    private static void Pine(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        var lean = new Vec2((rng.NextDouble() - 0.5) * 0.6, (rng.NextDouble() - 0.5) * 0.6);
        var trunkTop = new Vec3(lean, plan.TrunkTop + 0.6);
        c.Stroke(new Vec3(0, 0, 0), new Vec3(lean * 0.5, plan.TrunkTop * 0.5), plan.TrunkRadius * 2.2, plan.TrunkRadius * 1.9, t => sp.Trunk * (0.75 + 0.2 * t), 0);
        c.Stroke(new Vec3(lean * 0.5, plan.TrunkTop * 0.5), trunkTop, plan.TrunkRadius * 1.9, plan.TrunkRadius * 1.1, t => sp.Trunk * (0.95 + 0.15 * t), 0);
        var clumps = new List<(Vec3, double, double)>();
        var groups = 2 + rng.NextInt(0, 3);
        var centre = new Vec3(lean, h * 0.84);
        for (var g = 0; g < groups; g++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var gc = new Vec3(lean.X + Math.Cos(a) * rx * 0.45, lean.Y + Math.Sin(a) * rx * 0.45, h * (0.74 + 0.2 * rng.NextDouble()));
            if (g == 0) gc = new Vec3(lean, h * 0.9);
            c.Stroke(trunkTop, gc, plan.TrunkRadius, plan.TrunkRadius * 0.4, _ => sp.Trunk * 0.7, 0);
            var m = 4 + rng.NextInt(0, 3);
            for (var i = 0; i < m; i++)
                clumps.Add((RandomInEllipsoid(rng, gc, rx * 0.45, h * 0.035, 0.3), rx * (0.34 + 0.12 * rng.NextDouble()), 0.62));
        }
        Crown(c, clumps, centre, h * 0.12, ramp, rng.NextULong(), 0.1, 0.3, trunkTop, sp.Trunk * 0.7, plan.TrunkRadius * 0.5);
    }

    private static void Poplar(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        c.Trunk(new Vec2(0, 0), 0, plan.TrunkTop + 1, plan.TrunkRadius, plan.TrunkRadius * 0.6, sp.Trunk, 0.3, rng.NextULong());
        if (c.Bare) c.Stroke(new Vec3(0, 0, plan.TrunkTop + 0.8), new Vec3(0, 0, h * 0.95), plan.TrunkRadius * 0.6, plan.TrunkRadius * 0.15, t => sp.Trunk * (0.8 + 0.2 * t), 0);
        var rz = (h - plan.TrunkTop) / 2;
        var centre = new Vec3(0, 0, plan.TrunkTop + rz);
        var clumps = new List<(Vec3, double, double)>();
        var n = 18 + rng.NextInt(0, 6);
        for (var i = 0; i < n; i++)
        {
            var p = RandomInEllipsoid(rng, centre, rx * 0.45, rz * 0.8, 0.35);
            // Narrower towards the top and bottom: a flame shape.
            var taper = 1 - Math.Pow(Math.Abs(p.Z - centre.Z) / rz, 2) * 0.4;
            clumps.Add((new Vec3(p.X * taper, p.Y * taper, p.Z), rx * (0.68 + 0.18 * rng.NextDouble()) * taper, 1.1));
        }
        Crown(c, clumps, centre, rz, ramp, rng.NextULong(), 0.12, 0.26, new Vec3(0, 0, h * 0.9), sp.Trunk * 0.85, plan.TrunkRadius * 0.35);
    }

    private static void Willow(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        var rz = h * 0.24;
        var centre = new Vec3(0, 0, h - rz);
        c.Trunk(new Vec2(0, 0), 0, plan.TrunkTop + 0.5, plan.TrunkRadius * 1.2, plan.TrunkRadius * 0.7, sp.Trunk, 0.45, rng.NextULong());
        var clumps = new List<(Vec3, double, double)>();
        var n = 9 + rng.NextInt(0, 4);
        for (var i = 0; i < n; i++)
            clumps.Add((RandomInEllipsoid(rng, centre, rx * 0.6, rz * 0.5, 0.4), rx * (0.36 + 0.12 * rng.NextDouble()), 0.75));
        Crown(c, clumps, centre, rz, ramp, rng.NextULong(), 0.12, 0.2, new Vec3(0, 0, plan.TrunkTop + 0.3), sp.Trunk * 0.9, plan.TrunkRadius * 0.6);
        // Hanging curtains of thin twigs from the lower edge of the crown.
        var strands = 70 + rng.NextInt(0, 30);
        var list = new List<(Vec3 From, Vec3 To, double T)>();
        for (var i = 0; i < strands; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var r = rx * (0.55 + 0.45 * rng.NextDouble());
            var from = new Vec3(Math.Cos(a) * r, Math.Sin(a) * r, centre.Z - rz * 0.2 * rng.NextDouble());
            var to = new Vec3(from.X * 1.05, from.Y * 1.05, h * (0.12 + 0.25 * rng.NextDouble()));
            list.Add((from, to, rng.NextDouble()));
        }
        foreach (var (from, to, t) in list.OrderBy(s => Vec3.Dot(s.From, c.ToViewer)))
        {
            var front = Vec3.Dot(new Vec3(from.X, from.Y, 0).Normalized(), c.ToViewer) > -0.1;
            if (!front) continue;
            var lit = c.Light(new Vec3(from.X, from.Y, rx * 0.3).Normalized());
            // Leafless, the curtains stay: bare yellowish withies.
            if (c.Bare) c.Stroke(from, to, 0.04, 0.02, s => new Rgb(0.62, 0.55, 0.3) * (lit * 0.5 + 0.6 - s * 0.2), 0, 0.75);
            else c.Stroke(from, to, 0.07, 0.035, s => ramp(lit * 0.8 + 0.25 + t * 0.2 - s * 0.25), 1, 0.9);
        }
    }

    private static void Snag(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var h = plan.Height;
        var rx = plan.Width / 2;
        c.Trunk(new Vec2(0, 0), 0, h, plan.TrunkRadius, plan.TrunkRadius * 0.35, sp.Base, 0.5, rng.NextULong());
        var branches = 3 + rng.NextInt(0, 3);
        for (var b = 0; b < branches; b++)
        {
            var z = h * (0.35 + 0.55 * rng.NextDouble());
            var a = rng.NextDouble() * Math.Tau;
            var len = rx * (0.5 + 0.5 * rng.NextDouble());
            var from = new Vec3(0, 0, z);
            var to = new Vec3(Math.Cos(a) * len, Math.Sin(a) * len, z + len * (0.3 + 0.6 * rng.NextDouble()));
            var lit = c.Light(new Vec3(Math.Cos(a), Math.Sin(a), 0.5).Normalized());
            c.Stroke(from, to, plan.TrunkRadius * 0.7, plan.TrunkRadius * 0.15, _ => ramp(0.3 + lit * 0.6), 0);
            if (rng.NextDouble() < 0.6)
            {
                var mid = from + (to - from) * 0.6;
                var twig = mid + new Vec3(Math.Cos(a + 0.8) * len * 0.3, Math.Sin(a + 0.8) * len * 0.3, len * 0.3);
                c.Stroke(mid, twig, plan.TrunkRadius * 0.3, plan.TrunkRadius * 0.1, _ => ramp(0.2 + lit * 0.6), 0);
            }
        }
    }

    private static void Bush(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp, Rgb? berries)
    {
        var rx = plan.Width / 2;
        var rz = plan.Height / 2;
        var centre = new Vec3(0, 0, rz * 0.9);
        var clumps = new List<(Vec3, double, double)>();
        var n = 5 + rng.NextInt(0, 4);
        for (var i = 0; i < n; i++)
        {
            var p = RandomInEllipsoid(rng, centre, rx * 0.55, rz * 0.45, 0.3);
            clumps.Add((p with { Z = Math.Max(p.Z, rz * 0.45) }, rx * (0.42 + 0.15 * rng.NextDouble()), 0.85));
        }
        Crown(c, clumps, centre, rz, ramp, rng.NextULong(), 0.09, 0.26, new Vec3(0, 0, rz * 0.2), sp.Trunk, 0.05);
        if (berries is not { } berry || c.Bare) return;
        var count = 14 + rng.NextInt(0, 10);
        for (var i = 0; i < count; i++)
        {
            var p = RandomInEllipsoid(rng, centre, rx * 0.95, rz * 0.9, 0.85);
            if (Vec3.Dot(p - centre, c.ToViewer) < 0) continue; // only on the visible side
            c.Clump(p, 0.07, 1, p, 0, t => berry * (0.55 + 0.6 * t), 0, rng.NextULong(), 0.5, 0, 0);
        }
    }

    private static void Reed(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var blades = new List<(Vec2 Base, Vec3 Mid, Vec3 Top, double Shade, bool Head)>();
        var n = 11 + rng.NextInt(0, 10);
        var heads = sp.Accents.Count > 0 && rng.NextDouble() < 0.6 ? 1 + rng.NextInt(0, 4) : 0;
        for (var i = 0; i < n; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var r = plan.Width / 2 * Math.Sqrt(rng.NextDouble()) * 0.7;
            var b = new Vec2(Math.Cos(a) * r, Math.Sin(a) * r);
            var la = rng.NextDouble() * Math.Tau;
            var lean = new Vec2(Math.Cos(la), Math.Sin(la)) * plan.Height * (0.05 + 0.15 * rng.NextDouble());
            var hgt = plan.Height * (0.35 + 0.65 * rng.NextDouble());
            blades.Add((b, new Vec3(b + lean * 0.3, hgt * 0.55), new Vec3(b + lean, hgt), rng.NextDouble(), i < heads && hgt > plan.Height * 0.6));
        }
        foreach (var bl in blades.OrderBy(b => b.Base.X + b.Base.Y))
        {
            var shade = bl.Shade;
            c.Stroke(new Vec3(bl.Base, 0), bl.Mid, 0.045, 0.03, t => ramp(-0.1 + shade * 0.55 + t * 0.25), 1);
            c.Stroke(bl.Mid, bl.Top, 0.03, 0.006, t => ramp(0.15 + shade * 0.6 + t * 0.35), 1);
            if (!bl.Head) continue;
            var h0 = bl.Mid + (bl.Top - bl.Mid) * 0.45;
            var h1 = bl.Mid + (bl.Top - bl.Mid) * 0.75;
            c.Stroke(h0, h1, 0.09, 0.08, t => sp.Accents[0] * (0.75 + 0.4 * (1 - t)), 0);
        }
    }

    private static void Grass(SpriteCanvas c, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp, int blades, Rgb? flowers)
    {
        var list = new List<(Vec2 Base, Vec3 Mid, Vec3 Top, double Shade)>();
        for (var i = 0; i < blades; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var b = new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.08 * rng.NextDouble();
            var outward = new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.5 * (0.3 + 0.7 * rng.NextDouble());
            var hgt = plan.Height * (0.45 + 0.55 * rng.NextDouble());
            list.Add((b, new Vec3(b + outward * 0.35, hgt * 0.7), new Vec3(b + outward, hgt * (0.6 + 0.4 * rng.NextDouble())), rng.NextDouble()));
        }
        foreach (var bl in list.OrderBy(b => b.Top.X + b.Top.Y))
        {
            var shade = bl.Shade;
            c.Stroke(new Vec3(bl.Base, 0), bl.Mid, 0.035, 0.025, t => ramp(0.05 + shade * 0.45 + t * 0.25), 1, 1, 0.9);
            c.Stroke(bl.Mid, bl.Top, 0.025, 0.006, t => ramp(0.35 + shade * 0.45 + t * 0.3), 1, 1, 0.7);
        }
        if (flowers is not { } petal) return;
        var heads = 3 + rng.NextInt(0, 6);
        for (var i = 0; i < heads; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var p = new Vec3(new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.4 * Math.Sqrt(rng.NextDouble()), plan.Height * (0.7 + 0.35 * rng.NextDouble()));
            c.Stroke(new Vec3(p.Ground * 0.3, 0), p, 0.02, 0.015, _ => ramp(0.3), 1, 1, 0.7);
            c.Clump(p, 0.055, 0.8, p, 0, t => petal * (0.7 + 0.45 * t), 0, rng.NextULong(), 0.5, 0, 0);
            c.Clump(p + new Vec3(0, 0, 0.005), 0.018, 1, p, 0, _ => new Rgb(0.95, 0.8, 0.25), 0, 1, 0.5, 0, 0);
        }
    }

    private static void Fern(SpriteCanvas c, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var fronds = 5 + rng.NextInt(0, 4);
        var dirs = Enumerable.Range(0, fronds)
            .Select(i => (i + rng.NextDouble() * 0.6) / fronds * Math.Tau)
            .OrderBy(a => Math.Cos(a) + Math.Sin(a)) // far fronds first
            .ToList();
        var len = plan.Width / 2;
        foreach (var a in dirs)
        {
            var dir = new Vec2(Math.Cos(a), Math.Sin(a));
            var side = new Vec2(-dir.Y, dir.X);
            var lift = plan.Height * (0.8 + 0.4 * rng.NextDouble());
            var lit = c.Light(new Vec3(dir.X * 0.4, dir.Y * 0.4, 1).Normalized());
            Vec3 At(double t) => new(dir * (len * t), lift * Math.Sin(Math.PI * Math.Min(1, t * 0.85)) * (1 - t * 0.3));
            const int Steps = 9;
            for (var s = 0; s < Steps; s++)
            {
                var t0 = (double)s / Steps;
                var t1 = (double)(s + 1) / Steps;
                var p0 = At(t0);
                var p1 = At(t1);
                var leaflet = len * 0.22 * (1 - t0 * 0.8);
                foreach (var sgn in new[] { -1.0, 1.0 })
                {
                    var tip = p0 + new Vec3(side * (sgn * leaflet) + dir * (leaflet * 0.4), -leaflet * 0.25);
                    c.Stroke(p0, tip, 0.06 * (1 - t0 * 0.5), 0.015, u => ramp(lit * 0.7 + 0.15 + t0 * 0.25 - u * 0.1), 1, 1, 0.8);
                }
                c.Stroke(p0, p1, 0.03, 0.02, _ => ramp(lit * 0.6), 1, 1, 0.7);
            }
        }
    }

    private static void Mushrooms(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng)
    {
        var count = 1 + rng.NextInt(0, 3);
        var spotted = sp.Accents.Count > 0 && rng.NextDouble() < 0.4;
        var list = new List<(Vec2 P, double H)>();
        for (var i = 0; i < count; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            list.Add((new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.5 * (i == 0 ? 0 : 1), plan.Height * (0.6 + 0.4 * rng.NextDouble()) * (i == 0 ? 1 : 0.75)));
        }
        foreach (var (p, h) in list.OrderBy(m => m.P.X + m.P.Y))
        {
            c.Trunk(p, 0, h * 0.75, h * 0.14, h * 0.11, sp.Trunk, 0.1, rng.NextULong());
            var capC = spotted ? sp.Accents[0] : sp.Base;
            var capR = h * (0.45 + 0.15 * rng.NextDouble());
            Rgb Cap(double t) => t < 0.5 ? (capC * 0.55).Lerp(capC, t * 2) : capC.Lerp((capC * 1.25).Clamped(), (t - 0.5) * 2);
            c.Clump(new Vec3(p, h * 0.75), capR, 0.6, new Vec3(p, h * 0.5), capR, Cap, 0, rng.NextULong(), 0.5, 0, 0);
            if (!spotted) continue;
            for (var s = 0; s < 5; s++)
            {
                var a = rng.NextDouble() * Math.Tau;
                var q = new Vec3(p + new Vec2(Math.Cos(a), Math.Sin(a)) * capR * 0.55 * rng.NextDouble(), h * 0.75 + capR * 0.35);
                c.Clump(q, capR * 0.12, 0.7, q, 0, _ => new Rgb(0.96, 0.94, 0.88), 0, 1, 0.5, 0, 0);
            }
        }
    }

    private static void Moss(SpriteCanvas c, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var blobs = 2 + rng.NextInt(0, 3);
        var seed = rng.NextULong();
        for (var i = 0; i < blobs; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var centre = new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.22 * (i == 0 ? 0 : 1);
            var r = plan.Width * (0.22 + 0.2 * rng.NextDouble());
            c.GroundBlob(centre, r, (x, y, d) =>
            {
                var n = SpriteCanvas.Value(x / 1.8, y / 1.8, seed) * 0.7 + SpriteCanvas.Value(x / 5.0, y / 5.0, seed + 3) * 0.6;
                return ramp(n - d * 0.25);
            }, 0.92, 1, rng.NextULong(), 0.35);
        }
    }

    private static void Lily(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var pads = 2 + rng.NextInt(0, 4);
        var flower = sp.Accents.Count > 0 && rng.NextDouble() < 0.45;
        var list = new List<(Vec2 P, double R, double Notch)>();
        for (var i = 0; i < pads; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            list.Add((new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.3 * (i == 0 ? 0 : Math.Sqrt(rng.NextDouble()) + 0.4),
                plan.Width * (0.16 + 0.1 * rng.NextDouble()), rng.NextDouble() * Math.Tau));
        }
        foreach (var (p, r, notch) in list.OrderBy(l => l.P.X + l.P.Y))
        {
            var centre = c.Project(new Vec3(p, 0));
            var pr = r * c.PixelsPerMetre;
            var seed = rng.NextULong();
            c.GroundBlob(p, r, (x, y, d) =>
            {
                var dx = (x + 0.5 - centre.X) / pr;
                var dy = (y + 0.5 - centre.Y) / (pr / 2);
                var ang = Math.Atan2(dy, dx);
                var diff = Math.Abs(Math.IEEERemainder(ang - notch, Math.Tau));
                if (diff < 0.28 && d > 0.1) return null; // the notch of a lily pad
                var vein = Math.Abs(Math.Sin(ang * 6)) < 0.12 ? -0.12 : 0;
                return ramp(0.55 + (SpriteCanvas.Value(x / 2.0, y / 2.0, seed) - 0.5) * 0.4 - d * 0.3 + vein);
            }, 1, 1, seed, 0.05);
        }
        if (!flower) return;
        var f = new Vec3(list[0].P, 0.06);
        var petal = sp.Accents[0];
        for (var i = 0; i < 6; i++)
        {
            var a = i / 6.0 * Math.Tau;
            var q = f + new Vec3(Math.Cos(a) * 0.08, Math.Sin(a) * 0.08, 0.02);
            c.Clump(q, 0.07, 0.6, f, 0.1, t => petal * (0.75 + 0.35 * t), 0, 1, 0.5, 0, 0);
        }
        c.Clump(f + new Vec3(0, 0, 0.05), 0.04, 0.8, f, 0, _ => new Rgb(0.98, 0.85, 0.3), 0, 2, 0.5, 0, 0);
    }

    /// <summary>A low-poly rock: a squashed lumpy ellipsoid split into flat-shaded facets.</summary>
    private static void Boulder(SpriteCanvas c, FloraSpecies sp, Vec2 at, double radius, double height, DeterministicRng rng)
    {
        var centre = c.Project(new Vec3(at, height * 0.38));
        var rx = radius * c.PixelsPerMetre;
        var ry = Math.Max(rx * 0.45, height * 0.62 * c.PixelsPerMetre);
        var lobes = rng.NextDouble() * Math.Tau;
        var facets = 9 + rng.NextInt(0, 6);
        var seeds = new List<(double U, double V, double Tilt1, double Tilt2)>();
        for (var i = 0; i < facets; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var r = Math.Sqrt(rng.NextDouble());
            seeds.Add((Math.Cos(a) * r, Math.Sin(a) * r, (rng.NextDouble() - 0.5) * 0.5, (rng.NextDouble() - 0.5) * 0.5));
        }
        var rust = sp.Accents.Count > 0 ? sp.Accents[0] : (Rgb?)null;
        var noiseSeed = rng.NextULong();
        for (var y = (int)Math.Floor(centre.Y - ry - 1); y <= (int)Math.Ceiling(centre.Y + ry + 1); y++)
        for (var x = (int)Math.Floor(centre.X - rx - 1); x <= (int)Math.Ceiling(centre.X + rx + 1); x++)
        {
            var du = (x + 0.5 - centre.X) / rx;
            var dv = (y + 0.5 - centre.Y) / ry;
            var ang = Math.Atan2(dv, du);
            var edge = 1 - 0.12 * (0.5 + 0.5 * Math.Sin(ang * 3 + lobes)) - 0.06 * (0.5 + 0.5 * Math.Sin(ang * 5 - lobes * 2));
            var d = Math.Sqrt(du * du + dv * dv);
            if (d > edge) continue;
            // Nearest facet seed: the whole facet shares one normal.
            var best = 0;
            var bestD = double.MaxValue;
            for (var i = 0; i < seeds.Count; i++)
            {
                var e = (du - seeds[i].U) * (du - seeds[i].U) + (dv - seeds[i].V) * (dv - seeds[i].V);
                if (e < bestD) { bestD = e; best = i; }
            }
            var s = seeds[best];
            var sz = Math.Sqrt(Math.Max(0.05, 1 - Math.Min(1, s.U * s.U + s.V * s.V)));
            var n = c.ScreenNormal(s.U + s.Tilt1, -s.V + s.Tilt2 + 0.25, sz);
            var t = c.Light(n) * 0.85 + 0.1 + (SpriteCanvas.Value(x / 2.0, y / 2.0, noiseSeed) - 0.5) * 0.15;
            if (dv > 0.35) t -= (dv - 0.35) * 0.5; // the underside sits in its own shade
            var col = RampOf(sp, t);
            if (rust is { } r && SpriteCanvas.Value(x / 4.0, y / 3.0, noiseSeed + 9) > 0.62) col = col.Lerp(r * (0.7 + 0.5 * t), 0.7);
            c.Paint(x, y, col, Math.Clamp((edge - d) * rx, 0, 1), 0, Math.Max(0, n.Z));
        }
    }

    private static void Stones(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng)
    {
        var count = 3 + rng.NextInt(0, 4);
        var list = new List<(Vec2 P, double R)>();
        for (var i = 0; i < count; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            list.Add((new Vec2(Math.Cos(a), Math.Sin(a)) * plan.Width * 0.4 * Math.Sqrt(rng.NextDouble()), plan.Width * (0.08 + 0.1 * rng.NextDouble())));
        }
        foreach (var (p, r) in list.OrderBy(s => s.P.X + s.P.Y))
            Boulder(c, sp, p, r, r * 1.2, rng);
        c.Outline(sp.Dark * 0.5, 0.45);
    }

    /// <summary>A low drift of fallen leaves (stage R7: shows in autumn): a soft mound, then single leaves of the accent colours over and around it.</summary>
    private static void LeafPile(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng, Func<double, Rgb> ramp)
    {
        var seed = rng.NextULong();
        c.GroundBlob(new Vec2(0, 0), plan.Width * 0.38, (x, y, d) =>
        {
            var n = SpriteCanvas.Value(x / 1.6, y / 1.6, seed) * 0.7 + SpriteCanvas.Value(x / 4.0, y / 4.0, seed + 5) * 0.5;
            return ramp(n * 0.9 + (1 - d) * 0.25);
        }, 0.9, 1, rng.NextULong(), 0.45);
        var leaves = 18 + rng.NextInt(0, 14);
        for (var i = 0; i < leaves; i++)
        {
            var a = rng.NextDouble() * Math.Tau;
            var r = plan.Width * 0.48 * Math.Sqrt(rng.NextDouble());
            var p = new Vec2(Math.Cos(a), Math.Sin(a)) * r;
            var h = plan.Height * Math.Max(0, 1 - r / (plan.Width * 0.45)) * (0.5 + 0.5 * rng.NextDouble());
            var colour = sp.Accents.Count > 0 && rng.NextDouble() < 0.6 ? sp.Accents[rng.NextInt(0, sp.Accents.Count)] : ramp(0.3 + 0.7 * rng.NextDouble());
            var q = new Vec3(p, h);
            var size = plan.Width * (0.045 + 0.03 * rng.NextDouble());
            c.Clump(q, size, 0.55, q, 0, t => (colour * 0.7).Lerp(colour, t), 0, rng.NextULong(), 0.5, 0.3, 0);
        }
    }

    // ----- Shadows -----

    private static SpriteCanvas PaintShadow(ShapePlan plan, IsoProjection iso, double scale, SunLight sun)
    {
        var l = sun.Direction.Normalized();
        // Ground shift per metre of height, shortened: long true shadows float away from their trees
        // and read as separate dark blobs, so the shadow sun stands higher than the shading sun.
        var drop = new Vec2(-l.X / l.Z, -l.Y / l.Z) * ShadowLength;
        var horizontal = new Vec2(l.X, l.Y);
        var hlen = horizontal.Length;
        var along = hlen > 1e-9 ? horizontal / hlen : new Vec2(1, 0);
        var elongation = 1 + (1 / Math.Max(0.3, l.Z) - 1) * ShadowLength;
        var reach = plan.Height * drop.Length + plan.Width;
        var ppm = iso.PixelsPerMetre * scale;
        var size = (int)Math.Ceiling(reach * 2 * ppm * 1.5) + 8;
        var c = new SpriteCanvas(size, size, new Vec2(size / 2.0, size / 2.0), iso, scale, sun);
        var casters = plan.Casters.Select(k => (Centre: k.Centre.Ground + drop * k.Centre.Z, k.Radius,
            Long: k.Radius * Math.Max(1, k.Squash) * elongation)).ToList();
        var trunkEnd = drop * plan.TrunkTop;
        var contact = Math.Max(plan.TrunkRadius * 3, plan.Width * (plan.TrunkTop > 0 ? 0.22 : 0.42));
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var g = c.Unproject(x + 0.5, y + 0.5);
            var cover = 0.0;
            foreach (var (centre, r, len) in casters)
            {
                var d = g - centre;
                var a = Vec2.Dot(d, along) / len;
                var p = (d.X * along.Y - d.Y * along.X) / r;
                var e = Math.Sqrt(a * a + p * p);
                cover = Math.Max(cover, Math.Clamp((1 - e) * 4, 0, 1));
            }
            // Contact shadow round the foot ties the object to the ground.
            var foot = g.Length / contact;
            cover = Math.Max(cover, Math.Clamp((1 - foot) * 2.5, 0, 1) * 0.85);
            if (plan.TrunkRadius > 0 && plan.TrunkTop > 0)
            {
                var ab = trunkEnd;
                var t = Math.Clamp(Vec2.Dot(g, ab) / Math.Max(1e-9, ab.LengthSquared), 0, 1);
                var dist = g.DistanceTo(ab * t);
                cover = Math.Max(cover, Math.Clamp((plan.TrunkRadius * 1.2 - dist) * ppm * 0.7, 0, 1));
            }
            if (cover > 0) c.Paint(x, y, Rgb.Black, cover, 0, 0);
        }
        return c;
    }
}
