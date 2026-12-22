using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Buildings;

namespace Settlement.Presentation.Interiors;

/// <summary>How a building is cut open (interiors.json "cutaway"): metres, seconds, material index.</summary>
public sealed record CutawayLook(double Sill, double FarWall, double Chimney, double Wall, double Seconds, int CutMaterial);

/// <summary>The room of a building type: its floor and, when set, its inner walls' material.</summary>
public sealed record RoomLook(int Floor, int? Wall);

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
    };

    public static readonly InteriorLook Empty = new(new CutawayLook(0.45, 2.4, 1.3, 0.18, 0.4, 0), new Dictionary<string, RoomLook>(), new Dictionary<int, int>());

    private readonly IReadOnlyDictionary<string, RoomLook> _rooms;
    private readonly IReadOnlyDictionary<int, int> _innerWalls;

    private InteriorLook(CutawayLook cutaway, IReadOnlyDictionary<string, RoomLook> rooms, IReadOnlyDictionary<int, int> innerWalls)
    {
        Cutaway = cutaway;
        _rooms = rooms;
        _innerWalls = innerWalls;
    }

    public CutawayLook Cutaway { get; }

    /// <summary>The room of a building type, null when it never opens.</summary>
    public RoomLook? Room(string defId) => _rooms.GetValueOrDefault(defId);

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
            Material(c.Cut, "cutaway cut"));
        if (cutaway.Sill <= 0 || cutaway.FarWall < cutaway.Sill || cutaway.Chimney <= 0) errors.Add($"{FileName}: cutaway needs 0 < sill <= farWall and chimney > 0");
        if (cutaway.Wall is <= 0 or > 0.4) errors.Add($"{FileName}: cutaway wall must be within 0..0.4 m");
        if (cutaway.Seconds < 0) errors.Add($"{FileName}: cutaway seconds must not be negative");

        var inner = new Dictionary<int, int>();
        foreach (var (outer, inside) in file.Walls ?? []) inner[Material(outer, "walls")] = Material(inside, $"walls '{outer}'");

        var rooms = new Dictionary<string, RoomLook>(StringComparer.Ordinal);
        foreach (var (id, r) in file.Buildings ?? [])
        {
            if (defs.Buildings.All(b => b.Id != id)) errors.Add($"{FileName}: unknown building '{id}'");
            rooms[id] = new RoomLook(Material(r.Floor, $"'{id}' floor"), r.Wall is null ? null : Material(r.Wall, $"'{id}' wall"));
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new InteriorLook(cutaway, rooms, inner);
    }

    private sealed class FileData
    {
        public CutawayData? Cutaway { get; set; }
        public Dictionary<string, string>? Walls { get; set; }
        public Dictionary<string, RoomData>? Buildings { get; set; }
    }

    private sealed class CutawayData
    {
        public double? Sill { get; set; }
        public double? FarWall { get; set; }
        public double? Chimney { get; set; }
        public double? Wall { get; set; }
        public double? Seconds { get; set; }
        public string? Cut { get; set; }
    }

    private sealed class RoomData
    {
        public string? Floor { get; set; }
        public string? Wall { get; set; }
    }
}
