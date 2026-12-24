using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;

namespace Settlement.Presentation.Beasts;

/// <summary>
/// Every pose of every beast in one texture (straight RGBA): one sprite per kind, weapon,
/// animation, frame and facing, multiplied by the coat when drawn, and where its eyes are. Apart from the people atlas, which is nearly full.
/// </summary>
public sealed class BeastAtlas
{
    private const int AtlasWidth = 1280;
    private readonly Dictionary<(int Beast, int Variant, int Anim, int Frame, int Facing), (AtlasRect Rect, Vec2[] Eyes)> _sprites;

    private BeastAtlas(int height, int used, byte[] rgba, Dictionary<(int, int, int, int, int), (AtlasRect, Vec2[])> sprites)
    {
        Height = height;
        UsedHeight = used;
        Rgba = rgba;
        _sprites = sprites;
    }

    public int Width => AtlasWidth;
    public int Height { get; }
    public int UsedHeight { get; }
    public byte[] Rgba { get; }
    public int SpriteCount => _sprites.Count;

    public AtlasRect Sprite(BeastLook beast, int variant, int anim, int frame, int facing) =>
        _sprites.TryGetValue((beast.Index, variant, anim, frame, facing), out var s) ? s.Rect : default;

    /// <summary>The eyes that are seen from this side, in atlas pixels from the point on the ground.</summary>
    public IReadOnlyList<Vec2> Eyes(BeastLook beast, int variant, int anim, int frame, int facing) =>
        _sprites.TryGetValue((beast.Index, variant, anim, frame, facing), out var s) ? s.Eyes : [];

    public static BeastAtlas Paint(BeastLooks looks, IsoProjection iso, SunLight? sun = null)
    {
        sun ??= SunLight.Default;
        var jobs = (from beast in looks.Beasts
                    from variant in Enumerable.Range(0, beast.Variants)
                    from facing in Enumerable.Range(0, BeastLooks.Facings)
                    select (beast, variant, facing)).ToList();
        var painted = new List<((int, int, int, int, int) Key, PaintedSprite Sprite, Vec2[] Eyes)>[jobs.Count];
        Parallel.For(0, jobs.Count, j => painted[j] = PaintJob(looks, iso, sun, jobs[j].beast, jobs[j].variant, jobs[j].facing));

        var all = painted.SelectMany(p => p).ToList();
        var (used, height, rgba, places) = SpriteShelf.Pack([.. all.Select(p => p.Sprite)], AtlasWidth);
        var sprites = new Dictionary<(int, int, int, int, int), (AtlasRect, Vec2[])>();
        for (var i = 0; i < all.Count; i++)
        {
            var sp = all[i].Sprite;
            sprites[all[i].Key] = (new AtlasRect(places[i].X, places[i].Y, sp.Width, sp.Height, sp.AnchorX, sp.AnchorY, looks.SpriteScale), all[i].Eyes);
        }
        return new BeastAtlas(height, used, rgba, sprites);
    }

