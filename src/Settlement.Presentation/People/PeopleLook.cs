using System.Text.Json;
using System.Text.Json.Serialization;
using Settlement.Core.Defs;
using Settlement.Presentation.Colour;
using Settlement.Simulation.Population;

namespace Settlement.Presentation.People;

/// <summary>The four iso directions a figure is painted in; the index is the yaw in quarter turns from world +X.</summary>
public enum Facing { SouthEast, SouthWest, NorthWest, NorthEast }

/// <summary>Clothing and head slots in drawing order: each person wears at most one item per slot.</summary>
public enum PersonSlot { Legs, Feet, Body, Over, Beard, Hair, Headwear, Ornament }

/// <summary>Which colour of a person a layer is multiplied by when drawn (<see cref="PersonLook"/>).</summary>
public enum TintKey { None, Skin, Hair, Cloth, Cloth2, Leather, Metal, Faction }

/// <summary>Joints of the biped rig a pose sets (degrees, forward positive; missing = 0 = standing straight).</summary>
public enum Joint
{
    LegL, LegR, KneeL, KneeR, ArmL, ArmR, ElbowL, ElbowR, OutL, OutR, Lean, Twist, Bob, Drop, Grip, HeadTilt,
}

/// <summary>Proportions of one body type of a race (metres or shares of the height).</summary>
public sealed record BuildShape(
    double Height, double Head, double HeadWidth, double Legs, double Arms, double Shoulders, double Hips,
    double Limbs, double Hands, double Feet, double Chest, double Belly)
{
    /// <summary>Widest reach from the foot axis (metres): used to keep people apart in crowds.</summary>
    public double Radius => Math.Max(Shoulders, Hips) * 0.5 + 0.12;
}

/// <summary>One item a person can wear (garment, hair style, beard, hat, ornament). <see cref="Kind"/> picks the painter.</summary>
public sealed record PartLook(
    string Id, int Index, int Race, PersonSlot Slot, string Kind, TintKey Tint, Rgb Colour,
    IReadOnlyList<Appearance> Appearances, double Weight, IReadOnlyDictionary<string, double> Params)
{
    public double Param(string key, double fallback) => Params.TryGetValue(key, out var v) ? v : fallback;
    public bool OnHead => Slot >= PersonSlot.Beard;
}

/// <summary>A hand-held tool, a weapon or a carried load (painted for every race by the same code).</summary>
public sealed record PropLook(string Id, int Index, string Kind, TintKey Tint, Rgb Colour, IReadOnlyDictionary<string, double> Params)
{
    public double Param(string key, double fallback) => Params.TryGetValue(key, out var v) ? v : fallback;
}

/// <summary>One animation: frames of joint angles, looped at <see cref="Fps"/> or, when walking, per <see cref="Stride"/> metres.</summary>
public sealed record AnimationLook(string Name, double Fps, double Stride, bool HoldsCargo, IReadOnlyList<double[]> Frames)
{
    public int FrameCount => Frames.Count;
}

/// <summary>How one race looks: proportions per appearance type, features, palettes, wardrobe and animations.</summary>
public sealed record RaceLook(
    string Id, int Index, string Rig, string AnimationSet,
    IReadOnlyList<BuildShape> Builds, double HeightJitter, double WidthJitter,
    string Ears, double Nose, double Brow,
    IReadOnlyDictionary<TintKey, IReadOnlyList<Rgb>> Palettes,
    IReadOnlyList<PartLook> Parts,
    IReadOnlyDictionary<PersonSlot, IReadOnlyDictionary<Appearance, double>> Chances)
{
    public BuildShape Build(Appearance a) => Builds[(int)a];

    public double Chance(PersonSlot slot, Appearance a) =>
        Chances.TryGetValue(slot, out var byType) && byType.TryGetValue(a, out var p) ? p : DefaultChance(slot);

    private static double DefaultChance(PersonSlot slot) => slot is PersonSlot.Legs or PersonSlot.Feet or PersonSlot.Body or PersonSlot.Hair ? 1 : 0;
}

/// <summary>Picks the animation, tool and load for what a person is doing (first matching rule wins).</summary>
public sealed record WorkRule(
    StepKind? Step, SettlerActivity? Activity, bool? Moving, string? Building, string? Category, string? Resource,
    string Anim, string? Tool, string? Cargo, bool Inside)
{
    /// <summary>What for the person is in the room (stage R11d).</summary>
    public RoomTask Room { get; init; }
    /// <summary>The animation used when the place in the room is a seat.</summary>
    public string Seated { get; init; } = "sit";
}

