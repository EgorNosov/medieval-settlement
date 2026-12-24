using Settlement.Presentation.Colour;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.People;

/// <summary>
/// Painters of the biped's body, wardrobe and props from primitives hung on <see cref="FigureRig"/>.
/// Tinted layers are painted in greys (light = the person's colour, dark = shade and details) and
/// coloured when drawn; untinted ones in their own colours.
/// </summary>
internal static class FigureShapes
{
    private static readonly Rgb Grey = new(0.96, 0.96, 0.96);
    private static readonly Rgb Wood = Rgb.Parse("#7a5634");
    private static readonly Rgb DarkWood = Rgb.Parse("#553a22");
    private static readonly Rgb Steel = Rgb.Parse("#a9b0b8");

    public static readonly IReadOnlySet<string> ToolKinds = new HashSet<string>(StringComparer.Ordinal)
        { "axe", "club", "pickaxe", "hammer", "sickle", "knife", "spear", "sword", "bow", "shield", "banner", "staff", "book", "bucket", "basket", "seedbag", "ladle" };
    public static readonly IReadOnlySet<string> LoadKinds = new HashSet<string>(StringComparer.Ordinal)
        { "sack", "log", "stone", "ore", "bundle", "crate", "firewood", "bread", "coins" };
    public static readonly IReadOnlySet<string> PropKinds = new HashSet<string>(ToolKinds.Concat(LoadKinds), StringComparer.Ordinal);

    public static IReadOnlySet<string> PartKinds(PersonSlot slot) => slot switch
    {
        PersonSlot.Legs => Set("trousers", "hose"),
        PersonSlot.Feet => Set("shoes", "boots"),
        PersonSlot.Body => Set("tunic", "dress", "shirt", "robe", "mail"),
        PersonSlot.Over => Set("apron", "cloak", "vest", "tabard", "shawl", "mantle"),
        PersonSlot.Beard => Set("short", "long", "braided", "moustache", "forked"),
        PersonSlot.Hair => Set("bald", "short", "long", "bun", "braids", "ponytail", "mane", "crop"),
        PersonSlot.Headwear => Set("cap", "hood", "kerchief", "hat", "helmet", "wreath"),
        PersonSlot.Ornament => Set("leaves", "twigs", "beads"),
        _ => Set(),
    };

    private static HashSet<string> Set(params string[] s) => new(s, StringComparer.Ordinal);

    /// <summary>Props held in the left hand or on the left arm.</summary>
    public static bool LeftHanded(string kind) => kind is "bow" or "shield" or "basket";

    // =====================================================================
    // Body
    // =====================================================================

    /// <summary>The naked body in greys (multiplied by the skin colour): limbs, torso, head and the race's features.</summary>
    public static void Body(FigureRaster r, FigureRig g, RaceLook race, bool head = true, bool torso = true)
    {
        var skin = Grey;
        if (torso)
        {
            // Legs, feet.
            r.Capsule(g.HipL, g.KneeL, g.ThighRadius, g.ShinRadius * 1.1, skin);
            r.Capsule(g.HipR, g.KneeR, g.ThighRadius, g.ShinRadius * 1.1, skin);
            r.Capsule(g.KneeL, g.AnkleL, g.ShinRadius * 1.05, g.ShinRadius * 0.75, skin);
            r.Capsule(g.KneeR, g.AnkleR, g.ShinRadius * 1.05, g.ShinRadius * 0.75, skin);
            Foot(r, g, g.AnkleL, 1, skin);
            Foot(r, g, g.AnkleR, 1, skin);
            // Hips, belly, chest.
            r.Ellipsoid(g.Waist, g.Right * g.HipSide, g.Forward * g.HipFront, g.TorsoUp * g.HipUp, skin);
            r.Ellipsoid(g.Chest, g.Right * g.ChestSide, g.Forward * g.ChestFront, g.TorsoUp * g.ChestUp, skin);
            if (g.Build.Belly > 0)
                r.Ellipsoid(g.Waist + g.TorsoUp * (g.TorsoLength * 0.18) + g.Forward * (g.HipFront * 0.25),
                    g.Right * (g.HipSide * 0.95), g.Forward * (g.HipFront * (1 + g.Build.Belly * 0.5)), g.TorsoUp * (g.HipUp * 1.1), skin);
            // Arms and hands.
            Arm(r, g, g.ShoulderL, g.ElbowL, g.HandL, skin);
            Arm(r, g, g.ShoulderR, g.ElbowR, g.HandR, skin);
            r.Capsule(g.NeckBase - g.TorsoUp * 0.03, g.HeadCentre - g.Up * (g.HeadRadiusUp * 0.6), g.HeadRadiusSide * 0.45, g.HeadRadiusSide * 0.42, skin);
        }
        if (head) Head(r, g, race, skin);
    }

    private static void Arm(FigureRaster r, FigureRig g, Vec3 shoulder, Vec3 elbow, Vec3 hand, Rgb c)
    {
        r.Capsule(shoulder, elbow, g.UpperArmRadius * 1.1, g.ForearmRadius, c);
        r.Capsule(elbow, hand, g.ForearmRadius, g.ForearmRadius * 0.75, c);
        r.Sphere(hand, g.HandRadius, c);
    }