    private static List<((int, int, int, int, int), PaintedSprite, Vec2[])> PaintJob(BeastLooks looks, IsoProjection iso, SunLight sun, BeastLook beast, int variant, int facing)
    {
        var giant = beast.Shape == BeastShape.Giant;
        var reach = giant ? beast.Height * 1.1 : beast.Length * 1.3 + beast.Height;
        var ppm = iso.PixelsPerMetre * looks.SpriteScale;
        var half = reach * Math.Sqrt(2) * ppm;
        var above = beast.Height * (giant ? 1.7 : 2) * iso.HeightScale * ppm + reach * Math.Sqrt(0.5) * ppm;
        var w = (int)Math.Ceiling(half * 2) + 4;
        var h = (int)Math.Ceiling(above + reach * Math.Sqrt(0.5) * ppm) + 4;
        var r = new FigureRaster(w, h, new Vec2(w / 2.0, Math.Ceiling(above) + 2), iso, sun, looks.SpriteScale, looks.Supersample);
        var depth = new float[r.Depth.Length];
        var result = new List<((int, int, int, int, int), PaintedSprite, Vec2[])>();
        for (var a = 0; a < beast.Animations.Count; a++)
            for (var fr = 0; fr < beast.Animations[a].Frames.Count; fr++)
            {
                r.Clear();
                var pose = beast.Animations[a].Frames[fr];
                var (left, right, size) = giant ? BeastShapes.Giant(r, beast, pose, facing, variant) : BeastShapes.Quadruped(r, beast, pose, facing);
                var body = r.Resolve();
                var eyes = new List<Vec2>();
                if (beast.EyesGlow)
                {
                    r.CopyDepthTo(depth);
                    foreach (var eye in new[] { left, right })
                    {
                        r.Clear();
                        r.ClipBy(depth, -0.005);
                        r.Sphere(eye, size, beast.Eyes);
                        if (!r.Resolve().IsEmpty) eyes.Add(r.Offset(eye));
                    }
                }
                result.Add(((beast.Index, variant, a, fr, facing), body, [.. eyes]));
            }
        return result;
    }
}

/// <summary>Bodies of beasts from solid primitives, in metres from the point on the ground under their middle.</summary>
internal static class BeastShapes
{
    /// <summary>A lean four-legged hunter: pointed ears, long muzzle, bushy tail.</summary>
    /// <returns>Its eyes and their radius.</returns>
    public static (Vec3 Left, Vec3 Right, double Radius) Quadruped(FigureRaster r, BeastLook b, BeastPose p, int facing)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var yaw = facing * Math.PI / 4;
        var forward = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
        var up = new Vec3(0, 0, 1);
        var right = Vec3.Cross(forward, up).Normalized();
        Vec3 Sagittal(double fromForward) => forward * Math.Cos(fromForward) + up * Math.Sin(fromForward);

        var h = b.Height;
        var g = b.Girth;
        var pitch = Rad(p.Pitch);
        var axis = Sagittal(pitch);
        var over = Sagittal(pitch + Math.PI / 2);
        var middle = up * (h * (0.8 + p.Bob)) + forward * (h * p.Reach);
        var shoulders = middle + axis * (b.Length * 0.5);
        var hips = middle - axis * (b.Length * 0.5);

        // Trunk: deep chest, tucked belly, a darker back.
        r.Capsule(hips, middle, g * 0.82, g * 0.8, b.Fur);
        r.Capsule(middle, shoulders, g * 0.84, g, b.Fur);
        r.Ellipsoid(shoulders - over * (g * 0.25), axis * (g * 1.25), right * (g * 0.85), over * (g * 1.05), b.Belly);
        r.Capsule(hips + over * (g * 0.3), shoulders + over * (g * 0.42), g * 0.6, g * 0.7, b.Back);