/// <summary>What brings a person into a room (people.json "room"): decides which places suit them.</summary>
public enum RoomTask
{
    /// <summary>Just being there (hiding from raiders).</summary>
    Stand,
    /// <summary>Resting: in bed by night, seated by day.</summary>
    Rest,
    /// <summary>Doing the building's work.</summary>
    Work,
    /// <summary>A guest at a table.</summary>
    Sit,
    /// <summary>Lying down (the healer's patient).</summary>
    Lie,
}

/// <summary>Hair and beards go grey (data/visuals/people.json "grey"): each person starts at an age of their own between <see cref="From"/> and <see cref="To"/> and is grey <see cref="Years"/> later.</summary>
public sealed record GreyHair(int From, int To, double Years, Rgb Colour)
{
    public static readonly GreyHair None = new(int.MaxValue, int.MaxValue, 1, Rgb.White);
}

/// <summary>Children are drawn smaller (people.json "growth"): <see cref="Newborn"/> of their size at birth, all of it at <see cref="Grown"/> years.</summary>
public sealed record GrowthLook(double Newborn = 1, int Grown = 1)
{
    public double At(int age) => age >= Grown ? 1 : Newborn + (1 - Newborn) * age / Grown;
}

/// <summary>
/// Winter clothes (data/visuals/people.json "winter"; looks only, no equipment system): a share
/// <see cref="Chance"/> of civilians put on <see cref="Over"/> (shared gear) once the cold of the
/// season (0..1, seasons.json "cold" or the snow) passes their own threshold, picked per person
/// between <see cref="ColdFrom"/> and <see cref="ColdTo"/>, so a village dresses up gradually.
/// </summary>
public sealed record WinterWear(string? Over, double Chance, double ColdFrom, double ColdTo)
{
    public static readonly WinterWear None = new(null, 0, 1, 1);
}

/// <summary>Gear soldiers wear over their clothes, by unit id ("default" for the rest).</summary>
public sealed record SoldierGear(string? Helmet, string? Over, string? Weapon, string? Shield);

