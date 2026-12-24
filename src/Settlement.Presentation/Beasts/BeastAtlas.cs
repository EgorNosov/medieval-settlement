using Settlement.Core.Geometry;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;

namespace Settlement.Presentation.Beasts;

/// <summary>
/// Every pose of every beast in one texture (straight RGBA): one sprite per kind, animation, frame
/// and facing, multiplied by the coat when drawn. Apart from the people atlas, which is nearly full.
/// </summary>
public sealed class BeastAtlas
{
    private const int AtlasWidth = 1024;
    private readonly Dictionary<(int Beast, int Anim, int Frame, int Facing), AtlasRect> _rects;

    private BeastAtlas(int height, int used, byte[] rgba, Dictionary<(int, int, int, int), AtlasRect> rects)
    {
        Height = height;
        UsedHeight = used;
        Rgba = rgba;
        _rects = rects;
    }

    public int Width => AtlasWidth;
    public int Height { get; }
    public int UsedHeight { get; }
    public byte[] Rgba { get; }
    public int SpriteCount => _rects.Count;

    public AtlasRect Sprite(BeastLook beast, int anim, int frame, int facing) => _rects.GetValueOrDefault((beast.Index, anim, frame, facing));

    public static BeastAtlas Paint(BeastLooks looks, IsoProjection iso, SunLight? sun = null)
    {
        sun ??= SunLight.Default;
        var keys = new List<(int, int, int, int)>();
        var sprites = new List<PaintedSprite>();
        foreach (var beast in looks.Beasts)
        {
            var reach = beast.Length * 1.3 + beast.Height;
            var ppm = iso.PixelsPerMetre * looks.SpriteScale;
            var half = reach * Math.Sqrt(2) * ppm;
            var above = beast.Height * 2 * iso.HeightScale * ppm + reach * Math.Sqrt(0.5) * ppm;
            var w = (int)Math.Ceiling(half * 2) + 4;
            var h = (int)Math.Ceiling(above + reach * Math.Sqrt(0.5) * ppm) + 4;
            var r = new FigureRaster(w, h, new Vec2(w / 2.0, Math.Ceiling(above) + 2), iso, sun, looks.SpriteScale, looks.Supersample);
            for (var a = 0; a < beast.Animations.Count; a++)
                for (var fr = 0; fr < beast.Animations[a].Frames.Count; fr++)
                    for (var f = 0; f < BeastLooks.Facings; f++)
                    {
                        r.Clear();
                        BeastShapes.Quadruped(r, beast, beast.Animations[a].Frames[fr], f);
                        keys.Add((beast.Index, a, fr, f));
                        sprites.Add(r.Resolve());
                    }
        }
        var (used, height, rgba, places) = SpriteShelf.Pack(sprites, AtlasWidth);
        var rects = new Dictionary<(int, int, int, int), AtlasRect>();
        for (var i = 0; i < keys.Count; i++)
            rects[keys[i]] = new AtlasRect(places[i].X, places[i].Y, sprites[i].Width, sprites[i].Height, sprites[i].AnchorX, sprites[i].AnchorY, looks.SpriteScale);
        return new BeastAtlas(height, used, rgba, rects);
    }
}

/// <summary>Bodies of beasts from solid primitives, in metres from the point on the ground under their middle.</summary>
internal static class BeastShapes
{
    /// <summary>A lean four-legged hunter: pointed ears, long muzzle, bushy tail.</summary>
    public static void Quadruped(FigureRaster r, BeastLook b, BeastPose p, int facing)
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
        foreach (var side in new[] { -1, 1 })
        {
            var ear = skull + right * (side * s * 0.55) + crown * (s * 0.6) - gaze * (s * 0.25);
            r.Capsule(ear, ear + crown * (s * 1.0) + right * (side * s * 0.12), s * 0.36, s * 0.08, b.Back);
            r.Sphere(skull + gaze * (s * 0.88) + right * (side * s * 0.55) + crown * (s * 0.36), s * 0.17, b.Eyes);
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
    }
}