        // Neck with its ruff, head, muzzle, ears.
        var neck = shoulders + axis * (g * 0.5) + over * (g * 0.25);
        var rise = pitch + Rad(38 + p.Head);
        var skull = neck + Sagittal(rise) * (h * 0.34);
        r.Capsule(shoulders + over * (g * 0.2), skull, g * 1.0, g * 0.62, b.Fur);
        r.Capsule(shoulders + over * (g * 0.5), skull + over * (g * 0.12), g * 0.62, g * 0.48, b.Back);
        var gaze = Sagittal(pitch + Rad(-8 + p.Head * 0.7));
        var crown = Sagittal(pitch + Rad(82 + p.Head * 0.7));
        var s = h * 0.155;
        r.Ellipsoid(skull, gaze * (s * 1.15), right * s, crown * s, b.Fur);
        var snout = skull + gaze * (s * 0.7) - crown * (s * 0.1);
        var tip = skull + gaze * (s * 2.05) - crown * (s * 0.3);
        r.Capsule(snout, tip, s * 0.55, s * 0.34, b.Fur);
        r.Sphere(tip + gaze * (s * 0.28) + crown * (s * 0.1), s * 0.2, b.Nose);
        var drop = Rad(p.Jaw * 38);
        var jaw = gaze * Math.Cos(drop) - crown * Math.Sin(drop);
        var hinge = skull + gaze * (s * 0.6) - crown * (s * 0.42);
        if (p.Jaw > 0.15) r.Capsule(hinge + gaze * (s * 0.3), hinge + (jaw + gaze).Normalized() * (s * 1.4), s * 0.3, s * 0.2, b.Mouth);
        r.Capsule(hinge, hinge + jaw * (s * 1.65), s * 0.36, s * 0.22, b.Belly);
        Vec3 Eye(int side) => skull + gaze * (s * 0.88) + right * (side * s * 0.55) + crown * (s * 0.36);
        foreach (var side in new[] { -1, 1 })
        {
            var ear = skull + right * (side * s * 0.55) + crown * (s * 0.6) - gaze * (s * 0.25);
            r.Capsule(ear, ear + crown * (s * 1.0) + right * (side * s * 0.12), s * 0.36, s * 0.08, b.Back);
            r.Sphere(Eye(side), s * 0.17, b.Eyes);
        }

        // Tail, hanging behind and lifted by the pose.
        var root = hips - axis * (g * 0.6) + over * (g * 0.3);
        var swing = -axis * Math.Sin(Rad(22 + p.Tail)) - over * Math.Cos(Rad(22 + p.Tail));
        r.Capsule(root, root + swing * (h * 0.3), g * 0.3, g * 0.48, b.Back);
        r.Capsule(root + swing * (h * 0.3), root + swing * (h * 0.58), g * 0.48, g * 0.14, b.Back);

