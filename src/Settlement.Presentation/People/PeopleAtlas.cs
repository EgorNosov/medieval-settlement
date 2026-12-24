using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;
using Settlement.Simulation.Population;

namespace Settlement.Presentation.People;

/// <summary>
/// Every layer of every figure packed into one texture (straight RGBA): per body type (race ×
/// appearance) and pose (animation × frame × facing) the body, each garment it may wear and the
/// props its animations show; head items once per body type and facing, moved with the head.
/// A person on screen is a few of these drawn over each other, each multiplied by one colour.
/// </summary>
public sealed class PeopleAtlas
{
    private const int AtlasWidth = 2048;
    private const int Padding = 2;
    internal const int BodyLayer = 0;
    internal const int PropLayerBase = 1 << 20;

    private readonly Dictionary<(int Build, int Layer, int Anim, int Frame, int Facing), AtlasRect> _rects;
    private readonly Dictionary<(int Build, int Anim, int Frame, int Facing), Vec2> _headShift;

    private PeopleAtlas(int width, int height, byte[] rgba, Dictionary<(int, int, int, int, int), AtlasRect> rects,
        Dictionary<(int, int, int, int), Vec2> headShift, double milliseconds)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
        _rects = rects;
        _headShift = headShift;
        PaintMilliseconds = milliseconds;
    }

    public int Width { get; }
    public int Height { get; }
    /// <summary>Straight (not premultiplied) RGBA8, row-major.</summary>
    public byte[] Rgba { get; }
    public int SpriteCount => _rects.Count;
    public double PaintMilliseconds { get; }
    /// <summary>Rows of the texture in use (the rest up to <see cref="Height"/> is free).</summary>
    public int UsedHeight { get; private init; }

    public static int BuildIndex(RaceLook race, Appearance a) => race.Index * AppearanceTypes.All.Count + (int)a;

    public AtlasRect Body(int build, int anim, int frame, Facing f) => _rects.GetValueOrDefault((build, BodyLayer, anim, frame, (int)f));

    /// <summary>A worn part; head items are the same in every pose (draw them at <see cref="HeadShift"/>).</summary>
    public AtlasRect Part(int build, PartLook part, int anim, int frame, Facing f) => part.OnHead
        ? _rects.GetValueOrDefault((build, 1 + part.Index, -1, 0, (int)f))
        : _rects.GetValueOrDefault((build, 1 + part.Index, anim, frame, (int)f));

    /// <summary>A prop's fixed-colour layer (<paramref name="tinted"/> false) or its coloured layer.</summary>
    public AtlasRect Prop(int build, PropLook prop, bool tinted, int anim, int frame, Facing f) =>
        _rects.GetValueOrDefault((build, PropLayerBase + prop.Index * 2 + (tinted ? 1 : 0), anim, frame, (int)f));

    /// <summary>How far (atlas pixels) the head is from where it is at rest, in this pose.</summary>
    public Vec2 HeadShift(int build, int anim, int frame, Facing f) => _headShift.GetValueOrDefault((build, anim, frame, (int)f));

    /// <summary>Props each animation may show: tools of the work rules, every load while carrying, gear while standing, walking and fighting.</summary>
    internal static Dictionary<int, SortedSet<int>> PropsByAnimation(PeopleLook look, RaceLook race)
    {
        var map = new Dictionary<int, SortedSet<int>>();
        void Add(string anim, string? prop)
        {
            if (look.Prop(prop) is not { } p) return;
            var a = look.AnimationIndex(anim);
            if (a < 0) return;
            if (!map.TryGetValue(a, out var set)) map[a] = set = [];
            set.Add(p.Index);
        }
        var loads = look.Cargo.Values.Append(look.DefaultCargo).Distinct().ToList();
        foreach (var rule in look.Work)
        {
            Add(rule.Anim, rule.Tool);
            Add(rule.Anim, rule.Cargo);
            if (rule.Inside) Add(rule.Seated, rule.Tool);
        }
        var gearAnims = GearAnimations(look);
        var gear = new List<string?> { look.EnvoyProp, look.BannerProp };
        // Soldier gear by unit: every unit the file names plus the default.
        foreach (var u in look.SoldierUnits) { var g = look.Soldier(u); gear.Add(g.Weapon); gear.Add(g.Shield); }
        foreach (var anim in look.AnimationNames)
        {
            var race0 = look.Races[0];
            if (look.Animation(race0, anim).HoldsCargo) foreach (var l in loads) Add(anim, l);
        }
        foreach (var anim in gearAnims)
            foreach (var g in gear) Add(anim, g);
        // Weapons of enemies that are people: for their race only, and only in the poses that show them.
        foreach (var e in look.Enemies.Where(e => e.Race is null || e.Race == race.Id))
            foreach (var g in e.Gear)
                foreach (var anim in EnemyWeaponAnimations) { Add(anim, g.Weapon); Add(anim, g.Shield); }
        return map;
    }

    private static readonly string[] EnemyWeaponAnimations = ["idle", "walk", "handle", "fight"];

    /// <summary>
    /// Poses soldiers and envoys are seen in (standing, walking, carrying, eating, fighting): their
    /// gear is painted only for these. Soldiers do not take civilian jobs, so work poses need none.
    /// </summary>
    internal static IReadOnlySet<string> GearAnimations(PeopleLook look)
    {
        var set = new HashSet<string>(StringComparer.Ordinal) { "idle", "walk", "carry", "hold", "eat", "handle" };
        foreach (var w in look.Work)
            if (w.Activity is SettlerActivity.Fighting or SettlerActivity.Marching) set.Add(w.Anim);
        set.IntersectWith(look.AnimationNames);
        return set;
    }

    public static PeopleAtlas Paint(PeopleLook look, IsoProjection iso, SunLight? sun = null)
    {
        sun ??= SunLight.Default;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var propsByRace = look.Races.Select(r => PropsByAnimation(look, r)).ToList();
        var gearAnims = GearAnimations(look);
        var jobs = new List<(RaceLook Race, Appearance Appearance, Facing Facing)>();
        foreach (var race in look.Races)
            foreach (var a in AppearanceTypes.All)
                foreach (var f in Enum.GetValues<Facing>())
                    jobs.Add((race, a, f));

        var results = new List<((int, int, int, int, int) Key, PaintedSprite Sprite)>[jobs.Count];
        var shifts = new List<((int, int, int, int) Key, Vec2 Shift)>[jobs.Count];
        Parallel.For(0, jobs.Count, j =>
        {
            var (race, appearance, facing) = jobs[j];
            (results[j], shifts[j]) = PaintJob(look, iso, sun, race, appearance, facing, propsByRace[race.Index], gearAnims);
        });

        // Shelf packing, tallest first; ties in job order (deterministic).
        var all = results.SelectMany(r => r).Where(r => !r.Sprite.IsEmpty).ToList();
        var order = all.Select((it, i) => (it, i)).OrderByDescending(p => p.it.Sprite.Height).ThenBy(p => p.i).Select(p => p.it).ToList();
        var places = new List<(int X, int Y)>(order.Count);
        int cx = Padding, cy = Padding, shelf = 0;
        foreach (var it in order)
        {
            if (cx + it.Sprite.Width + Padding > AtlasWidth)
            {
                cx = Padding;
                cy += shelf + Padding;
                shelf = 0;
            }
            places.Add((cx, cy));
            cx += it.Sprite.Width + Padding;
            shelf = Math.Max(shelf, it.Sprite.Height);
        }
        var height = 1;
        while (height < cy + shelf + Padding) height *= 2;
        var rgba = new byte[AtlasWidth * height * 4];
        var rects = new Dictionary<(int, int, int, int, int), AtlasRect>(order.Count);
        for (var k = 0; k < order.Count; k++)
        {
            var (key, sp) = order[k];
            var (px, py) = places[k];
            for (var y = 0; y < sp.Height; y++)
                Array.Copy(sp.Rgba, y * sp.Width * 4, rgba, ((py + y) * AtlasWidth + px) * 4, sp.Width * 4);
            rects[key] = new AtlasRect(px, py, sp.Width, sp.Height, sp.AnchorX, sp.AnchorY, look.SpriteScale);
        }
        var headShift = new Dictionary<(int, int, int, int), Vec2>();
        foreach (var list in shifts) foreach (var (key, shift) in list) headShift[key] = shift;
        return new PeopleAtlas(AtlasWidth, height, rgba, rects, headShift, clock.Elapsed.TotalMilliseconds) { UsedHeight = cy + shelf + Padding };
    }

    /// <summary>Canvas (atlas pixels) big enough for a figure of this build with raised tools and a banner.</summary>
    internal static (int Width, int Height, Vec2 Anchor) CanvasFor(BuildShape b, IsoProjection iso, int scale)
    {
        var reach = b.Height * 0.55 + 1.0;
        var top = b.Height + 1.5;
        var ppm = iso.PixelsPerMetre * scale;
        var half = reach * Math.Sqrt(2) * ppm;
        var above = top * iso.HeightScale * ppm + reach * Math.Sqrt(0.5) * ppm;
        var below = reach * Math.Sqrt(0.5) * ppm;
        var w = (int)Math.Ceiling(half * 2) + 4;
        var h = (int)Math.Ceiling(above + below) + 4;
        return (w, h, new Vec2(w / 2.0, Math.Ceiling(above) + 2));
    }

    private static (List<((int, int, int, int, int), PaintedSprite)>, List<((int, int, int, int), Vec2)>) PaintJob(
        PeopleLook look, IsoProjection iso, SunLight sun, RaceLook race, Appearance appearance, Facing facing,
        Dictionary<int, SortedSet<int>> propsByAnim, IReadOnlySet<string> gearAnims)
    {
        var build = race.Build(appearance);
        var b = BuildIndex(race, appearance);
        var f = (int)facing;
        var (w, h, anchor) = CanvasFor(build, iso, look.SpriteScale);
        var r = new FigureRaster(w, h, anchor, iso, sun, look.SpriteScale, look.Supersample);
        var bodyDepth = new float[r.Depth.Length];
        var headDepth = new float[r.Depth.Length];
        var sprites = new List<((int, int, int, int, int), PaintedSprite)>();
        var shifts = new List<((int, int, int, int), Vec2)>();
        // Parts this body type can wear: its race's, for its appearance (shared gear fits all).
        var parts = race.Parts.Where(p => p.Weight == 0 || p.Appearances.Contains(appearance)).ToList();

        // Head items on the rest pose, hidden behind the head and (with some slack) the body.
        var rest = new FigureRig(build, look.Animation(race, "idle").Frames[0], facing);
        r.Clear();
        FigureShapes.Body(r, rest, race, head: false);
        r.CopyDepthTo(bodyDepth);
        r.Clear();
        FigureShapes.Body(r, rest, race, torso: false);
        r.CopyDepthTo(headDepth);
        foreach (var p in parts.Where(p => p.OnHead))
        {
            r.Clear();
            r.ClipBy(headDepth, -0.004);
            r.ClipAlsoBy(bodyDepth, 0.012);
            FigureShapes.Part(r, rest, p);
            sprites.Add(((b, 1 + p.Index, -1, 0, f), r.Resolve()));
        }
        var headRest = r.Offset(rest.HeadCentre);

        for (var a = 0; a < look.AnimationNames.Count; a++)
        {
            var anim = look.Animation(race, look.AnimationNames[a]);
            var props = propsByAnim.GetValueOrDefault(a);
            var gear = gearAnims.Contains(look.AnimationNames[a]);
            for (var fr = 0; fr < anim.FrameCount; fr++)
            {
                var rig = new FigureRig(build, anim.Frames[fr], facing);
                r.Clear();
                FigureShapes.Body(r, rig, race);
                sprites.Add(((b, BodyLayer, a, fr, f), r.Resolve()));
                r.CopyDepthTo(bodyDepth);
                shifts.Add(((b, a, fr, f), r.Offset(rig.HeadCentre) - headRest));
                foreach (var p in parts.Where(p => !p.OnHead && (gear || p.Weight > 0)))
                {
                    r.Clear();
                    r.ClipBy(bodyDepth, -0.003);
                    FigureShapes.Part(r, rig, p);
                    sprites.Add(((b, 1 + p.Index, a, fr, f), r.Resolve()));
                }
                if (props is null) continue;
                foreach (var pi in props)
                {
                    var prop = look.Props[pi];
                    foreach (var tinted in prop.Tint == TintKey.None ? new[] { false } : new[] { false, true })
                    {
                        r.Clear();
                        r.ClipBy(bodyDepth, -0.01);
                        FigureShapes.Prop(r, rig, prop, tinted);
                        sprites.Add(((b, PropLayerBase + pi * 2 + (tinted ? 1 : 0), a, fr, f), r.Resolve()));
                    }
                }
            }
        }
        return (sprites, shifts);
    }
}
