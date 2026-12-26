using System.Text.Json;
using System.Text.Json.Serialization;
using Settlement.Core.Defs;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Presentation.Interiors;

/// <summary>How a building is cut open (interiors.json "cutaway"): metres, seconds, material index.</summary>
public sealed record CutawayLook(double Sill, double FarWall, double Chimney, double Wall, double Seconds, int CutMaterial)
{
    /// <summary>Size of people in a room against life size: true to the furniture by default (outdoors they are drawn bigger).</summary>
    public double People { get; init; } = 1;
    /// <summary>Material of the flames of a burning hearth.</summary>
    public int FlameMaterial { get; init; }
    /// <summary>How much of a lit room's light an opened room has by night when nobody lit it, 0..1 (stage R11e).</summary>
    public double Night { get; init; }
    public RoomWalkRule Walk { get; init; } = RoomWalkRule.None;
}

/// <summary>The room of a building type: its floor, its inner walls' material when set, and its furnishing in order of importance.</summary>
public sealed record RoomLook(int Floor, int? Wall, IReadOnlyList<FurnishingRule> Furnishing);

/// <summary>
/// Interiors of buildings from data/visuals/interiors.json (stage R11): how a building is cut open
/// and what its room looks like. Without the file no building opens.
/// </summary>
public sealed class InteriorLook
{
    public const string FileName = "interiors.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static readonly InteriorLook Empty = new(new CutawayLook(0.45, 2.4, 1.3, 0.18, 0.4, 0), new Dictionary<string, RoomLook>(), new Dictionary<int, int>(), new Dictionary<string, FurnitureLook>());

    private readonly IReadOnlyDictionary<string, RoomLook> _rooms;
    private readonly IReadOnlyDictionary<int, int> _innerWalls;
    private readonly IReadOnlyDictionary<string, FurnitureLook> _goods;
    private IReadOnlyDictionary<string, FurnitureLook> _held = new Dictionary<string, FurnitureLook>();
    private IReadOnlyDictionary<string, FurnitureLook> _icons = new Dictionary<string, FurnitureLook>();

    private InteriorLook(CutawayLook cutaway, IReadOnlyDictionary<string, RoomLook> rooms, IReadOnlyDictionary<int, int> innerWalls, IReadOnlyDictionary<string, FurnitureLook> goods)
    {
        _goods = goods;
        Cutaway = cutaway;
        _rooms = rooms;
        _innerWalls = innerWalls;
    }

    public CutawayLook Cutaway { get; }

    /// <summary>The room of a building type, null when it never opens.</summary>
    public RoomLook? Room(string defId) => _rooms.GetValueOrDefault(defId);

    /// <summary>How a resource looks on a shelf or a pallet (stage R11d), null when it is never shown.</summary>
    public FurnitureLook? Goods(string resource) => _goods.GetValueOrDefault(resource);

    /// <summary>How a resource looks on what is made to hold it (a sword on a rack, a horse in its stall), null when nothing is.</summary>
    public FurnitureLook? Held(string resource) => _held.GetValueOrDefault(resource);

    /// <summary>The shape of a resource's icon where its look on a shelf does not read when small (stage R12b); null = its own look.</summary>
    public FurnitureLook? Icon(string resource) => _icons.GetValueOrDefault(resource);

    /// <summary>What a wall of the given outer material looks like from inside.</summary>
    public int InnerWall(RoomLook room, int outer) => room.Wall ?? _innerWalls.GetValueOrDefault(outer, outer);