        // Legs: angles from straight down, forward positive.
        Vec3 Down(double degrees) => forward * Math.Sin(Rad(degrees)) - up * Math.Cos(Rad(degrees));
        var leg = h * 0.8 - g * 0.35 - h * 0.045;
        for (var i = 0; i < 4; i++)
        {
            var side = right * (i % 2 == 0 ? -g * 0.62 : g * 0.62);
            var a = p.Legs[i];
            var bend = p.Bend[i];
            if (i < 2)
            {
                var top = shoulders + side - over * (g * 0.35) - axis * (g * 0.1);
                var knee = top + Down(a) * (leg * 0.52);
                var paw = knee + Down(a - bend) * (leg * 0.48);
                r.Capsule(top, knee, g * 0.48, g * 0.29, b.Fur);
                r.Capsule(knee, paw, g * 0.29, g * 0.24, b.Belly);
                r.Capsule(paw, paw + forward * (h * 0.06), h * 0.06, h * 0.05, b.Fur);
            }
            else
            {
                // Hind leg: the thigh forward, the shank back to the hock, the foot down again.
                var top = hips + side - over * (g * 0.3);
                var knee = top + Down(a + 22) * (leg * 0.4);
                var hock = knee + Down(a - 34 - bend * 0.6) * (leg * 0.38);
                var paw = hock + Down(a + 6 - bend) * (leg * 0.32);
                r.Capsule(top, knee, g * 0.58, g * 0.32, b.Fur);
                r.Capsule(knee, hock, g * 0.33, g * 0.24, b.Fur);
                r.Capsule(hock, paw, g * 0.24, g * 0.23, b.Belly);
                r.Capsule(paw, paw + forward * (h * 0.06), h * 0.06, h * 0.05, b.Fur);
            }
        }
        return (Eye(-1), Eye(1), s * 0.17);
    }

    private static readonly Rgb Bark = Rgb.Parse("#6a4c30"), Wound = Rgb.Parse("#c9a46a"), Leaves = Rgb.Parse("#5d7f36"), Stone = Rgb.Parse("#8f8d88"), DarkStone = Rgb.Parse("#74726e");

    /// <summary>A hunched giant on two legs: long arms, big hands and nose, moss on the back; an uprooted tree or a boulder in the right hand.</summary>
    /// <returns>Its eyes and their radius.</returns>
    public static (Vec3 Left, Vec3 Right, double Radius) Giant(FigureRaster r, BeastLook b, BeastPose p, int facing, int variant)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var yaw = facing * Math.PI / 4;
        var forward = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
        var up = new Vec3(0, 0, 1);
        var right = Vec3.Cross(forward, up).Normalized();
        // Angles from straight down, forward positive.
        Vec3 Down(double degrees) => forward * Math.Sin(Rad(degrees)) - up * Math.Cos(Rad(degrees));

        var h = b.Height;
        var g = b.Girth;
        var wide = b.Length * 0.5;
        var stoop = 16 - p.Pitch;
        var spine = Down(180 - stoop);
        var front = Down(90 - stoop);
        var hips = up * (h * (0.37 + p.Bob)) + forward * (h * p.Reach);
        var chest = hips + spine * (h * 0.33);

        // Trunk: a heavy belly, wide shoulders, moss down the back.
        r.Ellipsoid(hips + spine * (h * 0.03), right * (wide * 0.72), front * (g * 0.95), spine * (h * 0.11), b.Back);
        r.Ellipsoid(hips + spine * (h * 0.14) + front * (g * 0.38), right * (wide * 0.74), front * (g * 0.9), spine * (h * 0.15), b.Belly);
        r.Ellipsoid(hips + spine * (h * 0.15) - front * (g * 0.1), right * (wide * 0.78), front * (g * 0.85), spine * (h * 0.17), b.Fur);
        r.Ellipsoid(chest, right * wide, front * g, spine * (h * 0.15), b.Fur);
        r.Ellipsoid(chest - front * (g * 0.35) + spine * (h * 0.03), right * (wide * 0.86), front * (g * 0.85), spine * (h * 0.14), b.Back);

        // Head low between the shoulders.
        var s = h * 0.095;
        var head = chest + spine * (h * 0.16) + front * (g * 0.62);
        var gaze = Down(82 + p.Head);
        var crown = Down(172 + p.Head);
        r.Ellipsoid(head, gaze * (s * 1.05), right * (s * 1.02), crown * (s * 1.12), b.Fur);
        r.Ellipsoid(head - gaze * (s * 0.3) + crown * (s * 0.42), gaze * (s * 0.95), right * (s * 0.95), crown * (s * 0.8), b.Back);
        r.Ellipsoid(head + gaze * (s * 0.45) - crown * (s * (0.62 + p.Jaw * 0.3)), gaze * (s * 0.72), right * (s * 0.82), crown * (s * 0.42), b.Belly);
        if (p.Jaw > 0.15) r.Ellipsoid(head + gaze * (s * 0.82) - crown * (s * 0.4), gaze * (s * 0.35), right * (s * 0.55), crown * (s * (0.1 + p.Jaw * 0.25)), b.Mouth);
        r.Capsule(head + gaze * (s * 0.85) + crown * (s * 0.2), head + gaze * (s * 1.4) - crown * (s * 0.2), s * 0.24, s * 0.34, b.Nose);
        r.Capsule(head + gaze * (s * 0.8) + crown * (s * 0.5) - right * (s * 0.55), head + gaze * (s * 0.8) + crown * (s * 0.5) + right * (s * 0.55), s * 0.2, s * 0.2, b.Fur);
        Vec3 Eye(int side) => head + gaze * (s * 0.94) + right * (side * s * 0.45) + crown * (s * 0.22);
        foreach (var side in new[] { -1, 1 })
        {
            r.Sphere(Eye(side), s * 0.17, b.Eyes);
            r.Capsule(head + right * (side * s * 0.95), head + right * (side * s * 1.75) + crown * (s * 0.35) - gaze * (s * 0.3), s * 0.3, s * 0.1, b.Fur);
            // Tusks from the lower jaw.
            var tusk = head + gaze * (s * 1.0) - crown * (s * 0.55) + right * (side * s * 0.42);
            r.Capsule(tusk, tusk + crown * (s * 0.42), s * 0.13, s * 0.05, Wound.Lerp(Rgb.White, 0.6));
        }

        // Legs: short and thick, big feet.
        var leg = h * 0.35;
        for (var i = 0; i < 2; i++)
        {
            var top = hips + right * ((i == 0 ? -1 : 1) * wide * 0.42);
            var knee = top + Down(p.Legs[2 + i] + 8) * (leg * 0.48);
            var foot = knee + Down(p.Legs[2 + i] - 8 - p.Bend[2 + i]) * (leg * 0.46);
            r.Capsule(top, knee, g * 0.46, g * 0.34, b.Fur);
            r.Capsule(knee, foot, g * 0.34, g * 0.28, b.Fur);
            r.Capsule(foot - forward * (h * 0.01), foot + forward * (h * 0.075), g * 0.27, g * 0.23, b.Belly);
        }

        // Arms to the knees; the weapon in the right hand.
        var arm = h * 0.45;
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? -1 : 1;
            var top = chest + right * (side * wide * 0.95) + spine * (h * 0.045);
            var elbow = top + (Down(p.Legs[i]) + right * (side * 0.22)).Normalized() * (arm * 0.5);
            var hand = elbow + Down(p.Legs[i] + p.Bend[i]) * (arm * 0.5);
            r.Sphere(top, g * 0.42, b.Back);
            r.Capsule(top, elbow, g * 0.36, g * 0.28, b.Fur);
            r.Capsule(elbow, hand, g * 0.28, g * 0.3, b.Fur);
            r.Sphere(hand, g * 0.36, b.Belly);
            if (i == 1 && b.Weapons.Count > 0) Weapon(r, b.Weapons[variant], h, hand, Down(p.Grip), right);
        }
        return (Eye(-1), Eye(1), s * 0.17);
    }

    private static void Weapon(FigureRaster r, string kind, double h, Vec3 hand, Vec3 way, Vec3 right)
    {
        var across = Vec3.Cross(way, right).Normalized();
        if (kind == "rock")
        {
            // A boulder, a few lumps in one.
            var c = hand + way * (h * 0.13);
            var q = h * 0.14;
            r.Ellipsoid(c, way * (q * 1.1), across * q, right * (q * 1.15), Stone);
            r.Ellipsoid(c + across * (q * 0.45) + right * (q * 0.4), way * (q * 0.75), across * (q * 0.7), right * (q * 0.75), DarkStone);
            r.Ellipsoid(c - across * (q * 0.4) + way * (q * 0.45) - right * (q * 0.35), way * (q * 0.7), across * (q * 0.7), right * (q * 0.7), Stone.Lerp(Rgb.White, 0.12));
            return;
        }
        // A young tree torn out: a stump of roots behind the hand, a ragged crown ahead.
        var root = hand - way * (h * 0.12);
        var tip = hand + way * (h * 0.52);
        r.Capsule(root, tip, h * 0.036, h * 0.022, Bark);
        for (var k = 0; k < 4; k++)
        {
            var turn = k * Math.PI / 2 + 0.5;
            var spread = across * Math.Cos(turn) + right * Math.Sin(turn);
            r.Capsule(root, root - way * (h * 0.045) + spread * (h * 0.055), h * 0.018, h * 0.006, k == 0 ? Wound : Bark);
            var bough = hand + way * (h * (0.28 + 0.07 * k));
            r.Capsule(bough, bough + (way + spread * 1.3).Normalized() * (h * 0.09), h * 0.012, h * 0.006, Bark);
            r.Sphere(bough + (way + spread * 1.3).Normalized() * (h * 0.09), h * 0.062, k % 2 == 0 ? Leaves : Leaves.Lerp(Bark, 0.35));
        }
        r.Sphere(tip, h * 0.065, Leaves);
    }
}