    private static void Foot(FigureRaster r, FigureRig g, Vec3 ankle, double inflate, Rgb c)
    {
        var len = g.FootLength * 0.5 * inflate;
        var centre = new Vec3(ankle.X, ankle.Y, Math.Max(0.035 * inflate, ankle.Z - 0.03)) + g.Forward * (len * 0.45);
        r.Ellipsoid(centre, g.Forward * len, g.Right * (len * 0.42 * inflate), g.Up * (0.04 * inflate), c);
    }

    private static void Head(FigureRaster r, FigureRig g, RaceLook race, Rgb skin)
    {
        var h = g.HeadCentre;
        r.Ellipsoid(h, g.Right * g.HeadRadiusSide, g.Forward * g.HeadRadiusFront, g.Up * g.HeadRadiusUp, skin);
        // Jaw: a little lower and forward.
        r.Ellipsoid(h - g.Up * (g.HeadRadiusUp * 0.45) + g.Forward * (g.HeadRadiusFront * 0.12),
            g.Right * (g.HeadRadiusSide * 0.8), g.Forward * (g.HeadRadiusFront * 0.8), g.Up * (g.HeadRadiusUp * 0.5), skin);
        // Nose.
        var nose = race.Nose;
        r.Ellipsoid(h + g.Forward * (g.HeadRadiusFront * 0.95) - g.Up * (g.HeadRadiusUp * 0.12),
            g.Right * (g.HeadRadiusSide * 0.14 * nose), g.Forward * (g.HeadRadiusFront * 0.16 * nose), g.Up * (g.HeadRadiusUp * 0.2 * nose), skin);
        // Brow ridge (dwarves).
        if (race.Brow > 0)
            r.Ellipsoid(h + g.Forward * (g.HeadRadiusFront * 0.78) + g.Up * (g.HeadRadiusUp * 0.18),
                g.Right * (g.HeadRadiusSide * 0.75), g.Forward * (g.HeadRadiusFront * 0.22 * race.Brow), g.Up * (g.HeadRadiusUp * 0.12), skin * 0.85);
        // Eyes.
        var eye = new Rgb(0.16, 0.13, 0.12);
        foreach (var side in new[] { -1.0, 1.0 })
            r.Sphere(h + g.Forward * (g.HeadRadiusFront * 0.84) + g.Right * (side * g.HeadRadiusSide * 0.4) + g.Up * (g.HeadRadiusUp * 0.04),
                g.HeadHeight * 0.075, eye);
        // Ears.
        foreach (var side in new[] { -1.0, 1.0 })
        {
            var at = h + g.Right * (side * g.HeadRadiusSide * 0.96) - g.Forward * (g.HeadRadiusFront * 0.08);
            switch (race.Ears)
            {
                case "pointed":
                    // Long, swept up and back.
                    var dir = (g.Right * (side * 0.55) + g.Up * 0.65 - g.Forward * 0.5).Normalized();
                    r.Capsule(at, at + dir * (g.HeadRadiusUp * 0.85), g.HeadRadiusUp * 0.16, g.HeadRadiusUp * 0.03, skin);
                    break;
                case "large":
                    r.Ellipsoid(at, g.Right * (g.HeadRadiusSide * 0.16), g.Forward * (g.HeadRadiusFront * 0.24), g.Up * (g.HeadRadiusUp * 0.3), skin);
                    break;
                default:
                    r.Ellipsoid(at, g.Right * (g.HeadRadiusSide * 0.12), g.Forward * (g.HeadRadiusFront * 0.17), g.Up * (g.HeadRadiusUp * 0.22), skin);
                    break;
            }
        }
    }

    // =====================================================================
    // Wardrobe
    // =====================================================================

    /// <summary>Paints one part (garment or head item). Head items are painted on the rest pose.</summary>
    public static void Part(FigureRaster r, FigureRig g, PartLook p)
    {
        var tinted = p.Tint != TintKey.None;
        var c = tinted ? Grey : p.Colour;
        var dark = c * 0.6;
        var grow = p.Param("loose", 1);
        switch (p.Slot)
        {
            case PersonSlot.Legs:
            {
                var t = 1.12 * grow;
                foreach (var (hip, knee, ankle) in new[] { (g.HipL, g.KneeL, g.AnkleL), (g.HipR, g.KneeR, g.AnkleR) })
                {
                    r.Capsule(hip, knee, g.ThighRadius * t + 0.006, g.ShinRadius * 1.1 * t + 0.006, c);
                    var end = p.Kind == "hose" ? ankle : knee + (ankle - knee) * 0.92;
                    r.Capsule(knee, end, g.ShinRadius * 1.05 * t + 0.006, g.ShinRadius * 0.8 * t + 0.006, c);
                }
                r.Ellipsoid(g.Waist - g.TorsoUp * (g.HipUp * 0.15), g.Right * (g.HipSide * 1.04), g.Forward * (g.HipFront * 1.05), g.TorsoUp * (g.HipUp * 0.9), c);
                break;
            }
            case PersonSlot.Feet:
            {
                var heavy = p.Param("heavy", 1);
                foreach (var (knee, ankle) in new[] { (g.KneeL, g.AnkleL), (g.KneeR, g.AnkleR) })
                {
                    Foot(r, g, ankle, 1.12 * heavy, c);
                    if (p.Kind == "boots")
                        r.Capsule(ankle, ankle + (knee - ankle) * p.Param("height", 0.5), g.ShinRadius * 0.95 * heavy + 0.01, g.ShinRadius * 1.15 * heavy + 0.01, c);
                }
                break;
            }
            case PersonSlot.Body:
                BodyGarment(r, g, p, c, dark, grow);
                break;
            case PersonSlot.Over:
                OverGarment(r, g, p, c, dark);
                break;
            case PersonSlot.Beard:
                Beard(r, g, p, c);
                break;
            case PersonSlot.Hair:
                Hair(r, g, p, c);
                break;
            case PersonSlot.Headwear:
                Headwear(r, g, p, c);
                break;
            case PersonSlot.Ornament:
                Ornament(r, g, p);
                break;
        }
    }