/// <summary>
/// How people are drawn (data/visuals/people.json): per race proportions, features, colours and
/// wardrobe; shared animations a race may override; and which pose and tool show each task. The
/// simulation never reads it. A new race needs only a block here (and its entry in races.json).
/// </summary>
public sealed class PeopleLook
{
    public const string FileName = "people.json";
    /// <summary>Rigs the painter knows. A race with another skeleton needs a painter for it.</summary>
    public static readonly IReadOnlyList<string> Rigs = ["biped"];
    /// <summary>Animations every set must have (directly or through its base).</summary>
    public static readonly IReadOnlyList<string> RequiredAnimations = ["idle", "walk", "carry"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Dictionary<string, RaceLook> _races;
    private readonly Dictionary<string, PropLook> _props;
    private readonly Dictionary<(string Set, string Anim), AnimationLook> _animations;
    private readonly Dictionary<string, SoldierGear> _soldiers;
    private Dictionary<string, EnemyLook> _enemies = new();

    private PeopleLook(int spriteScale, int supersample, IReadOnlyList<RaceLook> races, IReadOnlyList<PropLook> props,
        IReadOnlyList<string> animationNames, Dictionary<(string, string), AnimationLook> animations,
        IReadOnlyList<WorkRule> work, IReadOnlyDictionary<string, string> cargo, string defaultCargo,
        Dictionary<string, SoldierGear> soldiers, string? envoyProp, string? bannerProp)
    {
        SpriteScale = spriteScale;
        Supersample = supersample;
        Races = races;
        Props = props;
        AnimationNames = animationNames;
        _animations = animations;
        Work = work;
        Cargo = cargo;
        DefaultCargo = defaultCargo;
        _soldiers = soldiers;
        EnvoyProp = envoyProp;
        BannerProp = bannerProp;
        _races = races.ToDictionary(r => r.Id);
        _props = props.ToDictionary(p => p.Id);
    }

    /// <summary>Atlas pixels per screen pixel at zoom 1.</summary>
    public int SpriteScale { get; }
    /// <summary>Samples per atlas pixel along each axis when painting (anti-aliasing).</summary>
    public int Supersample { get; }
    public IReadOnlyList<RaceLook> Races { get; }
    public IReadOnlyList<PropLook> Props { get; }
    /// <summary>Every animation name, in a fixed order (the atlas has a pose block per name).</summary>
    public IReadOnlyList<string> AnimationNames { get; }
    public IReadOnlyList<WorkRule> Work { get; }
    /// <summary>Carried load drawn for a resource (prop id).</summary>
    public IReadOnlyDictionary<string, string> Cargo { get; }
    public string DefaultCargo { get; }
    /// <summary>What the first member of an envoy party carries, and the flag of an army (prop ids).</summary>
    public string? EnvoyProp { get; }
    public string? BannerProp { get; }
    /// <summary>Colour of the player's own soldiers' tabards and shields.</summary>
    public Rgb SettlementColour { get; private init; }

    /// <summary>
    /// How much bigger people are drawn than their real size next to buildings (1 = true scale).
    /// It scales every race alike, so their proportions stay; the atlas keeps its resolution.
    /// </summary>
    public double FigureScale { get; private init; } = 1;
    /// <summary>How the killed fall (people, beasts and monsters alike).</summary>
    public FallSettings Fall { get; private init; } = new();

    /// <summary>Drawn height of a person in metres (build, own jitter, figure scale).</summary>
    public double HeightOf(PersonLook p) => p.Race.Build(p.Appearance).Height * p.HeightScale * FigureScale;

    /// <summary>Drawn footprint radius of a person in metres (for spacing, shadows and clicks).</summary>
    public double RadiusOf(PersonLook p) => p.Race.Build(p.Appearance).Radius * p.WidthScale * FigureScale;

    public RaceLook Race(string id) => _races.TryGetValue(id, out var r) ? r : Races[0];
    public bool HasRace(string id) => _races.ContainsKey(id);
    public PropLook? Prop(string? id) => id is not null && _props.TryGetValue(id, out var p) ? p : null;
    public string CargoProp(string resource) => Cargo.GetValueOrDefault(resource, DefaultCargo);
    /// <summary>A race's fitting of shared gear or one of its own parts.</summary>
    public GrowthLook Growth { get; private init; } = new();
    public GreyHair Grey { get; private init; } = GreyHair.None;
    /// <summary>Winter clothes (stage R7, looks only): who puts them on and when.</summary>
    public WinterWear Winter { get; private init; } = WinterWear.None;

    public PartLook? Part(RaceLook race, string? id) => id is null ? null : race.Parts.FirstOrDefault(p => p.Id == $"{race.Id}.{id}");

    /// <summary>How an enemy that is a person looks; null for beasts and monsters.</summary>
    public EnemyLook? Enemy(string id) => _enemies.GetValueOrDefault(id);
    public IEnumerable<EnemyLook> Enemies => _enemies.Values;

    /// <summary>Units with their own gear (and "default").</summary>
    public IEnumerable<string> SoldierUnits => _soldiers.Keys;

    public SoldierGear Soldier(string unit) => _soldiers.TryGetValue(unit, out var g) ? g : _soldiers.GetValueOrDefault("default", new SoldierGear(null, null, null, null));
    public int AnimationIndex(string name) => AnimationNames.ToList().IndexOf(name);

    /// <summary>The animation a race plays under a name (its own set, then the set's bases).</summary>
    public AnimationLook Animation(RaceLook race, string name) => _animations[(race.AnimationSet, name)];

    public static PeopleLook LoadFromFile(string path, DefDatabase defs) => Parse(File.ReadAllText(path), defs);

    public static PeopleLook Parse(string json, DefDatabase defs)
    {
        FileData file;
        try
        {
            file = JsonSerializer.Deserialize<FileData>(json, JsonOptions) ?? new FileData();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var errors = new List<string>();
        Rgb Colour(string? hex, string where, string fallback = "#808080")
        {
            if (hex is null) return Rgb.Parse(fallback);
            if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
            errors.Add($"{where}: colour '{hex}' is not #rrggbb");
            return Rgb.Parse(fallback);
        }

        // ----- Animations: sets with an optional base set; every name resolves through the chain.
        var sets = file.AnimationSets ?? [];
        var names = new List<string>();
        foreach (var (_, set) in sets)
            foreach (var (name, _) in set.Animations ?? [])
                if (!names.Contains(name)) names.Add(name);
        foreach (var req in RequiredAnimations)
            if (!names.Contains(req)) errors.Add($"{FileName}: animation '{req}' is required");
        var animations = new Dictionary<(string, string), AnimationLook>();
        foreach (var (setId, _) in sets)
        {
            foreach (var name in names)
            {
                var chain = new HashSet<string>(StringComparer.Ordinal);
                string? at = setId;
                AnimData? found = null;
                while (at is not null && chain.Add(at) && sets.TryGetValue(at, out var s))
                {
                    if (s.Animations?.TryGetValue(name, out var a) == true) { found = a; break; }
                    at = s.Base;
                }
                if (at is not null && !sets.ContainsKey(at)) errors.Add($"{FileName}: animation set '{setId}' has unknown base '{at}'");
                if (found is null)
                {
                    errors.Add($"{FileName}: animation set '{setId}' has no '{name}' (directly or through its base)");
                    continue;
                }
                animations[(setId, name)] = ParseAnimation(name, found, $"{FileName}: animation '{setId}.{name}'", errors);
            }
        }

        // ----- Props (tools, weapons, loads): shared by every race.
        var props = new List<PropLook>();
        foreach (var (id, p) in file.Props ?? [])
        {
            if (p.Kind is null || !FigureShapes.PropKinds.Contains(p.Kind)) errors.Add($"{FileName}: prop '{id}' has unknown kind '{p.Kind}'");
            props.Add(new PropLook(id, props.Count, p.Kind ?? "sack", p.Tint ?? TintKey.None, Colour(p.Color, $"prop '{id}'"), p.Params ?? []));
        }
        bool KnownProp(string? id) => id is null || props.Any(p => p.Id == id);

        // ----- Races.
        var races = new List<RaceLook>();
        foreach (var (id, r) in file.Races ?? [])
        {
            var where = $"{FileName}: race '{id}'";
            if (defs.Races.All(d => d.Id != id)) errors.Add($"{where} is not in races.json");
            var rig = r.Rig ?? "biped";
            if (!Rigs.Contains(rig)) errors.Add($"{where}: rig '{rig}' has no painter (known: {string.Join(", ", Rigs)})");
            var set = r.Animations ?? "common";
            if (!sets.ContainsKey(set)) errors.Add($"{where}: unknown animation set '{set}'");

            var builds = new BuildShape[AppearanceTypes.All.Count];
            foreach (var a in AppearanceTypes.All)
            {
                BuildData? b = null;
                if (r.Builds?.TryGetValue(AppearanceTypes.Key(a), out var found) == true) b = found;
                b ??= r.Builds?.Values.FirstOrDefault();
                if (b is null) { errors.Add($"{where}: needs at least one build"); b = new BuildData(); }
                builds[(int)a] = new BuildShape(b.Height, b.Head, b.HeadWidth, b.Legs, b.Arms, b.Shoulders, b.Hips, b.Limbs, b.Hands, b.Feet, b.Chest, b.Belly);
                var s = builds[(int)a];
                if (s.Height is < 0.5 or > 4 || s.Head is <= 0.05 or > 0.4 || s.Legs is <= 0.2 or > 0.7 || s.Arms is <= 0.2 or > 0.7
                    || s.Shoulders <= 0 || s.Hips <= 0 || s.Limbs <= 0 || s.Hands <= 0 || s.Feet <= 0 || s.Head + s.Legs > 0.9)
                    errors.Add($"{where}: build '{AppearanceTypes.Key(a)}' has impossible proportions");
            }
            if ((r.Ears ?? "round") is not ("round" or "pointed" or "large")) errors.Add($"{where}: ears '{r.Ears}' must be round, pointed or large");

            var palettes = new Dictionary<TintKey, IReadOnlyList<Rgb>>();
            foreach (var (key, list) in r.Palettes ?? [])
            {
                if (key is TintKey.None or TintKey.Faction) { errors.Add($"{where}: palette '{key}' cannot be set"); continue; }
                palettes[key] = [.. list.Select(h => Colour(h, where))];
                if (list.Count == 0) errors.Add($"{where}: palette '{key}' is empty");
            }
            foreach (var key in new[] { TintKey.Skin, TintKey.Hair, TintKey.Cloth })
                if (!palettes.ContainsKey(key)) errors.Add($"{where}: palette '{key.ToString().ToLowerInvariant()}' is required");

            var parts = new List<PartLook>();
            // Shared gear (soldiers, envoys) is fitted to every race but never picked at random.
            var wardrobe = (r.Parts ?? []).Select(kv => (kv.Key, kv.Value, Gear: false))
                .Concat((file.Gear ?? []).Select(kv => (kv.Key, kv.Value, Gear: true)));
            foreach (var (pid, p, gear) in wardrobe)
            {
                var pw = $"{where}: part '{pid}'";
                if (p.Slot is not { } slot) { errors.Add($"{pw} needs a slot"); continue; }
                var kind = p.Kind ?? "";
                if (!FigureShapes.PartKinds(slot).Contains(kind)) errors.Add($"{pw}: kind '{kind}' does not fit slot {slot}");
                var tint = p.Tint ?? TintKey.None;
                var appearances = (p.Appearances ?? AppearanceTypes.All.Select(AppearanceTypes.Key).ToList()).Select(k =>
                {
                    var a = AppearanceTypes.All.FirstOrDefault(x => AppearanceTypes.Key(x) == k, (Appearance)(-1));
                    if ((int)a < 0) errors.Add($"{pw}: appearance '{k}' is not masculine, feminine or neutral");
                    return a;
                }).Where(a => (int)a >= 0).ToList();
                if (p.Weight < 0) errors.Add($"{pw}: weight must not be negative");
                if (gear && parts.Any(x => x.Id == $"{id}.{pid}")) errors.Add($"{pw}: the race's own part hides shared gear of the same id");
                parts.Add(new PartLook($"{id}.{pid}", 0, races.Count, slot, kind, tint, Colour(p.Color, pw), appearances, gear ? 0 : p.Weight, p.Params ?? []));
            }
            var chances = new Dictionary<PersonSlot, IReadOnlyDictionary<Appearance, double>>();
            foreach (var (slot, byType) in r.Chances ?? [])
            {
                var m = new Dictionary<Appearance, double>();
                foreach (var a in AppearanceTypes.All)
                {
                    if (byType.TryGetValue(AppearanceTypes.Key(a), out var v) || byType.TryGetValue("any", out v)) m[a] = v;
                }
                foreach (var key in byType.Keys)
                    if (key != "any" && AppearanceTypes.All.All(a => AppearanceTypes.Key(a) != key)) errors.Add($"{where}: chance key '{key}' is not an appearance or 'any'");
                if (byType.Values.Any(v => v is < 0 or > 1)) errors.Add($"{where}: chances are 0..1");
                chances[slot] = m;
            }
            // Every person must be able to dress: each appearance needs a body garment and legwear.
            foreach (var a in AppearanceTypes.All)
                foreach (var slot in new[] { PersonSlot.Legs, PersonSlot.Body })
                    if (!parts.Any(p => p.Slot == slot && p.Appearances.Contains(a) && p.Weight > 0))
                        errors.Add($"{where}: nothing for slot {slot} fits appearance '{AppearanceTypes.Key(a)}'");

            races.Add(new RaceLook(id, races.Count, rig, set, builds, r.HeightJitter, r.WidthJitter, r.Ears ?? "round", r.Nose, r.Brow, palettes, parts, chances));
        }
        foreach (var d in defs.Races)
            if (races.All(r => r.Id != d.Id)) errors.Add($"{FileName}: race '{d.Id}' of races.json has no look");

        // Global part index (atlas order).
        var all = new List<RaceLook>();
        var next = 0;
        foreach (var race in races)
            all.Add(race with { Parts = [.. race.Parts.Select(p => p with { Index = next++ })] });

        // ----- Work rules.
        var work = new List<WorkRule>();
        foreach (var (w, i) in (file.Work ?? []).Select((w, i) => (w, i)))
        {
            var where = $"{FileName}: work rule {i + 1}";
            if (w.Anim is null || !names.Contains(w.Anim)) errors.Add($"{where}: unknown animation '{w.Anim}'");
            if (!KnownProp(w.Tool)) errors.Add($"{where}: unknown tool '{w.Tool}'");
            if (!KnownProp(w.Cargo)) errors.Add($"{where}: unknown cargo '{w.Cargo}'");
            if (w.Building is not null && defs.Buildings.All(b => b.Id != w.Building)) errors.Add($"{where}: unknown building '{w.Building}'");
            if (w.Category is not null && defs.Categories.All(c => c.Id != w.Category)) errors.Add($"{where}: unknown category '{w.Category}'");
            if (w.Resource is not null && defs.Resources.All(r => r.Id != w.Resource)) errors.Add($"{where}: unknown resource '{w.Resource}'");
            work.Add(new WorkRule(w.Step, w.Activity, w.Moving, w.Building, w.Category, w.Resource, w.Anim ?? "idle", w.Tool, w.Cargo, w.Inside) { Room = w.Room, Seated = w.Seated ?? "sit" });
            if (!names.Contains(w.Seated ?? "sit") && (w.Seated is not null || w.Inside)) errors.Add($"{where}: unknown seated animation '{w.Seated ?? "sit"}'");
        }

        var cargo = new Dictionary<string, string>(StringComparer.Ordinal);
        var defaultCargo = "sack";
        foreach (var (res, prop) in file.Cargo ?? [])
        {
            if (!KnownProp(prop)) errors.Add($"{FileName}: cargo of '{res}' names unknown prop '{prop}'");
            if (res == "default") defaultCargo = prop;
            else if (defs.Resources.All(r => r.Id != res)) errors.Add($"{FileName}: cargo names unknown resource '{res}'");
            else cargo[res] = prop;
        }
        if (props.All(p => p.Id != defaultCargo) && (file.Props?.Count ?? 0) > 0) errors.Add($"{FileName}: default cargo '{defaultCargo}' is not a prop");

        var soldiers = new Dictionary<string, SoldierGear>(StringComparer.Ordinal);
        foreach (var (unit, g) in file.Soldiers ?? [])
        {
            if (unit != "default" && defs.Units.All(u => u.Id != unit)) errors.Add($"{FileName}: soldiers names unknown unit '{unit}'");
            foreach (var pid in new[] { g.Weapon, g.Shield })
                if (!KnownProp(pid)) errors.Add($"{FileName}: soldiers '{unit}' names unknown prop '{pid}'");
            foreach (var pid in new[] { g.Helmet, g.Over })
                if (pid is not null && file.Gear?.ContainsKey(pid) != true)
                    errors.Add($"{FileName}: soldiers '{unit}' names '{pid}', which is not in gear");
            soldiers[unit] = new SoldierGear(g.Helmet, g.Over, g.Weapon, g.Shield);
        }
        // ----- Enemies that are people.
        var enemies = new Dictionary<string, EnemyLook>(StringComparer.Ordinal);
        foreach (var (id, e) in file.Enemies ?? [])
        {
            var where = $"{FileName}: enemy '{id}'";
            if (defs.Threats.Enemies.All(x => x.Id != id)) errors.Add($"{where} is not in threats.json");
            var wearers = e.Race is null ? all : all.Where(r => r.Id == e.Race).ToList();
            if (wearers.Count == 0) errors.Add($"{where}: unknown race '{e.Race}'");
            if (e.Gear is not { Count: > 0 }) errors.Add($"{where}: needs at least one set of gear");
            if (e.Chief is { } boss)
            {
                if (string.IsNullOrWhiteSpace(boss.Name)) errors.Add($"{where}: the chief needs a name");
                if (boss.Size is < 0.8 or > 1.5) errors.Add($"{where}: the chief's size must be 0.8..1.5");
            }
            foreach (var g in (e.Gear ?? []).Concat(e.Chief is null ? [] : [e.Chief]))
            {
                foreach (var pid in new[] { g.Weapon, g.Shield })
                    if (!KnownProp(pid)) errors.Add($"{where} names unknown prop '{pid}'");
                foreach (var pid in new[] { g.Helmet, g.Over })
                    if (pid is not null && wearers.Any(r => r.Parts.All(p => p.Id != $"{r.Id}.{pid}"))) errors.Add($"{where} names unknown clothes '{pid}'");
            }
            enemies[id] = new EnemyLook(e.Race, e.Appearances is { Count: > 0 } ? e.Appearances : AppearanceTypes.All,
                [.. (e.Colors ?? ["#5a4a3a"]).Select(c => Colour(c, where))], [.. (e.Gear ?? []).Select(g => new SoldierGear(g.Helmet, g.Over, g.Weapon, g.Shield))])
            {
                Chief = e.Chief is { } c ? new ChiefLook(c.Name ?? "", new SoldierGear(c.Helmet, c.Over, c.Weapon, c.Shield), Colour(c.Color, where), c.Size) : null,
            };
            if (e.Colors is { Count: 0 }) errors.Add($"{where}: colors must not be empty");
        }
        if (!KnownProp(file.Envoy)) errors.Add($"{FileName}: envoy names unknown prop '{file.Envoy}'");
        if (!KnownProp(file.Banner)) errors.Add($"{FileName}: banner names unknown prop '{file.Banner}'");

        var scale = file.SpriteScale ?? 4;
        var ss = file.Supersample ?? 3;
        if (scale is < 1 or > 8) errors.Add($"{FileName}: spriteScale must be 1..8");
        if (ss is < 1 or > 4) errors.Add($"{FileName}: supersample must be 1..4");
        var figureScale = file.FigureScale ?? 1;
        if (file.Fall is { } fall && (fall.Fall <= 0 || fall.Lie < 0 || fall.Fade <= 0)) errors.Add($"{FileName}: fall: seconds must be positive");
        if (figureScale is < 0.5 or > 3) errors.Add($"{FileName}: figureScale must be 0.5..3");
        var settlementColour = Colour(file.SettlementColor, $"{FileName}: settlementColor", "#3a5a9a");
        var grey = GreyHair.None;
        if (file.Grey is { } gd)
        {
            var from = gd.From ?? [];
            if (from.Length != 2 || from[0] < 1 || from[1] < from[0] || gd.Years <= 0) errors.Add($"{FileName}: grey needs from [first, last] age and positive years");
            else grey = new GreyHair(from[0], from[1], gd.Years, Colour(gd.Color, $"{FileName}: grey color", "#d3cfc6"));
        }
        if (file.Growth is { } growth && (growth.Newborn is <= 0.1 or > 1 || growth.Grown < 1)) errors.Add($"{FileName}: growth needs newborn 0.1..1 and grown >= 1");
        var winter = WinterWear.None;
        if (file.Winter is { } wd)
        {
            var cold = wd.Cold ?? [0.3, 0.7];
            winter = new WinterWear(wd.Over, wd.Chance ?? 0.8, cold.Length > 0 ? cold[0] : 0.3, cold.Length > 1 ? cold[1] : 0.7);
            if (wd.Over is null || !(file.Gear ?? []).TryGetValue(wd.Over, out var over) || over.Slot != PersonSlot.Over)
                errors.Add($"{FileName}: winter over must name shared gear of slot over ('{wd.Over}')");
            if (winter.Chance is < 0 or > 1) errors.Add($"{FileName}: winter chance must be 0..1");
            if (cold.Length != 2 || winter.ColdFrom is < 0 or > 1 || winter.ColdTo < winter.ColdFrom || winter.ColdTo > 1)
                errors.Add($"{FileName}: winter cold must be [from, to] with 0 ≤ from ≤ to ≤ 1");
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        return new PeopleLook(scale, ss, all, props, names, animations, work, cargo, defaultCargo, soldiers, file.Envoy, file.Banner)
        {
            SettlementColour = settlementColour,
            FigureScale = figureScale,
            Fall = file.Fall ?? new FallSettings(),
            Winter = winter,
            Grey = grey,
            Growth = file.Growth ?? new GrowthLook(),
            _enemies = enemies,
        };
    }

    private static AnimationLook ParseAnimation(string name, AnimData a, string where, List<string> errors)
    {
        var frames = new List<double[]>();
        foreach (var f in a.Frames ?? [])
        {
            var joints = new double[Enum.GetValues<Joint>().Length];
            foreach (var (key, v) in f)
            {
                if (!Enum.TryParse<Joint>(key, ignoreCase: true, out var j)) { errors.Add($"{where}: unknown joint '{key}'"); continue; }
                joints[(int)j] = v;
            }
            frames.Add(joints);
        }
        // "mirror": the second half of a gait is the first with left and right swapped.
        if (a.Mirror)
        {
            var half = frames.Count;
            for (var i = 0; i < half; i++)
            {
                var m = (double[])frames[i].Clone();
                void Swap(Joint l, Joint r) => (m[(int)l], m[(int)r]) = (frames[i][(int)r], frames[i][(int)l]);
                Swap(Joint.LegL, Joint.LegR); Swap(Joint.KneeL, Joint.KneeR); Swap(Joint.ArmL, Joint.ArmR);
                Swap(Joint.ElbowL, Joint.ElbowR); Swap(Joint.OutL, Joint.OutR);
                m[(int)Joint.Twist] = -frames[i][(int)Joint.Twist];
                frames.Add(m);
            }
        }
        if (frames.Count == 0) { errors.Add($"{where} has no frames"); frames.Add(new double[Enum.GetValues<Joint>().Length]); }
        if (frames.Count > 1 && a.Fps <= 0 && a.Stride <= 0) errors.Add($"{where}: several frames need fps or stride");
        return new AnimationLook(name, a.Fps, a.Stride, a.Cargo, frames);
    }

    // ----- File model -----

    private sealed class FileData
    {
        public int? SpriteScale { get; set; }
        public int? Supersample { get; set; }
        public double? FigureScale { get; set; }
        public FallSettings? Fall { get; set; }
        public WinterData? Winter { get; set; }
        public GreyData? Grey { get; set; }
        public GrowthLook? Growth { get; set; }
        public Dictionary<string, RaceData>? Races { get; set; }
        public Dictionary<string, SetData>? AnimationSets { get; set; }
        public Dictionary<string, PropData>? Props { get; set; }
        public List<WorkData>? Work { get; set; }
        public Dictionary<string, string>? Cargo { get; set; }
        public Dictionary<string, GearData>? Soldiers { get; set; }
        public Dictionary<string, PartData>? Gear { get; set; }
        public Dictionary<string, EnemyData>? Enemies { get; set; }
        public string? Envoy { get; set; }
        public string? Banner { get; set; }
        public string? SettlementColor { get; set; }
    }

    private sealed class GreyData
    {
        public int[]? From { get; set; }
        public double Years { get; set; }
        public string? Color { get; set; }
    }

    private sealed class WinterData
    {
        public string? Over { get; set; }
        public double? Chance { get; set; }
        public double[]? Cold { get; set; }
    }

    private sealed class RaceData
    {
        public string? Rig { get; set; }
        public string? Animations { get; set; }
        public Dictionary<string, BuildData>? Builds { get; set; }
        public double HeightJitter { get; set; } = 0.04;
        public double WidthJitter { get; set; } = 0.05;
        public string? Ears { get; set; }
        public double Nose { get; set; } = 1;
        public double Brow { get; set; }
        public Dictionary<TintKey, List<string>>? Palettes { get; set; }
        public Dictionary<string, PartData>? Parts { get; set; }
        public Dictionary<PersonSlot, Dictionary<string, double>>? Chances { get; set; }
    }

    private sealed class BuildData
    {
        public double Height { get; set; } = 1.7;
        public double Head { get; set; } = 0.13;
        public double HeadWidth { get; set; } = 1;
        public double Legs { get; set; } = 0.47;
        public double Arms { get; set; } = 0.44;
        public double Shoulders { get; set; } = 0.42;
        public double Hips { get; set; } = 0.32;
        public double Limbs { get; set; } = 1;
        public double Hands { get; set; } = 1;
        public double Feet { get; set; } = 1;
        public double Chest { get; set; } = 1;
        public double Belly { get; set; }
    }

    private sealed class PartData
    {
        public PersonSlot? Slot { get; set; }
        public string? Kind { get; set; }
        public TintKey? Tint { get; set; }
        public string? Color { get; set; }
        public List<string>? Appearances { get; set; }
        public double Weight { get; set; } = 1;
        public Dictionary<string, double>? Params { get; set; }
    }

    private sealed class PropData
    {
        public string? Kind { get; set; }
        public TintKey? Tint { get; set; }
        public string? Color { get; set; }
        public Dictionary<string, double>? Params { get; set; }
    }

    private sealed class SetData
    {
        public string? Base { get; set; }
        public Dictionary<string, AnimData>? Animations { get; set; }
    }

    private sealed class AnimData
    {
        public double Fps { get; set; }
        public double Stride { get; set; }
        public bool Mirror { get; set; }
        public bool Cargo { get; set; }
        public List<Dictionary<string, double>>? Frames { get; set; }
    }

    private sealed class WorkData
    {
        public StepKind? Step { get; set; }
        public SettlerActivity? Activity { get; set; }
        public bool? Moving { get; set; }
        public string? Building { get; set; }
        public string? Category { get; set; }
        public string? Resource { get; set; }
        public string? Anim { get; set; }
        public string? Tool { get; set; }
        public string? Cargo { get; set; }
        public bool Inside { get; set; }
        public RoomTask Room { get; set; }
        public string? Seated { get; set; }
    }

    private sealed class EnemyData
    {
        public string? Race { get; set; }
        public List<Appearance>? Appearances { get; set; }
        public List<string>? Colors { get; set; }
        public List<GearData>? Gear { get; set; }
        public ChiefData? Chief { get; set; }
    }

    private sealed class ChiefData : GearData
    {
        public string? Name { get; set; }
        public string? Color { get; set; }
        public double Size { get; set; } = 1.15;
    }

    private class GearData
    {
        public string? Helmet { get; set; }
        public string? Over { get; set; }
        public string? Weapon { get; set; }
        public string? Shield { get; set; }
    }
}
