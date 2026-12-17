using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Construction;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.Resources;
using Settlement.Simulation.Roads;

namespace Settlement.Simulation.World;

public enum PlacementError
{
    None,
    UnknownDefinition,
    OutOfBounds,
    BlockedTerrain,
    BlockedByResource,
    OverlapsBuilding,
    OverlapsRoad,
    TooShort,
    TooLong,
    NotFound,
    CannotMoveCompleted,
}

/// <summary>
/// Complete simulation state: terrain, deposits, buildings (placement + runtime state), roads,
/// settlers and the navigation grid. Mutation happens only through commands and systems;
/// the UI uses the read-only queries.
/// </summary>
public sealed class GameWorld
{
    // SortedDictionary keeps iteration order stable (determinism rule).
    private readonly SortedDictionary<int, Building> _buildings = new();
    private readonly SortedDictionary<int, BuildingState> _states = new();
    private readonly SortedDictionary<int, Road> _roads = new();
    private readonly SortedDictionary<int, Settler> _settlers = new();
    private int _nextBuildingId = 1;
    private int _nextRoadId = 1;
    private int _nextSettlerId = 1;

    public GameWorld(DefDatabase defs, TerrainMap map, ulong seed)
    {
        Defs = defs;
        Map = map;
        Seed = seed;
        Nav = new NavGrid(map.Width, map.Height, map.CellSize);
        var cheapestTerrain = defs.Terrains.Where(t => t.Walkable).Select(t => t.MoveCost).DefaultIfEmpty(1).Min();
        var fastestRoad = defs.Roads.Select(r => r.SpeedMultiplier).DefaultIfEmpty(1).Max();
        Nav.MinCost = (float)Math.Min(cheapestTerrain, cheapestTerrain / fastestRoad);
        RecomputeNav(0, 0, map.Width - 1, map.Height - 1);
    }

    public DefDatabase Defs { get; }
    public TerrainMap Map { get; }
    public NavGrid Nav { get; }
    public ulong Seed { get; }

    // ----- Settlement-wide state -----
    public EconomyStats Stats { get; } = new();
    /// <summary>Current game day (0-based), advanced by the stats system.</summary>
    public long Day { get; internal set; }
    public long LastArrivalDay { get; internal set; }
    /// <summary>Someone is starving and there is no food in storage.</summary>
    public bool Famine { get; internal set; }

    public IEnumerable<Building> Buildings => _buildings.Values;
    public IEnumerable<Road> Roads => _roads.Values;
    public IEnumerable<Settler> Settlers => _settlers.Values;
    public int BuildingCount => _buildings.Count;
    public int RoadCount => _roads.Count;
    public int SettlerCount => _settlers.Count;

    public Building? GetBuilding(BuildingId id) => _buildings.GetValueOrDefault(id.Value);
    public BuildingState? GetState(BuildingId id) => _states.GetValueOrDefault(id.Value);
    public Road? GetRoad(RoadId id) => _roads.GetValueOrDefault(id.Value);
    public Settler? GetSettler(SettlerId id) => _settlers.GetValueOrDefault(id.Value);

    public bool IsComplete(BuildingId id) => GetState(id)?.IsComplete ?? false;

    // =====================================================================
    // Placement queries
    // =====================================================================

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

    public PlacementError CheckMove(BuildingId id, Vec2 position, double rotation)
    {
        var b = GetBuilding(id);
        if (b is null) return PlacementError.NotFound;
        if (IsComplete(id)) return PlacementError.CannotMoveCompleted;
        return CheckBuildingPlacement(b.DefId, position, rotation, ignore: id);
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

    public Settler? FindSettlerAt(Vec2 point, double radius = 1.5) =>
        _settlers.Values
            .Where(s => s.Position.DistanceTo(point) <= radius)
            .OrderBy(s => s.Position.DistanceTo(point)).ThenBy(s => s.Id.Value)
            .FirstOrDefault();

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
        var resource = false;
        for (var j = 0; j <= ny; j++)
        for (var i = 0; i <= nx; i++)
        {
            var p = rect.ToWorld(new Vec2(-rect.Width / 2 + rect.Width * i / nx, -rect.Depth / 2 + rect.Depth * j / ny));
            var t = Map.TerrainAtWorld(p);
            if (t < 0) return PlacementError.OutOfBounds;
            if (!Defs.Terrain(t).Buildable) return PlacementError.BlockedTerrain;
            var (cx, cy) = Map.CellOf(p);
            if (Map.Deposits.HasDeposit(cx, cy)) resource = true;
        }
        return resource ? PlacementError.BlockedByResource : PlacementError.None;
    }