    public static InteriorLook Parse(string json, DefDatabase defs, IReadOnlyList<MaterialLook> materials)
    {
        FileData file;
        try
        {
            file = JsonSerializer.Deserialize<FileData>(json, JsonOptions) ?? throw new InvalidDataException($"{FileName} is empty");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var errors = new List<string>();
        int Material(string? id, string where)
        {
            foreach (var m in materials)
                if (m.Id == id) return m.Index;
            errors.Add($"{FileName}: {where} names unknown material '{id}' (materials live in {VisualCatalog.BuildingsFile})");
            return 0;
        }

        var d = Empty.Cutaway;
        var c = file.Cutaway ?? new CutawayData();
        var cutaway = new CutawayLook(c.Sill ?? d.Sill, c.FarWall ?? d.FarWall, c.Chimney ?? d.Chimney, c.Wall ?? d.Wall, c.Seconds ?? d.Seconds,
            Material(c.Cut, "cutaway cut"))
        { People = c.People ?? d.People, FlameMaterial = c.Flame is null ? 0 : Material(c.Flame, "cutaway flame"), Night = c.Night,
            Walk = file.Walk is { } w ? new RoomWalkRule(w.Every, w.Speed, w.Stay) { Leave = w.Leave ?? w.Speed } : RoomWalkRule.None };
        if (cutaway.Night is < 0 or > 1) errors.Add($"{FileName}: cutaway night must be within 0..1");
        if (cutaway.Walk is { Every: < 0 } or { Speed: <= 0 } or { Stay: < 0 } or { Leave: <= 0 }) errors.Add($"{FileName}: walk needs every ≥ 0, speed > 0, stay ≥ 0 and leave > 0");
        if (cutaway.People <= 0) errors.Add($"{FileName}: cutaway people must be above 0");
        if (cutaway.Sill <= 0 || cutaway.FarWall < cutaway.Sill || cutaway.Chimney <= 0) errors.Add($"{FileName}: cutaway needs 0 < sill <= farWall and chimney > 0");
        if (cutaway.Wall is <= 0 or > 0.4) errors.Add($"{FileName}: cutaway wall must be within 0..0.4 m");
        if (cutaway.Seconds < 0) errors.Add($"{FileName}: cutaway seconds must not be negative");

        var inner = new Dictionary<int, int>();
        foreach (var (outer, inside) in file.Walls ?? []) inner[Material(outer, "walls")] = Material(inside, $"walls '{outer}'");

        var furniture = new Dictionary<string, FurnitureLook>(StringComparer.Ordinal);
        var firstHeld = new Dictionary<string, FurnitureLook>(StringComparer.Ordinal);
        foreach (var (id, f) in file.Furniture ?? [])
        {
            if (Look(id, f, $"furniture '{id}'") is not { } look) continue;
            var spots = new List<FurnitureSpot>();
            foreach (var s in f.Spots ?? [])
            {
                if (s.At is not { Length: 3 } || s.At[2] < 0) errors.Add($"{FileName}: a spot of '{id}' needs at [x, y, z ≥ 0]");
                else if (s.Use == RoomUseKind.Sleep && s.Cover is null) errors.Add($"{FileName}: a sleeping spot of '{id}' needs a cover");
                else spots.Add(new FurnitureSpot(s.Use, s.At[0], s.At[1], s.At[2], (int)s.Facing, s.Seat || s.Use == RoomUseKind.Sit, s.Pose, s.Rank,
                    s.Cover is null ? [] : [.. s.Cover.Split('|').Select(m => Material(m, $"furniture '{id}' cover"))]));
            }
            var slots = new List<Vec3>();
            foreach (var at in f.Slots ?? [])
            {
                if (at is not { Length: 3 } || at[2] < 0) errors.Add($"{FileName}: a slot of '{id}' needs [x, y, z ≥ 0]");
                else slots.Add(new Vec3(at[0], at[1], at[2]));
            }
            var holds = new Dictionary<string, FurnitureLook>(StringComparer.Ordinal);
            foreach (var (resource, h) in f.Holds ?? [])
            {
                if (defs.Resources.All(x => x.Id != resource)) errors.Add($"{FileName}: '{id}' holds unknown resource '{resource}'");
                if (Look(resource, h, $"'{resource}' on '{id}'") is { } held) holds[resource] = held;
            }
            if (holds.Count > 0 && slots.Count == 0) errors.Add($"{FileName}: '{id}' holds goods but has no slots");
            if (f.Flame is { } fl && (fl.At is not { Length: 3 } || fl.Size is not [> 0, > 0])) errors.Add($"{FileName}: the flame of '{id}' needs at [x, y, z] and size [width, height]");
            foreach (var (resource, held) in holds) firstHeld.TryAdd(resource, held);
            furniture[id] = look with
            {
                Spots = spots, Slots = slots, Holds = holds,
                Flame = f.Flame is { At: [var fx, var fy, var fz], Size: [var fw, var fh] } ? new FlameLook(fx, fy, fz, fw, fh) : null,
            };
        }
        var goods = new Dictionary<string, FurnitureLook>(StringComparer.Ordinal);
        foreach (var (id, g) in file.Goods ?? [])
        {
            if (defs.Resources.All(x => x.Id != id)) errors.Add($"{FileName}: goods of unknown resource '{id}'");
            if (Look(id, g, $"goods '{id}'") is { } look) goods[id] = look;
        }
        var icons = new Dictionary<string, FurnitureLook>(StringComparer.Ordinal);
        foreach (var (id, g) in file.Icons ?? [])
        {
            if (defs.Resources.All(x => x.Id != id)) errors.Add($"{FileName}: icon of unknown resource '{id}'");
            if (Look(id, g, $"icon '{id}'") is { } look) icons[id] = look;
        }

        FurnitureLook? Look(string id, ShapeData f, string where)
        {
            if (f.Size is not [> 0, > 0] || f.Solids is not { Count: > 0 })
            {
                errors.Add($"{FileName}: {where} needs a size [width, depth] and solids");
                return null;
            }
            var solids = new List<FurnitureSolid>();
            foreach (var s in f.Solids)
            {
                var at = s.At ?? [0, 0, 0];
                if (at.Length != 3 || s.Size is not [> 0, > 0, > 0] || at[2] < 0 || s.Top is < 0 or > 1.5)
                {
                    errors.Add($"{FileName}: a solid of '{id}' needs at [x, y, z ≥ 0], size [width, depth, height] > 0 and top 0..1.5");
                    continue;
                }
                var widest = Math.Max(1, s.Top);
                if (Math.Abs(at[0]) + s.Size[0] * widest / 2 > f.Size[0] / 2 + 1e-6 || Math.Abs(at[1]) + s.Size[1] * widest / 2 > f.Size[1] / 2 + 1e-6)
                    errors.Add($"{FileName}: a solid of '{id}' sticks out of its size");
                if (s.Material is not { Length: > 0 }) errors.Add($"{FileName}: a solid of '{id}' has no material");
                solids.Add(new FurnitureSolid(at[0], at[1], at[2], s.Size[0], s.Size[1], s.Size[2], s.Top, s.Round, [.. (s.Material ?? "").Split('|').Select(m => Material(m, where))]));
            }
            return solids.Count > 0 ? new FurnitureLook(id, f.Size[0], f.Size[1], solids) : null;
        }

        var rooms = new Dictionary<string, RoomLook>(StringComparer.Ordinal);
        foreach (var (id, r) in file.Buildings ?? [])
        {
            if (defs.Buildings.All(b => b.Id != id)) errors.Add($"{FileName}: unknown building '{id}'");
            var rules = new List<FurnishingRule>();
            foreach (var x in r.Furniture ?? [])
            {
                if (!furniture.TryGetValue(x.Item ?? "", out var item)) errors.Add($"{FileName}: '{id}' has unknown furniture '{x.Item}'");
                else if (x.Count < 1 || x.Level < 1 || x.Until < x.Level) errors.Add($"{FileName}: '{id}' {x.Item} needs count ≥ 1 and 1 ≤ level ≤ until");
                else if (x.Goods != GoodsSource.None && item.Slots.Count == 0) errors.Add($"{FileName}: '{id}' {x.Item} shows goods but has no slots for them");
                else rules.Add(new FurnishingRule(x.Goods == GoodsSource.None ? item : item with { Goods = x.Goods }, x.At, x.Per, x.Count, x.Level, x.Until));
            }
            if (rules.SkipWhile(x => x.Per != FurniturePer.Baby).Any(x => x.Per != FurniturePer.Baby)) errors.Add($"{FileName}: '{id}': cradles come last");
            rooms[id] = new RoomLook(Material(r.Floor, $"'{id}' floor"), r.Wall is null ? null : Material(r.Wall, $"'{id}' wall"), rules);
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new InteriorLook(cutaway, rooms, inner, goods) { _held = firstHeld, _icons = icons };
    }

    private sealed class FileData
    {
        public CutawayData? Cutaway { get; set; }
        public WalkData? Walk { get; set; }
        public Dictionary<string, string>? Walls { get; set; }
        public Dictionary<string, FurnitureData>? Furniture { get; set; }
        public Dictionary<string, ShapeData>? Goods { get; set; }
        public Dictionary<string, ShapeData>? Icons { get; set; }
        public Dictionary<string, RoomData>? Buildings { get; set; }
    }

    private class ShapeData
    {
        public double[]? Size { get; set; }
        public List<SolidData>? Solids { get; set; }
    }

    private sealed class FurnitureData : ShapeData
    {
        public List<SpotData>? Spots { get; set; }
        public List<double[]>? Slots { get; set; }
        public Dictionary<string, ShapeData>? Holds { get; set; }
        public FlameData? Flame { get; set; }
    }

    private enum SpotFacing { Back, Right, Front, Left }

    private sealed class SpotData
    {
        public RoomUseKind Use { get; set; }
        public double[]? At { get; set; }
        public SpotFacing Facing { get; set; }
        public bool Seat { get; set; }
        public string? Pose { get; set; }
        public int Rank { get; set; }
        public string? Cover { get; set; }
    }

    private sealed class FlameData
    {
        public double[]? At { get; set; }
        public double[]? Size { get; set; }
    }

    private sealed class SolidData
    {
        public double[]? At { get; set; }
        public double[]? Size { get; set; }
        public double Top { get; set; } = 1;
        public bool Round { get; set; }
        public string? Material { get; set; }
    }

    private sealed class FurnishingData
    {
        public string? Item { get; set; }
        public FurniturePlace At { get; set; }
        public FurniturePer Per { get; set; }
        public GoodsSource Goods { get; set; }
        public int Count { get; set; } = 1;
        public int Level { get; set; } = 1;
        public int Until { get; set; } = int.MaxValue;
    }

    private sealed class CutawayData
    {
        public double? Sill { get; set; }
        public double? FarWall { get; set; }
        public double? Chimney { get; set; }
        public double? Wall { get; set; }
        public double? Seconds { get; set; }
        public string? Cut { get; set; }
        public double? People { get; set; }
        public string? Flame { get; set; }
        public double Night { get; set; }
    }

    private sealed class WalkData
    {
        public double Every { get; set; }
        public double Speed { get; set; }
        public double Stay { get; set; }
        public double? Leave { get; set; }
    }

    private sealed class RoomData
    {
        public string? Floor { get; set; }
        public string? Wall { get; set; }
        public List<FurnishingData>? Furniture { get; set; }
    }
}