    private static void Torso(FigureRaster r, FigureRig g, double inflate, double add, Rgb c)
    {
        r.Ellipsoid(g.Chest, g.Right * (g.ChestSide * inflate + add), g.Forward * (g.ChestFront * inflate + add), g.TorsoUp * (g.ChestUp * 1.02 + add), c);
        r.Ellipsoid(g.Waist, g.Right * (g.HipSide * inflate + add), g.Forward * (g.HipFront * inflate + add), g.TorsoUp * (g.HipUp * 1.02 + add), c);
        if (g.Build.Belly > 0)
            r.Ellipsoid(g.Waist + g.TorsoUp * (g.TorsoLength * 0.18) + g.Forward * (g.HipFront * 0.25),
                g.Right * (g.HipSide * 0.95 * inflate + add), g.Forward * (g.HipFront * (1 + g.Build.Belly * 0.5) * inflate + add), g.TorsoUp * (g.HipUp * 1.1), c);
    }

    private static void Sleeves(FigureRaster r, FigureRig g, double sleeves, Rgb c)
    {
        if (sleeves <= 0) return;
        foreach (var (s, e, hnd) in new[] { (g.ShoulderL, g.ElbowL, g.HandL), (g.ShoulderR, g.ElbowR, g.HandR) })
        {
            r.Capsule(s, e, g.UpperArmRadius * 1.3 + 0.008, g.ForearmRadius * 1.25 + 0.006, c);
            if (sleeves >= 2) r.Capsule(e, e + (hnd - e) * 0.85, g.ForearmRadius * 1.25 + 0.006, g.ForearmRadius * 1.1 + 0.008, c);
        }
    }

    private static void BodyGarment(FigureRaster r, FigureRig g, PartLook p, Rgb c, Rgb dark, double grow)
    {
        var (length, flare, sleeves) = p.Kind switch
        {
            "dress" => (p.Param("length", 0.92), p.Param("flare", 1.45), p.Param("sleeves", 2)),
            "robe" => (p.Param("length", 0.95), p.Param("flare", 1.3), p.Param("sleeves", 2)),
            "shirt" => (p.Param("length", 0.12), p.Param("flare", 1.0), p.Param("sleeves", 2)),
            "mail" => (p.Param("length", 0.3), p.Param("flare", 1.15), p.Param("sleeves", 1)),
            _ => (p.Param("length", 0.42), p.Param("flare", 1.15), p.Param("sleeves", 1)),
        };
        var add = 0.012 * grow;
        Torso(r, g, 1.04 * grow, add, c);
        Sleeves(r, g, sleeves, c);
        // Skirt: hangs straight down from the waist, whatever the lean.
        if (length > 0)
        {
            var top = g.Waist - g.Up * (g.HipUp * 0.2);
            var len = (top.Z - 0.02) * length;
            var s0 = g.HipSide * 1.06 * grow + add;
            var f0 = g.HipFront * 1.08 * grow + add;
            // Wider between the legs when striding, so the hem moves with them.
            var stride = Math.Abs(Vec3.Dot(g.AnkleL - g.AnkleR, g.Forward));
            r.Tube(top, -g.Up, len, g.Right, g.Forward, s0, s0 * flare, f0, Math.Max(f0 * flare, stride * 0.5 * length + f0 * 0.6), c);
        }
        if (p.Param("belt", 0) > 0)
            r.Ellipsoid(g.Waist + g.TorsoUp * (g.HipUp * 0.35), g.Right * (g.HipSide * 1.1 + add + 0.01), g.Forward * (g.HipFront * 1.12 + add + 0.01),
                g.TorsoUp * 0.03, dark);
    }