    // =====================================================================
    // Logistics queries
    // =====================================================================

    /// <summary>
    /// Walkable point just outside the building, preferring the entrance (+Y side), then the
    /// back and the two sides. Null when every side is blocked.
    /// </summary>
    public Vec2? AccessPoint(BuildingId id)
    {
        var b = GetBuilding(id);
        if (b is null) return null;
        var f = b.Footprint;
        var gap = Map.CellSize * 0.75 + 0.1;
        Span<Vec2> candidates =
        [
            new(0, f.Depth / 2 + gap), new(0, -f.Depth / 2 - gap),
            new(f.Width / 2 + gap, 0), new(-f.Width / 2 - gap, 0),
        ];
        foreach (var local in candidates)
        {
            var p = f.ToWorld(local);
            if (Map.InWorldBounds(p) && Nav.IsWalkable(p)) return p;
        }
        return null;
    }

    public IEnumerable<(Building Building, Stockpile Storage)> Storages()
    {
        foreach (var (id, state) in _states)
            if (state.Storage is { } s) yield return (_buildings[id], s);
    }

    public int StockTotal(string resource) => Storages().Sum(x => x.Storage.Amount(resource));
    public int StorageCapacityTotal => Storages().Sum(x => x.Storage.Capacity);
    public int StorageUsedTotal => Storages().Sum(x => x.Storage.Total);

    /// <summary>Storages ordered by straight-line distance (then id) from a point.</summary>
    public IEnumerable<(Building Building, Stockpile Storage)> StoragesByDistance(Vec2 from) =>
        Storages().OrderBy(x => x.Building.Position.DistanceTo(from)).ThenBy(x => x.Building.Id.Value);

    public IEnumerable<(Building Building, ConstructionSite Site)> ConstructionSites()
    {
        foreach (var (id, state) in _states)
            if (state.Site is { } site) yield return (_buildings[id], site);
    }

    // =====================================================================
    // Mutations — called by commands and systems only
    // =====================================================================

    internal Building AddBuilding(string defId, Vec2 position, double rotation, bool complete = false)
    {
        var def = Defs.Building(defId);
        var b = new Building(new BuildingId(_nextBuildingId++), defId, position, rotation, BuildingFootprint(def, position, rotation));
        _buildings.Add(b.Id.Value, b);
        var state = new BuildingState { WorkerLimit = def.Workers, StockLimit = def.StockLimit };
        _states.Add(b.Id.Value, state);
        if (complete) Finish(def, state);
        else state.Site = new ConstructionSite(def.Cost, def.BuildWork);
        RecomputeNav(b.Footprint.Bounds());
        return b;
    }

