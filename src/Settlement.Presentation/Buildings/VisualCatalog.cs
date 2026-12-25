using System.Text.Json;
using System.Text.Json.Serialization;
using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Roads;
using Settlement.Presentation.Light;
using Settlement.Presentation.Seasons;
using Settlement.Presentation.Sound;
using Settlement.Presentation.Terrain;
using Settlement.Presentation.Weather;

namespace Settlement.Presentation.Buildings;

/// <summary>
/// Visual data of the world (data/visuals). Loaded once and validated against the game
/// definitions, like <see cref="DefDatabase"/>: a broken file fails at start-up, not as an
/// invisible building later.
/// </summary>
public sealed class VisualCatalog
{
    public const string BuildingsFile = "buildings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Dictionary<string, BuildingLook> _buildings;
    private readonly IReadOnlyDictionary<BuildingCondition, ConditionDecor> _conditions;

    /// <summary>How a condition changes a building's yard (none for a condition without an entry).</summary>
    public ConditionDecor DecorOf(BuildingCondition condition) => _conditions.GetValueOrDefault(condition, ConditionDecor.None);

    private VisualCatalog(Dictionary<string, BuildingLook> buildings, BuildingStyle style, IReadOnlyDictionary<string, int> comboProps,
        TerrainLook terrain, RoadLook roads, FloraLook flora, SeasonLook seasons, IReadOnlyDictionary<BuildingCondition, ConditionDecor> conditions)
    {
        _conditions = conditions;
        Flora = flora;
        Seasons = seasons;
        FloraSeasons = new FloraSeasons(flora, seasons);
        _buildings = buildings;
        Style = style;
        ComboProps = comboProps;
        Terrain = terrain;
        Roads = roads;
    }

    /// <summary>How roads join, round and switch between cobbles and dirt.</summary>
    public RoadLook Roads { get; }

    /// <summary>Trees, bushes, grass, rocks, yard props and what grows where.</summary>
    public FloraLook Flora { get; }

    /// <summary>How the seasons show on the land.</summary>
    public SeasonLook Seasons { get; }
    /// <summary>The light of the day (light.json; <see cref="SceneLight.Constant"/> without it).</summary>
    public SceneLight Light { get; private init; } = SceneLight.Constant;

    /// <summary>Interiors of buildings (interiors.json; no building opens without it).</summary>
    public InteriorLook Interiors { get; private init; } = InteriorLook.Empty;

    /// <summary>Colours, icon sizes and warnings of the interface (interface.json; built-in defaults without it).</summary>
    public InterfaceLook Interface { get; private init; } = InterfaceLook.Default;

    /// <summary>Quality levels of the picture (graphics.json; one full level without it).</summary>
    public GraphicsLook Graphics { get; private init; } = GraphicsLook.Default;

    /// <summary>What is heard (sound.json; silence without it).</summary>
    public SoundLook Sound { get; private init; } = SoundLook.Silent;

    /// <summary>How the weather looks (weather.json; every weather looks clear without it).</summary>
    public required WeatherLook Weather { get; init; }

    /// <summary>Where each plant is in its year (phenology of <see cref="Flora"/> by <see cref="Seasons"/>).</summary>
    public FloraSeasons FloraSeasons { get; }

    /// <summary>How the ground is painted.</summary>
    public TerrainLook Terrain { get; }

    /// <summary>Building materials, doors and windows: one style for every building.</summary>
    public BuildingStyle Style { get; }

    /// <summary>Pairs of building types that share a yard object when close.</summary>
    /// <summary>Prop shown between the two buildings of an active combination, by combo id (data/defs/combos.json).</summary>
    public IReadOnlyDictionary<string, int> ComboProps { get; }

    /// <summary>The shared prop of a combination, or null when it has none.</summary>
    public int? ComboProp(string comboId) => ComboProps.TryGetValue(comboId, out var p) ? p : null;

    /// <summary>Look of a building type (every building type has one: defaults fill the gaps).</summary>
    public BuildingLook Building(string defId) =>
        _buildings.TryGetValue(defId, out var look) ? look : throw new KeyNotFoundException($"No look for building '{defId}'");

