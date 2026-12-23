using Settlement.Core.Geometry;

namespace Settlement.Presentation.Interface;

/// <summary>A remembered view: the place in the middle of the screen (metres) and the zoom.</summary>
public sealed record CameraBookmark(double X, double Y, double Zoom)
{
    [System.Text.Json.Serialization.JsonIgnore] public Vec2 At => new(X, Y);
}

/// <summary>The bookmarks of one map, by number.</summary>
public sealed class MapBookmarks
{
    public ulong Seed { get; set; }
    public SortedDictionary<int, CameraBookmark> Places { get; set; } = [];
}

/// <summary>
/// Views the player remembers (stage R12e). They belong to the player and the map, not to the
/// simulation, so they live in the settings by the map's seed; the oldest maps are forgotten.
/// </summary>
public sealed class CameraBookmarks(List<MapBookmarks> maps)
{
    /// <summary>Numbers 1..Count.</summary>
    public const int Count = 5;
    public const int MapsKept = 20;

    private static readonly IReadOnlyDictionary<int, CameraBookmark> None = new Dictionary<int, CameraBookmark>();

    public IReadOnlyDictionary<int, CameraBookmark> Of(ulong seed) => maps.Find(m => m.Seed == seed)?.Places ?? None;

    public void Set(ulong seed, int number, CameraBookmark place)
    {
        if (number is < 1 or > Count) return;
        var map = maps.Find(m => m.Seed == seed) ?? new MapBookmarks { Seed = seed };
        map.Places[number] = place;
        maps.Remove(map);
        maps.Add(map); // the latest last
        if (maps.Count > MapsKept) maps.RemoveRange(0, maps.Count - MapsKept);
    }
}