    private static void OverGarment(FigureRaster r, FigureRig g, PartLook p, Rgb c, Rgb dark)
    {
        switch (p.Kind)
        {
            case "apron":
            {
                var top = g.Waist + g.TorsoUp * (g.HipUp * 0.3);
                var len = top.Z * p.Param("length", 0.7);
                var front = g.Forward * (g.HipFront * 1.15 + 0.035 + g.Build.Belly * 0.05);
                r.Box(top + front - g.Up * (len / 2), g.Right, g.HipSide * 0.95, g.Up, len / 2, g.Forward, 0.012, c);
                if (p.Param("bib", 1) > 0)
                    r.Box(g.Chest + g.Forward * (g.ChestFront * 1.12 + 0.03) - g.TorsoUp * (g.ChestUp * 0.15), g.Right, g.ChestSide * 0.55, g.TorsoUp, g.ChestUp * 0.6, g.Forward, 0.012, c);
                r.Ellipsoid(top, g.Right * (g.HipSide * 1.12 + 0.02), g.Forward * (g.HipFront * 1.15 + 0.03), g.TorsoUp * 0.025, dark);
                break;
            }
            case "vest":
                Torso(r, g, 1.1, 0.025, c);
                break;
            case "tabard":
            {
                var len = g.Chest.Z * p.Param("length", 0.62);
                var top = g.Chest + g.TorsoUp * (g.ChestUp * 0.7);
                foreach (var dir in new[] { 1.0, -1.0 })
                {
                    var off = g.Forward * (dir * (g.ChestFront * 1.1 + 0.04));
                    r.Box(top + off - g.Up * (len / 2), g.Right, g.ChestSide * 0.72, g.Up, len / 2, g.Forward, 0.014, c);
                }
                Torso(r, g, 1.08, 0.02, c);
                break;
            }
            case "cloak":
            case "mantle":
            {
                var len = g.NeckBase.Z * p.Param("length", p.Kind == "mantle" ? 0.3 : 0.78);
                var back = g.NeckBase - g.Forward * (g.ChestFront * 0.9 + 0.03) - g.TorsoUp * 0.02;
                r.Tube(back, -g.Up, len, g.Right, g.Forward, g.ChestSide * 1.05 + 0.03, g.ChestSide * 1.35 + 0.05, 0.05, 0.08, c);
                // Over the shoulders.
                r.Ellipsoid(g.NeckBase - g.TorsoUp * (g.ChestUp * 0.35), g.Right * (g.ChestSide * 1.12 + 0.03), g.Forward * (g.ChestFront * 1.1 + 0.03),
                    g.TorsoUp * (g.ChestUp * 0.5), c);
                if (p.Param("hood", 0) > 0)
                    r.Ellipsoid(g.NeckBase - g.Forward * (g.ChestFront * 0.9 + 0.05) + g.TorsoUp * 0.04, g.Right * (g.HeadRadiusSide * 0.9), g.Forward * 0.07,
                        g.TorsoUp * (g.HeadRadiusUp * 0.5), c);
                break;
            }
            case "shawl":
                r.Ellipsoid(g.NeckBase - g.TorsoUp * (g.ChestUp * 0.45), g.Right * (g.ChestSide * 1.15 + 0.03), g.Forward * (g.ChestFront * 1.18 + 0.03),
                    g.TorsoUp * (g.ChestUp * 0.6), c);
                break;
        }
    }

    private static void Beard(FigureRaster r, FigureRig g, PartLook p, Rgb c)
    {
        var h = g.HeadCentre;
        var chin = h + g.Forward * (g.HeadRadiusFront * 0.62) - g.Up * (g.HeadRadiusUp * 0.62);
        var len = p.Param("length", 1);
        switch (p.Kind)
        {
            case "moustache":
                foreach (var side in new[] { -1.0, 1.0 })
                    r.Ellipsoid(h + g.Forward * (g.HeadRadiusFront * 0.9) - g.Up * (g.HeadRadiusUp * 0.32) + g.Right * (side * g.HeadRadiusSide * 0.25),
                        g.Right * (g.HeadRadiusSide * 0.3), g.Forward * (g.HeadRadiusFront * 0.14), g.Up * (g.HeadRadiusUp * 0.1), c);
                break;
            case "short":
                r.Ellipsoid(chin + g.Forward * 0.01, g.Right * (g.HeadRadiusSide * 0.82), g.Forward * (g.HeadRadiusFront * 0.5), g.Up * (g.HeadRadiusUp * 0.42), c);
                break;
            default:
            {
                // Long: from the jaw down over the chest, standing off it so it reads in front.
                var down = g.HeadRadiusUp * 1.3 * len;
                var top = chin + g.Forward * 0.02;
                r.Tube(top, -g.Up + g.Forward * 0.25, down, g.Right, g.Forward, g.HeadRadiusSide * 0.8, g.HeadRadiusSide * 0.45, g.HeadRadiusFront * 0.45, g.HeadRadiusFront * 0.3, c);
                var end = top + (-g.Up + g.Forward * 0.25).Normalized() * down;
                if (p.Kind == "braided")
                {
                    r.Capsule(end, end - g.Up * (g.HeadRadiusUp * 0.9 * len) + g.Forward * 0.03, g.HeadRadiusSide * 0.22, g.HeadRadiusSide * 0.16, c);
                    r.Sphere(end - g.Up * (g.HeadRadiusUp * 0.95 * len) + g.Forward * 0.03, g.HeadRadiusSide * 0.2, c * 0.55);
                }
                else if (p.Kind == "forked")
                {
                    foreach (var side in new[] { -1.0, 1.0 })
                        r.Capsule(end, end - g.Up * (g.HeadRadiusUp * 0.7 * len) + g.Right * (side * g.HeadRadiusSide * 0.35), g.HeadRadiusSide * 0.2, g.HeadRadiusSide * 0.1, c);
                }
                // Moustache joins the beard.
                r.Ellipsoid(h + g.Forward * (g.HeadRadiusFront * 0.9) - g.Up * (g.HeadRadiusUp * 0.32), g.Right * (g.HeadRadiusSide * 0.55), g.Forward * (g.HeadRadiusFront * 0.15),
                    g.Up * (g.HeadRadiusUp * 0.12), c);
                break;
            }
        }
    }