    /// <summary>Turns a site into a working building. Returns false if it was not ready.</summary>
    internal bool CompleteConstruction(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Site is not { IsComplete: true }) return false;
        Finish(Defs.Building(_buildings[id.Value].DefId), state);
        return true;
    }

    private void Finish(BuildingDef def, BuildingState state)
    {
        state.Site = null;
        if (def.StorageCapacity > 0) state.Storage = new Stockpile(def.StorageCapacity);
        if (Defs.RecipeFor(def.Id) is { } recipe)
        {
            // Room for two cycles of inputs (one being worked, one fetched) and a few of outputs.
            var carry = Defs.Population.CarryCapacity;
            state.Input = new Stockpile(Math.Max(recipe.Inputs.Values.Sum() * 2, carry * Math.Max(1, recipe.Inputs.Count)));
            state.Output = new Stockpile(Math.Max(recipe.Outputs.Values.Sum() * 3, carry));
        }
    }

    internal Building MoveBuilding(BuildingId id, Vec2 position, double rotation)
    {
        var old = _buildings[id.Value];
        var def = Defs.Building(old.DefId);
        var moved = old with { Position = position, Rotation = rotation, Footprint = BuildingFootprint(def, position, rotation) };
        _buildings[id.Value] = moved;
        RecomputeNav(old.Footprint.Bounds());
        RecomputeNav(moved.Footprint.Bounds());
        return moved;
    }

    /// <summary>
    /// Removes a building, frees its settlers and refunds materials into the nearest storages
    /// (full refund for a site, <see cref="PopulationSettings.DemolishRefund"/> for a finished one).
    /// Goods stored inside a demolished storage are lost. Returns false when it does not exist.
    /// </summary>
    internal bool RemoveBuilding(BuildingId id)
    {
        if (!_buildings.Remove(id.Value, out var b)) return false;
        _states.Remove(id.Value, out var state);

        foreach (var s in _settlers.Values)
        {
            if (s.Home == id) s.Home = null;
            if (s.Workplace == id) s.Workplace = null;
            if (s.Plan.Any(step => step.Building == id) || s.Reservations.Any(r => r.Building == id)) AbortPlan(s);
        }

        if (state is not null)
        {
            var def = Defs.Building(b.DefId);
            var refund = state.Site is { } site
                ? site.Delivered.ToDictionary(kv => kv.Key, kv => kv.Value)
                : def.Cost.ToDictionary(kv => kv.Key, kv => (int)Math.Floor(kv.Value * Defs.Population.DemolishRefund));
            foreach (var buffer in new[] { state.Input, state.Output })
                if (buffer is not null)
                    foreach (var (res, amount) in buffer.Contents)
                        refund[res] = refund.GetValueOrDefault(res) + amount;
            foreach (var (res, amount) in refund.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                AddToStorages(res, amount, b.Position);
        }

        RecomputeNav(b.Footprint.Bounds());
        return true;
    }

    /// <summary>Puts goods into storages nearest to <paramref name="near"/>; returns what did not fit.</summary>
    internal int AddToStorages(string resource, int amount, Vec2 near)
    {
        foreach (var (_, storage) in StoragesByDistance(near))
        {
            if (amount <= 0) break;
            amount -= storage.Add(resource, amount);
        }
        return amount;
    }

    internal Road AddRoad(string defId, Vec2 start, Vec2 end)
    {
        var def = Defs.Road(defId);
        var r = new Road(new RoadId(_nextRoadId++), defId, start, end, OrientedRect.FromSegment(start, end, def.Width));
        _roads.Add(r.Id.Value, r);
        RecomputeNav(r.Footprint.Bounds());
        return r;
    }

    internal bool RemoveRoad(RoadId id)
    {
        if (!_roads.Remove(id.Value, out var r)) return false;
        RecomputeNav(r.Footprint.Bounds());
        return true;
    }

    internal Settler AddSettler(string raceId, Vec2 position)
    {
        var race = Defs.Race(raceId);
        var n = _nextSettlerId++;
        var name = race.Names[(n - 1) % race.Names.Count];
        if (n > race.Names.Count) name += $" {(n - 1) / race.Names.Count + 1}";
        var s = new Settler(new SettlerId(n), name, raceId, position) { Needs = Enumerable.Repeat(1.0, Defs.Needs.Count).ToArray() };
        _settlers.Add(n, s);
        return s;
    }

    /// <summary>Removes a settler (death): releases claims and frees its bed and job. Cargo is lost.</summary>
    internal bool RemoveSettler(SettlerId id)
    {
        if (!_settlers.TryGetValue(id.Value, out var s)) return false;
        AbortPlan(s);
        if (s.Home is { } home) GetState(home)?.Residents.Remove(id);
        if (s.Workplace is { } work) GetState(work)?.Workers.Remove(id);
        _settlers.Remove(id.Value);
        return true;
    }

    // =====================================================================
    // Economy queries
    // =====================================================================

    /// <summary>What a building makes: its harvested resource or its recipe outputs.</summary>
    public IEnumerable<string> ProductsOf(BuildingDef def)
    {
        if (def.Harvest is { } h) yield return h.Resource;
        if (Defs.RecipeFor(def.Id) is { } r)
            foreach (var res in r.Outputs.Keys) yield return res;
    }

    /// <summary>The building's stock limit is set and the settlement already holds that much of every product.</summary>
    public bool IsStockLimitReached(BuildingId id)
    {
        if (GetBuilding(id) is not { } b || GetState(id)?.StockLimit is not { } limit) return false;
        var products = ProductsOf(Defs.Building(b.DefId)).ToList();
        return products.Count > 0 && products.All(res => StockTotal(res) >= limit);
    }

    /// <summary>Sum of the values of all stored resources for a need (e.g. food units in storage).</summary>
    public double StockValueFor(string needId) =>
        Defs.Resources.Sum(r => r.Needs.TryGetValue(needId, out var v) ? v * StockTotal(r.Id) : 0);

    /// <summary>
    /// Takes resource from a deposit cell. When the deposit runs out the cell may turn into
    /// another terrain (cleared forest). Returns the amount taken and whether the cell changed.
    /// </summary>
    internal (int Taken, bool CellChanged) HarvestDeposit(int x, int y, int amount)
    {
        var resource = Map.Deposits.ResourceAt(x, y);
        var taken = Map.Deposits.Take(x, y, amount);
        if (Map.Deposits.HasDeposit(x, y) || resource < 0) return (taken, false);

        var terrainId = Defs.Terrain(Map.TerrainAt(x, y)).Id;
        var resourceId = Defs.Resources[resource].Id;
        var rule = Defs.WorldGen.Deposits.FirstOrDefault(d => d.Terrain == terrainId && d.Resource == resourceId);
        if (rule?.DepletedTerrain is { } depleted) Map.SetTerrain(x, y, Defs.TerrainIndexOf(depleted));
        RecomputeNav(x, y, x, y);
        return (taken, true);
    }

    /// <summary>Drops a settler's plan and releases everything it had claimed.</summary>
    internal void AbortPlan(Settler s)
    {
        foreach (var r in s.Reservations) Release(r);
        s.Reservations.Clear();
        s.Plan.Clear();
        s.StepIndex = 0;
        s.Path = null;
        s.StepStarted = false;
        s.Timer = 0;
    }

    internal void Release(Reservation r)
    {
        switch (r.Kind)
        {
            case ReservationKind.StorageOut when r.Building is { } b && GetState(b)?.Buffer(r.Buffer) is { } st:
                st.ReleaseOut(r.Resource!, r.Amount);
                break;
            case ReservationKind.StorageIn when r.Building is { } b && GetState(b)?.Buffer(r.Buffer) is { } st:
                st.ReleaseIn(r.Amount);
                break;
            case ReservationKind.SiteDelivery when r.Building is { } b && GetState(b)?.Site is { } site:
                site.ReleaseDelivery(r.Resource!, r.Amount);
                break;
            case ReservationKind.Deposit:
                Map.Deposits.Release(r.CellX, r.CellY);
                break;
        }
    }

    // =====================================================================
    // Navigation grid upkeep
    // =====================================================================

    /// <summary>Rebuilds the whole nav grid after terrain was edited directly (tools, tests).</summary>
    internal void RefreshNavigation() => RecomputeNav(0, 0, Map.Width - 1, Map.Height - 1);

    private void RecomputeNav(Aabb bounds)
    {
        var (x0, y0) = Map.CellOf(new Vec2(bounds.MinX, bounds.MinY));
        var (x1, y1) = Map.CellOf(new Vec2(bounds.MaxX, bounds.MaxY));
        RecomputeNav(x0, y0, x1, y1);
    }

    /// <summary>Cell cost = terrain cost, blocked under buildings, cheaper on roads.</summary>
    private void RecomputeNav(int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var terrain = Defs.Terrain(Map.TerrainAt(x, y));
            if (!terrain.Walkable) { Nav.SetCost(x, y, NavGrid.Blocked); continue; }

            var centre = Map.CellCenter(x, y);
            var cost = (float)terrain.MoveCost;
            var blocked = false;
            foreach (var b in _buildings.Values)
                if (b.Footprint.Bounds().Contains(centre) && b.Footprint.Contains(centre)) { blocked = true; break; }
            if (!blocked)
            {
                foreach (var r in _roads.Values)
                {
                    if (!r.Footprint.Bounds().Contains(centre) || !r.Footprint.Contains(centre)) continue;
                    cost = (float)(terrain.MoveCost / Defs.Road(r.DefId).SpeedMultiplier);
                    break;
                }
            }
            Nav.SetCost(x, y, blocked ? NavGrid.Blocked : cost);
        }
    }
}