    public static VisualCatalog LoadFromDirectory(string directory, DefDatabase defs)
    {
        string? Optional(string name) => File.Exists(Path.Combine(directory, name)) ? File.ReadAllText(Path.Combine(directory, name)) : null;
        return Parse(File.ReadAllText(Path.Combine(directory, BuildingsFile)), defs, Optional(TerrainLook.FileName), Optional(RoadLook.FileName),
            Optional(FloraLook.FileName), Optional(SeasonLook.FileName), Optional(SceneLight.FileName), Optional(WeatherLook.FileName),
            Optional(InteriorLook.FileName), Optional(InterfaceLook.FileName), Optional(GraphicsLook.FileName), Optional(SoundLook.FileName));
    }

    /// <summary>Parses the visual files; a missing terrain or roads file means built-in defaults, no flora file means no flora (and no props).</summary>
    public static VisualCatalog Parse(string buildingsJson, DefDatabase defs, string? terrainJson = null, string? roadsJson = null,
        string? floraJson = null, string? seasonsJson = null, string? lightJson = null, string? weatherJson = null, string? interiorsJson = null, string? interfaceJson = null, string? graphicsJson = null, string? soundJson = null)
    {
        var weather = weatherJson is null ? WeatherLook.Empty(defs) : WeatherLook.Parse(weatherJson, defs);
        var light = lightJson is null ? SceneLight.Constant : SceneLight.Parse(lightJson);
        var seasons = seasonsJson is null ? SeasonLook.Empty(defs) : SeasonLook.Parse(seasonsJson, defs);
        var flora = floraJson is null ? FloraLook.Empty(defs) : FloraLook.Parse(floraJson, defs);
        BuildingsFileData file;
        try
        {
            file = JsonSerializer.Deserialize<BuildingsFileData>(buildingsJson, JsonOptions) ?? throw new InvalidDataException($"{BuildingsFile} is empty");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{BuildingsFile}: {e.Message}", e);
        }
        var errors = new List<string>();

        // Materials, in file order (their index is what the faces carry).
        var materials = new List<MaterialLook>();
        var materialIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, m) in file.Materials ?? [])
        {
            var colour = Rgb.Black;
            if (Rgb.IsHex(m.Color)) colour = Rgb.Parse(m.Color!);
            else errors.Add($"{BuildingsFile}: material '{id}' needs a #rrggbb colour");
            materialIndex[id] = materials.Count;
            materials.Add(new MaterialLook(id, materials.Count, m.Pattern ?? MaterialPattern.Plain, colour));
        }
        if (materials.Count == 0)
        {
            // No materials in the file: a plain wall, roof, door and window keep every building drawable.
            foreach (var (id, c) in new[] { ("wall", "#d9c9a3"), ("roof", "#8a5a3a"), ("door", "#5e4027"), ("window", "#2c3440") })
            {
                materialIndex[id] = materials.Count;
                materials.Add(new MaterialLook(id, materials.Count, id switch { "door" => MaterialPattern.Door, "window" => MaterialPattern.Window, _ => MaterialPattern.Plain },
                    Rgb.Parse(c)));
            }
        }
        int Material(string? id, string fallback, string where)
        {
            var key = id ?? fallback;
            if (materialIndex.TryGetValue(key, out var i)) return i;
            errors.Add($"{BuildingsFile}: {where} names unknown material '{key}'");
            return 0;
        }
        int Prop(string? id, string where)
        {
            var sp = id is null ? null : flora.Find(id);
            if (sp is { Prop: true }) return sp.Index;
            errors.Add($"{BuildingsFile}: {where} names unknown prop '{id}' (props live in {FloraLook.FileName})");
            return 0;
        }

        var defaults = file.Defaults ?? new PartData();
        var defaultWall = defaults.Wall ?? (materialIndex.ContainsKey("planks") ? "planks" : materials[0].Id);
        var defaultRoof = defaults.Roof ?? (materialIndex.ContainsKey("thatch") ? "thatch" : materials[Math.Min(1, materials.Count - 1)].Id);
        var style = new BuildingStyle(materials, Material(file.Style?.Door, "door", "style"), Material(file.Style?.Window, "window", "style"));

        PartSpec ParsePart(PartData p, string where, bool first)
        {
            var kind = p.Kind ?? PartKind.Body;
            var box = p.Box ?? [0, 0, 1, 1];
            if (box.Length != 4 || box[2] <= 0 || box[3] <= 0 || box[2] > 1.0001 || box[3] > 1.0001
                || Math.Abs(box[0]) + box[2] / 2 > 0.5001 || Math.Abs(box[1]) + box[3] / 2 > 0.5001)
                errors.Add($"{where}: box must be [x, y, width, depth] inside the footprint (shares −0.5..0.5)");
            if (box.Length != 4) box = [0, 0, 1, 1];
            var roofKind = p.Shape ?? (kind == PartKind.Chimney ? RoofKind.Flat : defaults.Shape ?? RoofKind.Gable);
            var spec = new PartSpec(kind, box[0], box[1], box[2], box[3],
                p.Base ?? 0,
                p.WallHeight ?? defaults.WallHeight ?? 2.6,
                p.RoofHeight ?? (kind == PartKind.Chimney ? 0 : defaults.RoofHeight ?? 2.2),
                roofKind,
                Material(p.Wall, kind == PartKind.Chimney ? (materialIndex.ContainsKey("stone") ? "stone" : defaultWall) : defaultWall, where),
                Material(p.Roof, defaultRoof, where),
                p.Overhang ?? (kind == PartKind.Chimney ? 0 : defaults.Overhang ?? 0.3),
                p.Open ?? OpenSides.None,
                p.Door ?? (first && kind == PartKind.Body),
                p.DoorWidth ?? 1.1,
                p.Windows is { Length: > 0 } w ? w[0] : (first && kind == PartKind.Body ? 1 : 0),
                p.Windows is { Length: > 1 } w2 ? w2[1] : (first && kind == PartKind.Body ? 1 : 0));
            if (spec.WallHeight < 0 || spec.RoofHeight < 0 || spec.Base < 0 || spec.Overhang < 0)
                errors.Add($"{where}: heights and overhang must not be negative");
            if (spec.FrontWindows < 0 || spec.SideWindows < 0 || spec.DoorWidth <= 0) errors.Add($"{where}: bad door or windows");
            return spec;
        }

        List<ArchitectureVariant> Variants(VariantData[]? list, string where, bool field)
        {
            if (field) return [new ArchitectureVariant("field", [])];
            if (list is null || list.Length == 0)
                return [new ArchitectureVariant("default", [ParsePart(new PartData(), where, first: true)])];
            return list.Select((v, i) =>
            {
                var w = $"{where} variant {i}";
                var parts = (v.Parts ?? []).Select((p, k) => ParsePart(p, $"{w} part {k}", k == 0)).ToList();
                if (parts.Count == 0) errors.Add($"{w} has no parts");
                return new ArchitectureVariant(v.Name ?? $"variant {i}", parts);
            }).ToList();
        }

        var known = defs.Buildings.Select(b => b.Id).ToHashSet();
        foreach (var id in (file.Buildings ?? []).Keys.Order(StringComparer.Ordinal))
            if (!known.Contains(id)) errors.Add($"{BuildingsFile}: unknown building '{id}'");

        var looks = new Dictionary<string, BuildingLook>();
        foreach (var def in defs.Buildings)
        {
            var own = file.Buildings?.GetValueOrDefault(def.Id) ?? new BuildingData();
            var where = $"{BuildingsFile}: '{def.Id}'";
            var field = own.Field ?? def.Field;
            var levels = new Dictionary<int, IReadOnlyList<ArchitectureVariant>>();
            foreach (var (key, list) in (own.Levels ?? []).OrderBy(l => l.Key, StringComparer.Ordinal))
            {
                if (!int.TryParse(key, out var level) || level < 2) { errors.Add($"{where}: level '{key}' must be a number from 2"); continue; }
                levels[level] = Variants(list, $"{where} level {level}", field);
            }
            var decor = (own.Decor ?? []).Select((d, i) =>
            {
                var count = d.Count ?? [1, 1];
                if (count.Length != 2 || count[0] < 0 || count[1] < count[0]) errors.Add($"{where} decor {i}: count must be [min, max]");
                return new DecorRule(Prop(d.Prop, $"{where} decor {i}"), d.At ?? DecorPlace.Around, count.Length == 2 ? count[0] : 1,
                    count.Length == 2 ? count[1] : 1);
            }).ToList();
            var yard = own.Yard ?? defaults.Yard ?? 1.0;
            if (yard is < 0 or > 3) errors.Add($"{where}: yard must be 0..3 m");
            looks[def.Id] = new BuildingLook(Variants(own.Variants, where, field), levels, decor, yard, field);
        }

        var comboIds = defs.Set.Combos.Combos.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var comboProps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, prop) in file.Combos ?? [])
        {
            var where = $"{BuildingsFile}: combos '{id}'";
            if (!comboIds.Contains(id)) errors.Add($"{where}: unknown combination (data/defs/combos.json)");
            comboProps[id] = Prop(prop, where);
        }

        // Yards by condition (stage R9e): props, and plants too (weeds on a ruin).
        var conditions = new Dictionary<BuildingCondition, ConditionDecor>();
        foreach (var (key, data) in file.Conditions ?? [])
        {
            var where = $"{BuildingsFile}: conditions '{key}'";
            if (!Enum.TryParse<BuildingCondition>(key, ignoreCase: true, out var condition)) { errors.Add($"{where}: unknown condition"); continue; }
            var keep = data.Keep ?? 1;
            if (keep is < 0 or > 1) errors.Add($"{where}: keep must be within 0..1");
            var add = (data.Add ?? []).Select((d, i) =>
            {
                var count = d.Count ?? [1, 1];
                if (count.Length != 2 || count[0] < 0 || count[1] < count[0]) errors.Add($"{where} add {i}: count must be [min, max]");
                var sp = d.Prop is null ? null : flora.Find(d.Prop);
                if (sp is null) errors.Add($"{where} add {i}: unknown prop or plant '{d.Prop}'");
                return new DecorRule(sp?.Index ?? 0, d.At ?? DecorPlace.Around, count.Length == 2 ? count[0] : 1, count.Length == 2 ? count[1] : 1);
            }).ToList();
            conditions[condition] = new ConditionDecor(keep, add);
        }

        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        var terrain = terrainJson is null ? TerrainLook.FromDefs(defs) : TerrainLook.Parse(terrainJson, defs);
        var roads = roadsJson is null ? RoadLook.Default : RoadLook.Parse(roadsJson);
        return new VisualCatalog(looks, style, comboProps, terrain, roads, flora, seasons, conditions) 
        {
            Light = light, Weather = weather,
            Interiors = interiorsJson is null ? InteriorLook.Empty : InteriorLook.Parse(interiorsJson, defs, materials),
            Graphics = graphicsJson is null ? GraphicsLook.Default : GraphicsLook.Parse(graphicsJson),
            Sound = soundJson is null ? SoundLook.Silent : SoundLook.Parse(soundJson, defs),
            Interface = interfaceJson is null ? InterfaceLook.Default : InterfaceLook.Parse(interfaceJson, defs),
        };
    }

    private sealed class BuildingsFileData
    {
        public Dictionary<string, MaterialData>? Materials { get; set; }
        public StyleData? Style { get; set; }
        public PartData? Defaults { get; set; }
        public Dictionary<string, BuildingData>? Buildings { get; set; }
        public Dictionary<string, string>? Combos { get; set; }
        public Dictionary<string, ConditionDecorData>? Conditions { get; set; }
    }

    private sealed class ConditionDecorData
    {
        public double? Keep { get; set; }
        public DecorData[]? Add { get; set; }
    }

    private sealed class MaterialData
    {
        public MaterialPattern? Pattern { get; set; }
        public string? Color { get; set; }
    }

    private sealed class StyleData
    {
        public string? Door { get; set; }
        public string? Window { get; set; }
    }

    private sealed class BuildingData
    {
        public VariantData[]? Variants { get; set; }
        public Dictionary<string, VariantData[]>? Levels { get; set; }
        public DecorData[]? Decor { get; set; }
        public double? Yard { get; set; }
        public bool? Field { get; set; }
    }

    private sealed class VariantData
    {
        public string? Name { get; set; }
        public PartData[]? Parts { get; set; }
    }

    private sealed class PartData
    {
        public PartKind? Kind { get; set; }
        public double[]? Box { get; set; }
        public double? Base { get; set; }
        public double? WallHeight { get; set; }
        public double? RoofHeight { get; set; }
        public RoofKind? Shape { get; set; }
        public string? Wall { get; set; }
        public string? Roof { get; set; }
        public double? Overhang { get; set; }
        public OpenSides? Open { get; set; }
        public bool? Door { get; set; }
        public double? DoorWidth { get; set; }
        public int[]? Windows { get; set; }
        public double? Yard { get; set; }
    }

    private sealed class DecorData
    {
        public string? Prop { get; set; }
        public DecorPlace? At { get; set; }
        public int[]? Count { get; set; }
    }
}
