using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Roads;

namespace Settlement.Simulation.World;

public enum PlacementError
{
    None,
    UnknownDefinition,
    OutOfBounds,
    BlockedTerrain,
    OverlapsBuilding,
    OverlapsRoad,
    TooShort,
    TooLong,
    NotFound,
}

/// <summary>
/// Complete simulation state for stage 1: terrain, buildings and roads.
/// Mutation happens only through commands; the UI uses the read-only queries.
/// </summary>
public sealed class GameWorld
{
    // SortedDictionary keeps iteration order stable (determinism rule).
    private readonly SortedDictionary<int, Building> _buildings = new();
    private readonly SortedDictionary<int, Road> _roads = new();
    private int _nextBuildingId = 1;
    private int _nextRoadId = 1;

    public GameWorld(DefDatabase defs, TerrainMap map, ulong seed)
    {
        Defs = defs;
        Map = map;
        Seed = seed;
    }

    public DefDatabase Defs { get; }
    public TerrainMap Map { get; }
    public ulong Seed { get; }

    public IEnumerable<Building> Buildings => _buildings.Values;
    public IEnumerable<Road> Roads => _roads.Values;
    public int BuildingCount => _buildings.Count;
    public int RoadCount => _roads.Count;

    public Building? GetBuilding(BuildingId id) => _buildings.GetValueOrDefault(id.Value);
    public Road? GetRoad(RoadId id) => _roads.GetValueOrDefault(id.Value);

    // ---------- Queries ----------

    public OrientedRect BuildingFootprint(BuildingDef def, Vec2 position, double rotation) =>
        new(position, def.Width, def.Depth, rotation);

    public PlacementError CheckBuildingPlacement(string defId, Vec2 position, double rotation, BuildingId? ignore = null)
    {
        if (!Defs.TryGetBuilding(defId, out var def)) return PlacementError.UnknownDefinition;
        var rect = BuildingFootprint(def, position, rotation);

        var terrain = CheckTerrain(rect);
        if (terrain != PlacementError.None) return terrain;

        foreach (var b in _buildings.Values)
            if (b.Id != ignore && b.Footprint.Intersects(rect)) return PlacementError.OverlapsBuilding;
        foreach (var r in _roads.Values)
            if (r.Footprint.Intersects(rect)) return PlacementError.OverlapsRoad;

        return PlacementError.None;
    }

    public PlacementError CheckRoadPlacement(string defId, Vec2 start, Vec2 end)
    {
        if (!Defs.TryGetRoad(defId, out var def)) return PlacementError.UnknownDefinition;
        var length = start.DistanceTo(end);
        if (length < def.MinLength) return PlacementError.TooShort;
        if (length > def.MaxLength) return PlacementError.TooLong;

        var rect = OrientedRect.FromSegment(start, end, def.Width);
        var terrain = CheckTerrain(rect);
        if (terrain != PlacementError.None) return terrain;

        foreach (var b in _buildings.Values)
            if (b.Footprint.Intersects(rect)) return PlacementError.OverlapsBuilding;

        // Roads may cross and join other roads.
        return PlacementError.None;
    }

    /// <summary>Topmost building whose footprint contains the point (highest id wins).</summary>
    public Building? FindBuildingAt(Vec2 point) =>
        _buildings.Values.LastOrDefault(b => b.Footprint.Contains(point));

    public Road? FindRoadAt(Vec2 point) =>
        _roads.Values.LastOrDefault(r => r.Footprint.Contains(point));

    /// <summary>
    /// Samples the footprint at half-cell spacing (edges included) so no covered cell is skipped.
    /// </summary>
    private PlacementError CheckTerrain(OrientedRect rect)
    {
        foreach (var corner in rect.Corners())
            if (!Map.InWorldBounds(corner)) return PlacementError.OutOfBounds;

        var step = Map.CellSize / 2;
        var nx = Math.Max(1, (int)Math.Ceiling(rect.Width / step));
        var ny = Math.Max(1, (int)Math.Ceiling(rect.Depth / step));
        for (var j = 0; j <= ny; j++)
        for (var i = 0; i <= nx; i++)
        {
            var local = new Vec2(-rect.Width / 2 + rect.Width * i / nx, -rect.Depth / 2 + rect.Depth * j / ny);
            var t = Map.TerrainAtWorld(rect.ToWorld(local));
            if (t < 0) return PlacementError.OutOfBounds;
            if (!Defs.Terrain(t).Buildable) return PlacementError.BlockedTerrain;
        }
        return PlacementError.None;
    }

    // ---------- Mutations (called by commands only) ----------

    internal Building AddBuilding(string defId, Vec2 position, double rotation)
    {
        var def = Defs.Building(defId);
        var b = new Building(new BuildingId(_nextBuildingId++), defId, position, rotation, BuildingFootprint(def, position, rotation));
        _buildings.Add(b.Id.Value, b);
        return b;
    }

    internal Building MoveBuilding(BuildingId id, Vec2 position, double rotation)
    {
        var old = _buildings[id.Value];
        var def = Defs.Building(old.DefId);
        var moved = old with { Position = position, Rotation = rotation, Footprint = BuildingFootprint(def, position, rotation) };
        _buildings[id.Value] = moved;
        return moved;
    }

    internal bool RemoveBuilding(BuildingId id) => _buildings.Remove(id.Value);

    internal Road AddRoad(string defId, Vec2 start, Vec2 end)
    {
        var def = Defs.Road(defId);
        var r = new Road(new RoadId(_nextRoadId++), defId, start, end, OrientedRect.FromSegment(start, end, def.Width));
        _roads.Add(r.Id.Value, r);
        return r;
    }

    internal bool RemoveRoad(RoadId id) => _roads.Remove(id.Value);
}