    private static void Scalp(FigureRaster r, FigureRig g, double volume, Rgb c)
    {
        r.Ellipsoid(g.HeadCentre + g.Up * (g.HeadRadiusUp * 0.12) - g.Forward * (g.HeadRadiusFront * 0.14),
            g.Right * (g.HeadRadiusSide * 1.08 * volume), g.Forward * (g.HeadRadiusFront * 1.04 * volume), g.Up * (g.HeadRadiusUp * 0.94 * volume), c);
    }

    private static void Hair(FigureRaster r, FigureRig g, PartLook p, Rgb c)
    {
        var h = g.HeadCentre;
        var len = p.Param("length", 1);
        var volume = p.Param("volume", 1);
        switch (p.Kind)
        {
            case "bald":
                // A fringe of hair round the back of the head.
                r.Ellipsoid(h - g.Forward * (g.HeadRadiusFront * 0.3) - g.Up * (g.HeadRadiusUp * 0.1), g.Right * (g.HeadRadiusSide * 1.05),
                    g.Forward * (g.HeadRadiusFront * 0.8), g.Up * (g.HeadRadiusUp * 0.4), c);
                return;
            case "crop":
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.2) - g.Forward * (g.HeadRadiusFront * 0.18),
                    g.Right * (g.HeadRadiusSide * 1.03), g.Forward * (g.HeadRadiusFront * 0.98), g.Up * (g.HeadRadiusUp * 0.85), c);
                return;
        }
        Scalp(r, g, volume * (p.Kind == "mane" ? 1.12 : 1), c);
        var back = h - g.Forward * (g.HeadRadiusFront * 0.62);
        switch (p.Kind)
        {
            case "long":
            case "mane":
            {
                var drop = g.HeadHeight * 1.1 * len;
                var wide = p.Kind == "mane" ? 1.2 : 1.0;
                r.Tube(back + g.Up * (g.HeadRadiusUp * 0.1), -g.Up - g.Forward * 0.18, drop, g.Right, g.Forward,
                    g.HeadRadiusSide * 0.98 * wide * volume, g.HeadRadiusSide * 0.8 * wide * volume, g.HeadRadiusFront * 0.48 * volume, g.HeadRadiusFront * 0.22, c);
                break;
            }
            case "bun":
                r.Sphere(back + g.Up * (g.HeadRadiusUp * 0.5) - g.Forward * (g.HeadRadiusFront * 0.2), g.HeadRadiusSide * 0.45 * volume, c);
                break;
            case "ponytail":
                r.Capsule(back + g.Up * (g.HeadRadiusUp * 0.2) - g.Forward * 0.02, back - g.Up * (g.HeadHeight * 0.8 * len) - g.Forward * 0.07,
                    g.HeadRadiusSide * 0.3, g.HeadRadiusSide * 0.14, c);
                break;
            case "braids":
                foreach (var side in new[] { -1.0, 1.0 })
                {
                    var from = h + g.Right * (side * g.HeadRadiusSide * 0.85) - g.Forward * (g.HeadRadiusFront * 0.2) - g.Up * (g.HeadRadiusUp * 0.2);
                    var to = from - g.Up * (g.HeadHeight * 1.2 * len) + g.Forward * (g.HeadRadiusFront * 0.45) + g.Right * (side * 0.03);
                    r.Capsule(from, to, g.HeadRadiusSide * 0.24, g.HeadRadiusSide * 0.16, c);
                    r.Sphere(to, g.HeadRadiusSide * 0.17, c * 0.55);
                }
                break;
        }
    }

    private static void Headwear(FigureRaster r, FigureRig g, PartLook p, Rgb c)
    {
        var h = g.HeadCentre;
        switch (p.Kind)
        {
            case "cap":
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.42) - g.Forward * (g.HeadRadiusFront * 0.08), g.Right * (g.HeadRadiusSide * 1.12),
                    g.Forward * (g.HeadRadiusFront * 1.1), g.Up * (g.HeadRadiusUp * 0.6), c);
                if (p.Param("point", 0) > 0)
                    r.Capsule(h + g.Up * (g.HeadRadiusUp * 0.8), h + g.Up * (g.HeadRadiusUp * 1.5) - g.Forward * (g.HeadRadiusFront * 0.9), g.HeadRadiusSide * 0.5, g.HeadRadiusSide * 0.08, c);
                break;
            case "kerchief":
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.16) - g.Forward * (g.HeadRadiusFront * 0.2), g.Right * (g.HeadRadiusSide * 1.15),
                    g.Forward * (g.HeadRadiusFront * 1.06), g.Up * (g.HeadRadiusUp * 0.96), c);
                r.Ellipsoid(h - g.Forward * (g.HeadRadiusFront * 1.02) - g.Up * (g.HeadRadiusUp * 0.45), g.Right * (g.HeadRadiusSide * 0.3),
                    g.Forward * (g.HeadRadiusFront * 0.2), g.Up * (g.HeadRadiusUp * 0.35), c);
                break;
            case "hood":
            {
                r.Ellipsoid(h - g.Forward * (g.HeadRadiusFront * 0.22) + g.Up * (g.HeadRadiusUp * 0.06), g.Right * (g.HeadRadiusSide * 1.26),
                    g.Forward * (g.HeadRadiusFront * 1.18), g.Up * (g.HeadRadiusUp * 1.16), c);
                r.Ellipsoid(h - g.Up * (g.HeadRadiusUp * 1.05) - g.Forward * (g.HeadRadiusFront * 0.1), g.Right * (g.ChestSide * 0.85), g.Forward * (g.ChestFront * 1.05),
                    g.Up * (g.HeadRadiusUp * 0.45), c);
                if (p.Param("point", 0) > 0)
                    r.Capsule(h + g.Up * (g.HeadRadiusUp * 0.6) - g.Forward * (g.HeadRadiusFront * 0.5),
                        h + g.Up * (g.HeadRadiusUp * 0.9) - g.Forward * (g.HeadRadiusFront * (1.3 + p.Param("point", 0))), g.HeadRadiusSide * 0.55, g.HeadRadiusSide * 0.06, c);
                break;
            }
            case "hat":
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.55), g.Right * (g.HeadRadiusSide * 2.0), g.Forward * (g.HeadRadiusFront * 1.9), g.Up * (g.HeadRadiusUp * 0.08), c);
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.8), g.Right * (g.HeadRadiusSide * 1.0), g.Forward * (g.HeadRadiusFront * 0.95), g.Up * (g.HeadRadiusUp * 0.5), c);
                break;
            case "helmet":
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.28) - g.Forward * (g.HeadRadiusFront * 0.05), g.Right * (g.HeadRadiusSide * 1.15),
                    g.Forward * (g.HeadRadiusFront * 1.12), g.Up * (g.HeadRadiusUp * 0.88), c);
                r.Ellipsoid(h + g.Up * (g.HeadRadiusUp * 0.05), g.Right * (g.HeadRadiusSide * 1.2), g.Forward * (g.HeadRadiusFront * 1.17), g.Up * (g.HeadRadiusUp * 0.1), c * 0.7);
                // Nose guard.
                r.Box(h + g.Forward * (g.HeadRadiusFront * 1.08) - g.Up * (g.HeadRadiusUp * 0.1), g.Right, g.HeadRadiusSide * 0.09, g.Up, g.HeadRadiusUp * 0.32, g.Forward, 0.006, c * 0.8);
                break;
            case "wreath":
            {
                var leaf = p.Tint == TintKey.None ? p.Colour : Grey;
                for (var i = 0; i < 12; i++)
                {
                    var a = i * Math.PI * 2 / 12;
                    var at = h + g.Up * (g.HeadRadiusUp * 0.45) + g.Right * (Math.Cos(a) * g.HeadRadiusSide * 1.02) + g.Forward * (Math.Sin(a) * g.HeadRadiusFront * 1.0);
                    r.Sphere(at, g.HeadRadiusSide * 0.2, i % 4 == 1 ? Rgb.Parse("#d9a6c6") : leaf * (0.85 + 0.15 * (i % 3)));
                }
                break;
            }
        }
    }

    private static void Ornament(FigureRaster r, FigureRig g, PartLook p)
    {
        var h = g.HeadCentre;
        // Fixed spots on the crown and the back of the hair (stable per variant: no randomness).
        (double Up, double Around)[] spots = [(0.85, 0.3), (0.7, 2.2), (0.55, 3.6), (0.75, 4.6), (0.35, 1.2), (0.3, 5.4), (0.2, 3.0)];
        foreach (var (k, (up, around)) in spots.Select((s, k) => (k, s)))
        {
            var dir = (g.Up * up + (g.Right * Math.Cos(around) - g.Forward * Math.Abs(Math.Sin(around))) * Math.Sqrt(1 - up * up)).Normalized();
            var at = h + new Vec3(dir.X * g.HeadRadiusSide * 1.1, dir.Y * g.HeadRadiusFront * 1.1, dir.Z * g.HeadRadiusUp * 1.05);
            switch (p.Kind)
            {
                case "leaves":
                {
                    var col = (k % 3) switch { 0 => p.Colour, 1 => p.Colour * 0.8, _ => p.Colour.Lerp(Rgb.Parse("#c9b25a"), 0.35) };
                    r.Ellipsoid(at, dir * (g.HeadRadiusSide * 0.12), Vec3.Cross(dir, g.Up).Normalized() * (g.HeadRadiusSide * 0.3),
                        Vec3.Cross(dir, Vec3.Cross(dir, g.Up)).Normalized() * (g.HeadRadiusSide * 0.18), col);
                    break;
                }
                case "twigs":
                    if (k % 2 == 0) r.Capsule(at, at + dir * (g.HeadRadiusUp * 0.6), g.HeadRadiusSide * 0.07, g.HeadRadiusSide * 0.03, p.Colour);
                    break;
                default:
                    if (k % 2 == 1) r.Sphere(at, g.HeadRadiusSide * 0.13, p.Colour);
                    break;
            }
        }
    }

    // =====================================================================
    // Props
    // =====================================================================

    /// <summary>
    /// Paints a prop for the pose: tools in the hand along the grip, loads between the hands.
    /// <paramref name="tintedPart"/>: true paints only the parts that take the person's or the
    /// faction's colour (in greys), false only the fixed-colour parts.
    /// </summary>
    public static void Prop(FigureRaster r, FigureRig g, PropLook p, bool tintedPart)
    {
        var tinted = p.Tint != TintKey.None;
        // Colours: the prop's own colour for its main part; tinted props have it in greys.
        Rgb main = tinted ? Grey : p.Colour;
        bool Main() => !tinted || tintedPart;  // paint main parts in this pass?
        bool Fixed() => !tinted || !tintedPart; // paint fixed parts (wood, steel) in this pass?
        var dir = g.ToolDirection;
        var hand = g.HandR;
        var perp = Vec3.Cross(dir, g.Right).Normalized();
        var len = p.Param("length", 0.7);
        switch (p.Kind)
        {
            case "axe":
            case "pickaxe":
            case "hammer":
            {
                if (Fixed()) r.Capsule(hand - dir * 0.08, hand + dir * len, 0.016, 0.018, Wood);
                var end = hand + dir * len;
                if (!Main()) break;
                var head = tinted ? main : Steel;
                if (p.Kind == "axe")
                    r.Box(end + perp * 0.05 - dir * 0.03, dir, 0.065, perp, 0.06, g.Right, 0.012, head);
                else if (p.Kind == "pickaxe")
                {
                    r.Capsule(end - perp * 0.2 - dir * 0.04, end, 0.012, 0.022, head);
                    r.Capsule(end, end + perp * 0.2 - dir * 0.04, 0.022, 0.012, head);
                }
                else r.Box(end, perp, 0.07, dir, 0.035, g.Right, 0.035, head);
                break;
            }
            case "club":
                // A rough cudgel, thicker towards the end.
                if (!Main()) break;
                r.Capsule(hand - dir * 0.08, hand + dir * (len * 0.45), 0.02, 0.028, tinted ? main : DarkWood);
                r.Capsule(hand + dir * (len * 0.45), hand + dir * len, 0.03, 0.055, tinted ? main : DarkWood);
                r.Sphere(hand + dir * (len * 0.8) + perp * 0.05, 0.022, tinted ? main : Wood);
                break;
            case "sickle":
            {
                if (Fixed()) r.Capsule(hand - dir * 0.04, hand + dir * 0.12, 0.014, 0.014, Wood);
                if (!Main()) break;
                var start = hand + dir * 0.12;
                for (var i = 0; i <= 10; i++)
                {
                    var a = i / 10.0 * Math.PI * 0.95;
                    r.Sphere(start + dir * (Math.Sin(a) * 0.14) + perp * ((1 - Math.Cos(a)) * 0.1), 0.012, tinted ? main : Steel);
                }
                break;
            }
            case "knife":
                if (Fixed()) r.Capsule(hand - dir * 0.03, hand + dir * 0.06, 0.012, 0.012, DarkWood);
                if (Main()) r.Box(hand + dir * 0.14, dir, 0.08, perp, 0.014, g.Right, 0.004, tinted ? main : Steel);
                break;
            case "spear":
            {
                // A hanging arm (standing, walking) holds the spear upright, butt on the ground;
                // only a raised arm (a thrust) points it.
                var hanging = Vec3.Dot(g.HandR - g.ShoulderR, g.Up) < -0.6 * (g.HandR - g.ShoulderR).Length;
                var shaft = hanging ? (g.Up + g.Forward * 0.08).Normalized() : dir;
                var side = hanging ? Vec3.Cross(shaft, g.Right).Normalized() : perp;
                var back = hanging ? Math.Max(0.1, Vec3.Dot(hand - g.Pelvis, g.Up) + 0.9) : len * 0.35;
                if (Fixed()) r.Capsule(hand - shaft * back, hand + shaft * len, 0.017, 0.015, Wood);
                if (Main()) r.Box(hand + shaft * (len + 0.08), shaft, 0.09, side, 0.025, g.Right, 0.008, tinted ? main : Steel);
                break;
            }
            case "sword":
                if (Fixed())
                {
                    r.Capsule(hand - dir * 0.06, hand + dir * 0.05, 0.016, 0.016, DarkWood);
                    r.Box(hand + dir * 0.07, perp, 0.08, dir, 0.012, g.Right, 0.012, Steel * 0.8);
                }
                if (Main()) r.Box(hand + dir * (0.07 + len / 2), dir, len / 2, perp, 0.022, g.Right, 0.005, tinted ? main : Steel);
                break;
            case "bow":
            {
                if (!Main()) break;
                var at = g.HandL;
                for (var i = 0; i <= 16; i++)
                {
                    var a = (i / 16.0 - 0.5) * Math.PI * 0.8;
                    r.Sphere(at + g.Up * (Math.Sin(a) * len * 0.7) + g.Forward * ((Math.Cos(a) - 0.6) * 0.18), 0.015, tinted ? main : Wood);
                }
                break;
            }
            case "shield":
            {
                var at = (g.HandL + g.ElbowL) * 0.5 - g.Right * 0.07 + g.Forward * 0.04;
                var normal = (-g.Right * 0.75 + g.Forward * 0.65).Normalized();
                var a1 = Vec3.Cross(normal, g.Up).Normalized();
                var radius = p.Param("radius", 0.3);
                if (Main()) r.Ellipsoid(at, a1 * radius, g.Up * (radius * 1.1), normal * 0.03, tinted ? main : Wood);
                if (Fixed()) r.Sphere(at + normal * 0.03, radius * 0.22, Steel * 0.9);
                break;
            }
            case "banner":
            {
                var bottom = hand - g.Up * 0.5;
                var top = hand + g.Up * len;
                if (Fixed())
                {
                    r.Capsule(bottom, top, 0.018, 0.016, Wood);
                    r.Sphere(top + g.Up * 0.03, 0.03, Rgb.Parse("#c9a23a"));
                }
                if (Main())
                {
                    var trail = -g.Forward;
                    r.Box(top - g.Up * 0.24 + trail * 0.3 + g.Right * 0.02, trail, 0.28, g.Up, 0.2, g.Right, 0.008, main);
                }
                break;
            }
            case "staff":
                if (Fixed()) r.Capsule(hand - g.Up * 0.8, hand + g.Up * len, 0.018, 0.02, Wood);
                if (Main()) r.Sphere(hand + g.Up * (len + 0.03), 0.04, tinted ? main : Rgb.Parse("#6c8a4a"));
                break;
            case "book":
                if (Main()) r.Box(g.HandsMid + g.Up * 0.04, g.Right, 0.1, g.Forward, 0.08, g.Up, 0.02, tinted ? main : p.Colour);
                if (Fixed()) r.Box(g.HandsMid + g.Up * 0.065, g.Right, 0.09, g.Forward, 0.07, g.Up, 0.006, Rgb.Parse("#efe6cf"));
                break;
            case "bucket":
            {
                var at = hand - g.Up * 0.14;
                if (Main()) r.Box(at, g.Right, 0.09, g.Forward, 0.09, g.Up, 0.1, tinted ? main : Wood);
                if (Fixed()) r.Box(at + g.Up * 0.095, g.Right, 0.075, g.Forward, 0.075, g.Up, 0.008, Rgb.Parse("#5d87a8"));
                break;
            }
            case "basket":
            {
                var at = g.HandL - g.Up * 0.1;
                if (Main()) r.Ellipsoid(at, g.Right * 0.11, g.Forward * 0.11, g.Up * 0.08, tinted ? main : Rgb.Parse("#a8814a"));
                if (Fixed())
                    for (var i = 0; i < 5; i++)
                        r.Sphere(at + g.Up * 0.06 + g.Right * ((i % 3 - 1) * 0.04) + g.Forward * ((i / 3 - 0.5) * 0.05), 0.025, Rgb.Parse("#a8323a"));
                break;
            }
            case "seedbag":
                if (Main()) r.Ellipsoid(g.Waist - g.Right * (g.HipSide * 1.1) + g.Forward * 0.03 - g.Up * 0.05, g.Right * 0.07, g.Forward * 0.09, g.Up * 0.11, tinted ? main : p.Colour);
                break;
            case "ladle":
                if (Fixed()) r.Capsule(hand - dir * 0.05, hand + dir * 0.45, 0.012, 0.012, Wood);
                if (Main()) r.Sphere(hand + dir * 0.48, 0.05, tinted ? main : Wood);
                break;
            default:
                if (Main()) Load(r, g, p, main);
                break;
        }
    }

    private static void Load(FigureRaster r, FigureRig g, PropLook p, Rgb c)
    {
        // Held in front of the chest between the hands.
        var at = g.HandsMid + g.Forward * 0.06 + g.Up * 0.06;
        switch (p.Kind)
        {
            case "log":
                r.Capsule(at - g.Right * 0.45, at + g.Right * 0.45, 0.085, 0.08, c);
                r.Sphere(at + g.Right * 0.47, 0.07, c.Lerp(Rgb.Parse("#e0c48f"), 0.6));
                break;
            case "firewood":
                for (var i = 0; i < 3; i++)
                    r.Capsule(at - g.Right * 0.25 + g.Up * (i * 0.06) + g.Forward * ((i % 2) * 0.04), at + g.Right * 0.25 + g.Up * (i * 0.06) + g.Forward * ((i % 2) * 0.04), 0.035, 0.035, c * (0.9 + 0.05 * i));
                break;
            case "stone":
                r.Box(at, g.Right, 0.13, g.Forward, 0.11, g.Up, 0.1, c);
                break;
            case "ore":
                for (var i = 0; i < 4; i++)
                    r.Sphere(at + g.Right * ((i % 2 - 0.5) * 0.1) + g.Up * ((i / 2) * 0.07) + g.Forward * ((i % 3) * 0.02), 0.07, c * (0.85 + 0.1 * (i % 2)));
                break;
            case "crate":
                r.Box(at, g.Right, 0.16, g.Forward, 0.13, g.Up, 0.12, c);
                break;
            case "bundle":
                r.Ellipsoid(at, g.Right * 0.22, g.Forward * 0.1, g.Up * 0.1, c);
                r.Ellipsoid(at, g.Right * 0.03, g.Forward * 0.11, g.Up * 0.11, c * 0.6);
                break;
            case "bread":
                r.Ellipsoid(at, g.Right * 0.15, g.Forward * 0.12, g.Up * 0.07, Rgb.Parse("#a8814a"));
                for (var i = 0; i < 3; i++) r.Ellipsoid(at + g.Up * 0.06 + g.Right * ((i - 1) * 0.07), g.Right * 0.05, g.Forward * 0.07, g.Up * 0.04, c);
                break;
            case "coins":
                r.Sphere(at, 0.08, c);
                break;
            default: // sack
                r.Ellipsoid(at + g.Up * 0.04, g.Right * 0.17, g.Forward * 0.14, g.Up * 0.2, c);
                r.Sphere(at + g.Up * 0.25, 0.04, c * 0.8);
                break;
        }
    }
}
