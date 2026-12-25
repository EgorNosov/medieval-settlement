using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Flora;

/// <summary>
/// Painters of the placed objects (props) that decorate building yards: firewood stacks, barrels,
/// carts, anvils and the like, built from small lit solids (boxes, cylinders, blobs) in the same
/// light and style as the plants. Colours come from the prop's data: trunk = wood/bark,
/// the three colours = its main material, accents = loads and trims.
/// </summary>
public static partial class FloraSprites
{
    private static Rgb Lit(Rgb c, double light) => c * (0.58 + 0.55 * light);

    private static void PaintProp(SpriteCanvas c, FloraSpecies sp, ShapePlan plan, DeterministicRng rng)
    {
        var h = plan.Height;
        var w = plan.Width;
        var yaw = plan.Yaw;
        var along = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
        var across = new Vec3(-Math.Sin(yaw), Math.Cos(yaw), 0);
        var seed = rng.NextULong();
        Rgb Accent(int i, Rgb fallback) => sp.Accents.Count > i ? sp.Accents[i] : fallback;
        // Parts painted far to near: (depth, painter).
        var parts = new List<(double Depth, Action Paint)>();
        void Part(Vec3 at, Action paint) => parts.Add((at.X + at.Y + at.Z * 0.01, paint));

        Rgb Wood(double u, double v, double l, double grain = 5) =>
            Lit(sp.Base.Lerp(sp.Dark, 0.35 * SpriteCanvas.Value(u * grain, v * 0.8, seed)), l);
        Rgb Planks(double u, double v, double l, double board = 0.22) =>
            Lit((v % board < 0.025 ? sp.Dark : sp.Base).Lerp(sp.Light, 0.25 * SpriteCanvas.Value(u * 4, v * 9, seed)), l);
        Rgb Bark(bool cap, double around, double v, double l)
        {
            if (cap)
            {
                var r = Math.Sqrt(around * around + v * v);
                return Lit(sp.Light.Lerp(sp.Base, 0.5 + 0.5 * Math.Sin(r * 60)), l);
            }
            return Lit(sp.Trunk.Lerp(sp.Trunk * 0.7, SpriteCanvas.Value(around * 30, v * 3, seed)), l);
        }

        switch (sp.Shape)
        {
            case FloraShape.Woodpile:
            {
                // Split firewood stacked against a frame: log ends on the long faces.
                var depth = w * 0.42;
                c.Box(new Vec3(0, 0, 0), w, depth, h, yaw, (face, u, v, l) =>
                {
                    if (face is 0 or 2)
                    {
                        var cu = u / 0.17 - Math.Floor(u / 0.17) - 0.5;
                        var row = Math.Floor(v / 0.15);
                        var cv = v / 0.15 - row - 0.5;
                        cu += (row % 2) * 0.25;
                        var d = Math.Sqrt(cu * cu + cv * cv * 1.3);
                        if (d > 0.46) return Lit(sp.Dark * 0.6, l);
                        return Lit(sp.Light.Lerp(sp.Base, 0.4 + 0.4 * Math.Sin(d * 22)), l);
                    }
                    return Lit(sp.Trunk.Lerp(sp.Dark, 0.5 * SpriteCanvas.Value(u * 3, v * 14, seed)), l);
                });
                // A little plank roof on two posts.
                c.Box(new Vec3(0, 0, h), w * 1.08, depth * 1.4, 0.07, yaw, (face, u, v, l) => Lit(sp.Dark * 1.1, l));
                break;
            }
            case FloraShape.LogPile:
            {
                var r = h / 4.6;
                var start = along * (-w / 2);
                (double Y, double Z)[] logs = [(-2 * r, r), (0, r), (2 * r, r), (-r, r * 2.7), (r, r * 2.7), (0, r * 4.4)];
                foreach (var (y, z) in logs)
                {
                    var from = start + across * y + new Vec3(0, 0, z);
                    var centre = from + along * (w / 2);
                    Part(centre, () => c.Cylinder(from, along, w * (0.92 + 0.08 * Math.Abs(Math.Sin(y * 7))), r, Bark, 12));
                }
                break;
            }
            case FloraShape.Barrel:
            {
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h, w / 2, (cap, around, v, l) =>
                {
                    if (cap) return Lit(sp.Dark.Lerp(sp.Base, 0.3), l);
                    var hoop = Math.Abs(v - h * 0.18) < 0.05 || Math.Abs(v - h * 0.82) < 0.05;
                    if (hoop) return Lit(Accent(0, sp.Dark * 0.5), l);
                    var stave = (around * 16) % 1 < 0.1;
                    var bulge = 0.9 + 0.1 * Math.Sin(v / h * Math.PI);
                    return Lit((stave ? sp.Dark : sp.Base) * bulge, l);
                }, 14);
                break;
            }
            case FloraShape.Crate:
            {
                var n = 1 + (int)(seed % 2);
                for (var k = 0; k < n; k++)
                {
                    var size = w * (k == 0 ? 1 : 0.7);
                    var at = k == 0 ? new Vec3(0, 0, 0) : new Vec3(0, 0, h);
                    var hk = k == 0 ? h : h * 0.7;
                    c.Box(at, size, size, hk, yaw + k * 0.3, (face, u, v, l) =>
                    {
                        var edge = u < 0.05 || v < 0.05 || v > hk - 0.05 || (face != 4 && Math.Abs(u - size) < 0.05);
                        return edge ? Lit(sp.Dark, l) : Planks(u, v, l, 0.18);
                    });
                }
                break;
            }
            case FloraShape.Sacks:
            {
                var n = 2 + (int)(seed % 2);
                for (var k = 0; k < n; k++)
                {
                    var off = across * ((k - (n - 1) / 2.0) * w * 0.42) + along * ((k % 2) * 0.15);
                    var centre = off + new Vec3(0, 0, h * 0.42);
                    Part(centre, () =>
                    {
                        c.Blob(centre, w * 0.3, 1.35, t => RampOf(sp, t), seed + (ulong)k * 7);
                        c.Blob(centre + new Vec3(0, 0, h * 0.5), w * 0.1, 1, t => RampOf(sp, t - 0.15), seed + 3);
                    });
                }
                break;
            }
            case FloraShape.HayBale:
                c.Box(new Vec3(0, 0, 0), w, w * 0.62, h, yaw, (face, u, v, l) =>
                {
                    if (Math.Abs(u - w * 0.3) < 0.035 || Math.Abs(u - w * 0.7) < 0.035) return Lit(sp.Dark * 0.7, l);
                    var straw = SpriteCanvas.Value(u * 2, v * 22, seed);
                    return Lit(sp.Base.Lerp(straw > 0.5 ? sp.Light : sp.Dark, Math.Abs(straw - 0.5)), l);
                });
                break;
            case FloraShape.Haystack:
            {
                // A cone of hay on a short drum, with a pole through the top.
                const int sides = 14;
                var r = w / 2;
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h * 0.35, r, (cap, around, v, l) =>
                    Lit(sp.Base.Lerp(sp.Light, SpriteCanvas.Value(around * 40, v * 10, seed) * 0.5), l), sides);
                var apex = new Vec3(0, 0, h);
                for (var i = 0; i < sides; i++)
                {
                    var a0 = Math.Tau * i / sides;
                    var a1 = Math.Tau * (i + 1) / sides;
                    var p0 = new Vec3(Math.Cos(a0) * r, Math.Sin(a0) * r, h * 0.35);
                    var p1 = new Vec3(Math.Cos(a1) * r, Math.Sin(a1) * r, h * 0.35);
                    var n = Vec3.Cross(p1 - p0, apex - p0);
                    if (Vec3.Dot(n, (p0 + p1) * 0.5 - new Vec3(0, 0, h * 0.5)) < 0) n = -n;
                    if (Vec3.Dot(n, c.ToViewer) <= 0) continue;
                    c.Facet([p0, p1, apex], (u, v, l) => Lit(sp.Base.Lerp(sp.Light, SpriteCanvas.Value(u * 6, v * 12, seed) * 0.6), l));
                }
                c.Cylinder(apex - new Vec3(0, 0, 0.2), new Vec3(0, 0, 1), 0.5, 0.04, (cap, a, v, l) => Lit(sp.Trunk, l), 6);
                break;
            }
            case FloraShape.Anvil:
            {
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h * 0.55, w * 0.32, Bark, 12);
                var metal = Accent(0, new Rgb(0.32, 0.33, 0.36));
                c.Box(new Vec3(0, 0, h * 0.55), w * 0.55, w * 0.26, h * 0.18, yaw, (f, u, v, l) => Lit(metal * 0.8, l));
                c.Box(new Vec3(0, 0, h * 0.73), w * 0.8, w * 0.3, h * 0.2, yaw, (f, u, v, l) => Lit(f == 4 ? metal * 1.25 : metal, l));
                c.Box(new Vec3(0, 0, h * 0.75) + along * (w * 0.46), w * 0.18, w * 0.16, h * 0.14, yaw, (f, u, v, l) => Lit(metal, l));
                break;
            }
            case FloraShape.Cart:
            case FloraShape.LogCart:
            case FloraShape.HayCart:
            {
                var wheelR = h * 0.38;
                var bedZ = wheelR * 1.05;
                var bedW = w * 0.48;
                // Far wheel, bed, load, near wheel; shafts in front.
                var farSide = Vec3.Dot(across, c.ToViewer) > 0 ? -1.0 : 1.0;
                void Wheel(double side) => c.Cylinder(across * (side * (bedW / 2 + 0.07)) + new Vec3(0, 0, wheelR), across, 0.09 * side, wheelR,
                    (cap, around, v, l) =>
                    {
                        if (!cap) return Lit(sp.Dark, l);
                        var rr = Math.Sqrt(around * around + v * v);
                        var spoke = Math.Abs(Math.Sin(Math.Atan2(v, around) * 3)) < 0.18;
                        return rr > wheelR * 0.82 ? Lit(sp.Dark, l) : spoke || rr < wheelR * 0.2 ? Lit(sp.Base, l) : Lit(sp.Dark * 0.55, l);
                    }, 16);
                Wheel(farSide);
                c.Box(new Vec3(0, 0, bedZ), w * 0.8, bedW, 0.3, yaw, (face, u, v, l) => Planks(u, v, l, 0.12));
                if (sp.Shape == FloraShape.LogCart)
                    foreach (var y in new[] { -0.15, 0.15, 0.0 })
                    {
                        var from = along * (-w * 0.42) + across * (y * bedW * 1.6) + new Vec3(0, 0, bedZ + 0.4 + (y == 0 ? 0.22 : 0));
                        c.Cylinder(from, along, w * 0.84, 0.13, Bark, 10);
                    }
                if (sp.Shape == FloraShape.HayCart)
                    c.Blob(new Vec3(0, 0, bedZ + 0.55), w * 0.42, 0.7, t => Accent(0, sp.Light).Lerp(sp.Light, 0.3) * (0.62 + 0.5 * t), seed);
                Wheel(-farSide);
                foreach (var side in new[] { -1.0, 1.0 })
                    c.Box(along * (w * 0.55) + across * (side * bedW * 0.38) + new Vec3(0, 0, bedZ * 0.7), w * 0.45, 0.06, 0.06, yaw, (f, u, v, l) => Lit(sp.Dark, l));
                break;
            }
            case FloraShape.Stump:
            {
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h, w / 2, Bark, 12);
                if (sp.Accents.Count > 0)
                {
                    // An axe stuck in the top.
                    var metal = sp.Accents[0];
                    c.Box(new Vec3(0, 0, h) + along * 0.05, 0.05, 0.18, 0.14, yaw, (f, u, v, l) => Lit(metal, l));
                    c.Cylinder(new Vec3(0, 0, h + 0.1) + along * 0.05, (along + new Vec3(0, 0, 0.6)).Normalized(), 0.55, 0.025, (cap, a, v, l) => Lit(sp.Base, l), 6);
                }
                break;
            }
            case FloraShape.StoneBlocks:
            {
                (double X, double Y, double Z, double S)[] blocks = [(-0.3, -0.2, 0, 1), (0.35, -0.1, 0, 0.9), (0, 0.3, 0, 0.85), (0.05, -0.05, 1, 0.8)];
                foreach (var (x, y, z, sz) in blocks)
                {
                    var at = along * (x * w) + across * (y * w) + new Vec3(0, 0, z * h * 0.5);
                    Part(at, () => c.Box(at, w * 0.45 * sz, w * 0.32 * sz, h * 0.5 * sz, yaw + x * 0.3, (f, u, v, l) =>
                    {
                        var chisel = SpriteCanvas.Value(u * 12, v * 12, seed) * 0.25;
                        return Lit((f == 4 ? sp.Light : sp.Base).Lerp(sp.Dark, chisel), l);
                    }));
                }
                break;
            }
            case FloraShape.OrePile:
            case FloraShape.Rubble:
            {
                var n = 7 + (int)(seed % 4);
                var prng = new DeterministicRng(seed);
                for (var k = 0; k < n; k++)
                {
                    var a = prng.NextDouble() * Math.Tau;
                    var r = Math.Sqrt(prng.NextDouble()) * w * 0.38;
                    var size = w * (0.12 + 0.1 * prng.NextDouble());
                    var centre = new Vec3(Math.Cos(a) * r, Math.Sin(a) * r * 0.7, size * 0.6 + (1 - r / (w * 0.4)) * h * 0.4);
                    var rust = sp.Accents.Count > 0 && k % 3 == 0;
                    var kk = k;
                    Part(centre, () => c.Blob(centre, size, 0.75, t => rust ? sp.Accents[0] * (0.6 + 0.5 * t) : RampOf(sp, t), seed + (ulong)kk, 0.2));
                }
                if (sp.Shape == FloraShape.Rubble)
                    for (var k = 0; k < 2; k++)
                    {
                        var from = across * ((k - 0.5) * w * 0.4) + along * (-w * 0.35) + new Vec3(0, 0, 0.12);
                        var dir = (along + across * (k == 0 ? 0.4 : -0.3) + new Vec3(0, 0, 0.15)).Normalized();
                        Part(from + dir * (w * 0.35), () => c.Box(from + dir * (w * 0.35), w * 0.7, 0.16, 0.06, yaw + (k == 0 ? 0.4 : -0.3),
                            (f, u, v, l) => Lit(sp.Trunk, l)));
                    }
                break;
            }
            case FloraShape.Debris:
            {
                // Fallen boards and broken shingles (stage R9e: a damaged building's yard): boards
                // lying crossed at odd angles, one leaning up on the others, chips between them.
                var prng = new DeterministicRng(seed);
                var boards = 4 + (int)(seed % 3);
                for (var k = 0; k < boards; k++)
                {
                    var a = yaw + (prng.NextDouble() - 0.5) * 2.2;
                    var off = along * ((prng.NextDouble() - 0.5) * w * 0.5) + across * ((prng.NextDouble() - 0.5) * w * 0.35);
                    var lean = k == boards - 1 ? 0.35 : 0.04 * k;
                    var at = off + new Vec3(0, 0, 0.03 * k + lean * 0.5);
                    var length = w * (0.45 + 0.3 * prng.NextDouble());
                    var tone = prng.NextDouble();
                    Part(at, () => c.Box(at, length, 0.2, 0.05, a, (f, u, v, l) =>
                        Lit((f == 4 ? sp.Light : sp.Base).Lerp(sp.Dark, 0.5 * tone + 0.3 * SpriteCanvas.Value(u * 6, v * 2, seed)), l)));
                }
                for (var k = 0; k < 5; k++)
                {
                    var at = along * ((prng.NextDouble() - 0.5) * w * 0.7) + across * ((prng.NextDouble() - 0.5) * w * 0.45);
                    var size = 0.08 + 0.05 * prng.NextDouble();
                    Part(at, () => c.Box(at, size, size * 0.7, 0.04, yaw + k, (f, u, v, l) => Lit(sp.Dark, l)));
                }
                break;
            }
            case FloraShape.Basket:
            {
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h, w / 2, (cap, around, v, l) =>
                {
                    if (cap) return Lit(Accent(0, sp.Dark), l * 0.9) * (0.85 + 0.3 * SpriteCanvas.Value(around * 18, v * 18, seed));
                    var weave = ((int)(around * 24) + (int)(v / 0.06)) % 2 == 0;
                    return Lit(weave ? sp.Base : sp.Light, l);
                }, 12);
                break;
            }
            case FloraShape.Trough:
                c.Box(new Vec3(0, 0, 0), w, w * 0.4, h, yaw, (face, u, v, l) =>
                    face == 4
                        ? (u > 0.07 && u < w * 0.4 - 0.07 && v > 0.07 && v < w - 0.07 ? Accent(0, new Rgb(0.3, 0.45, 0.55)) * (0.85 + 0.3 * l) : Lit(sp.Dark, l))
                        : Planks(u, v, l, 0.15));
                break;
            case FloraShape.Bench:
            {
                foreach (var x in new[] { -0.38, 0.38 })
                    c.Box(along * (x * w), 0.08, w * 0.28, h * 0.8, yaw, (f, u, v, l) => Lit(sp.Dark, l));
                c.Box(new Vec3(0, 0, h * 0.8), w, w * 0.32, h * 0.2, yaw, (f, u, v, l) => Wood(u, v, l));
                break;
            }
            case FloraShape.Sign:
            {
                c.Box(new Vec3(0, 0, 0), 0.12, 0.12, h, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                c.Box(new Vec3(0, 0, h * 0.92) + along * (w * 0.35), w * 0.75, 0.06, 0.06, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                var board = Accent(0, sp.Light);
                c.Box(new Vec3(0, 0, h * 0.5) + along * (w * 0.45), w * 0.55, 0.05, h * 0.36, yaw, (f, u, v, l) =>
                {
                    var cu = u - w * 0.275;
                    var cv = v - h * 0.18;
                    var emblem = Math.Sqrt(cu * cu + cv * cv) < Math.Min(w, h) * 0.08;
                    return emblem && f is 0 or 2 ? Lit(board, l) : Planks(u, v, l, 0.1);
                });
                break;
            }
            case FloraShape.Target:
            {
                foreach (var x in new[] { -0.25, 0.25 })
                    c.Box(along * (x * w), 0.07, 0.07, h * 0.75, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                var red = Accent(0, new Rgb(0.7, 0.15, 0.12));
                c.Cylinder(new Vec3(0, 0, h * 0.55) - across * 0.06, across, 0.12, w * 0.42, (cap, a, v, l) =>
                {
                    if (!cap) return Lit(sp.Dark, l);
                    var ring = (int)(Math.Sqrt(a * a + v * v) / (w * 0.42) * 5);
                    return Lit(ring % 2 == 0 ? red : sp.Light, l);
                }, 18);
                break;
            }
            case FloraShape.WeaponRack:
            {
                foreach (var x in new[] { -0.45, 0.45 })
                    c.Box(along * (x * w), 0.09, 0.09, h * 0.6, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                c.Box(new Vec3(0, 0, h * 0.55), w, 0.08, 0.07, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                var metal = Accent(0, new Rgb(0.6, 0.62, 0.66));
                for (var k = 0; k < 4; k++)
                {
                    var foot = along * ((k - 1.5) * w * 0.24) - across * 0.25;
                    var dir = (new Vec3(0, 0, 1) + across * 0.22).Normalized();
                    c.Cylinder(foot, dir, h, 0.025, (cap, a, v, l) => v > h * 0.86 ? Lit(metal, l) : Lit(sp.Base, l), 6);
                }
                break;
            }
            case FloraShape.Garden:
            {
                // Beds of soil with rows of greens (lies on the ground).
                c.Box(new Vec3(0, 0, 0), w, w * 0.7, 0.08, yaw, (f, u, v, l) => Lit(sp.Trunk.Lerp(sp.Trunk * 0.7, SpriteCanvas.Value(u * 8, v * 8, seed)), l));
                var rows = 4;
                for (var r = 0; r < rows; r++)
                for (var k = 0; k < 5; k++)
                {
                    var centre = along * ((k - 2) * w * 0.18) + across * ((r - 1.5) * w * 0.16) + new Vec3(0, 0, 0.14);
                    var rr = r;
                    Part(centre, () => c.Blob(centre, w * 0.07, 0.8, t => RampOf(sp, t + (rr % 2) * 0.1), seed + (ulong)(rr * 5 + k), 0.3));
                }
                break;
            }
            case FloraShape.Grave:
            {
                // A long mound with some grass on it, a wooden cross at the head.
                for (var k = 0; k < 5; k++)
                {
                    var centre = along * ((k - 2) * w * 0.17 + w * 0.06) + new Vec3(0, 0, 0.07);
                    var n = k;
                    Part(centre, () => c.Blob(centre, w * 0.19, 0.55, t => n % 2 == 0 ? RampOf(sp, t) : RampOf(sp, t).Lerp(Accent(0, sp.Base), 0.35), seed + (ulong)n, 0.12));
                }
                var head = along * (-w * 0.44);
                Part(head, () =>
                {
                    c.Box(head, 0.09, 0.09, h, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                    c.Box(head + new Vec3(0, 0, h * 0.62), 0.09, h * 0.5, 0.09, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                });
                break;
            }
            case FloraShape.Flowerbed:
            {
                c.Box(new Vec3(0, 0, 0), w, w * 0.45, 0.1, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                var prng = new DeterministicRng(seed);
                for (var k = 0; k < 14; k++)
                {
                    var centre = along * ((prng.NextDouble() - 0.5) * w * 0.9) + across * ((prng.NextDouble() - 0.5) * w * 0.35) + new Vec3(0, 0, 0.16);
                    var colour = sp.Accents.Count > 0 ? sp.Accents[prng.NextInt(0, sp.Accents.Count)] : sp.Light;
                    var leaf = k % 2 == 0;
                    Part(centre, () => c.Blob(centre, w * (leaf ? 0.07 : 0.045), 0.8, t => leaf ? RampOf(sp, t) : colour * (0.7 + 0.4 * t), seed + 11, 0.3));
                }
                break;
            }
            case FloraShape.Oven:
            {
                c.Blob(new Vec3(0, 0, h * 0.42), w * 0.5, h / w * 1.1, t => RampOf(sp, t), seed, 0.04);
                // Mouth on the side towards the viewer.
                var mouth = new Vec3(c.ToViewer.X, c.ToViewer.Y, 0).Normalized() * (w * 0.47);
                var side = new Vec3(-mouth.Y, mouth.X, 0).Normalized() * (w * 0.14);
                c.Facet([mouth - side, mouth + side, mouth + side + new Vec3(0, 0, h * 0.42), mouth - side + new Vec3(0, 0, h * 0.42)],
                    (u, v, l) => Accent(0, new Rgb(0.12, 0.08, 0.06)));
                break;
            }
            case FloraShape.Beehive:
            {
                c.Box(new Vec3(0, 0, 0), w * 0.9, w * 0.9, h * 0.25, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                c.Blob(new Vec3(0, 0, h * 0.62), w * 0.42, h / w * 0.95, t =>
                    RampOf(sp, t), seed, 0.03);
                var mouth = new Vec3(c.ToViewer.X, c.ToViewer.Y, 0).Normalized() * (w * 0.36);
                c.Blob(mouth + new Vec3(0, 0, h * 0.4), 0.05, 0.7, t => sp.Dark * 0.3, seed, 0);
                break;
            }
            case FloraShape.Dummy:
            {
                c.Box(new Vec3(0, 0, 0), 0.1, 0.1, h, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                c.Box(new Vec3(0, 0, h * 0.68), w, 0.08, 0.08, yaw, (f, u, v, l) => Lit(sp.Trunk, l));
                c.Blob(new Vec3(0, 0, h * 0.5), w * 0.2, 1.6, t => RampOf(sp, t), seed);
                c.Blob(new Vec3(0, 0, h * 0.92), w * 0.13, 1, t => RampOf(sp, t + 0.1), seed + 1);
                break;
            }
            case FloraShape.Banner:
            {
                c.Cylinder(new Vec3(0, 0, 0), new Vec3(0, 0, 1), h, 0.04, (cap, a, v, l) => Lit(sp.Trunk, l), 6);
                var cloth = Accent(0, sp.Base);
                var top = new Vec3(0, 0, h * 0.95);
                var fly = along * (w * 0.8);
                c.Facet([top, top + fly + new Vec3(0, 0, -0.08), top + fly + new Vec3(0, 0, -h * 0.35), top + new Vec3(0, 0, -h * 0.4)],
                    (u, v, l) => Lit(cloth.Lerp(sp.Light, Math.Abs(Math.Sin(u * 9)) * 0.2), Math.Max(l, 0.4)));
                break;
            }
            case FloraShape.Millstones:
            {
                for (var k = 0; k < 2; k++)
                {
                    var from = along * ((k - 0.5) * w * 0.35) + new Vec3(0, 0, w * 0.4);
                    var kk = k;
                    Part(from, () => c.Cylinder(from - across * 0.1, across, 0.2, w * 0.4, (cap, a, v, l) =>
                    {
                        if (!cap) return Lit(sp.Dark, l);
                        var rr = Math.Sqrt(a * a + v * v);
                        return rr < w * 0.06 ? Lit(sp.Dark * 0.5, l) : Lit(sp.Base.Lerp(sp.Light, SpriteCanvas.Value(a * 10, v * 10, seed + (ulong)kk) * 0.5), l);
                    }, 16));
                }
                break;
            }
            case FloraShape.Fence:
            {
                // One span: two posts and two rails along the yaw.
                foreach (var x in new[] { -0.5, 0.5 })
                    Part(along * (x * w), () => c.Box(along * (x * w), 0.1, 0.1, h, yaw, (f, u, v, l) => Lit(sp.Trunk, l)));
                foreach (var z in new[] { 0.35, 0.75 })
                    Part(new Vec3(0, 0, z * h), () => c.Box(new Vec3(0, 0, z * h), w, 0.05, 0.07, yaw, (f, u, v, l) => Wood(u, v, l)));
                break;
            }
        }
        foreach (var (_, paint) in parts.OrderBy(p => p.Depth)) paint();
    }
}
