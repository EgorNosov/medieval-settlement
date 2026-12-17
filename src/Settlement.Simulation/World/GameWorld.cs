using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Construction;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Population;
using Settlement.Simulation.Research;
using Settlement.Simulation.Resources;
using Settlement.Simulation.Roads;
using Settlement.Simulation.Trade;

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
    /// <summary>The request does not apply here (not a field, maximum level, nothing to trade…).</summary>
    NotAvailable,
    /// <summary>The technology it needs is not researched yet.</summary>
    Locked,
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
    public ClimateState Climate { get; } = new();
    public ResearchState Research { get; } = new();
    public Market Market { get; } = new();
    /// <summary>Player trade orders by resource.</summary>
    public SortedDictionary<string, TradeOrder> TradeOrders { get; } = new(StringComparer.Ordinal);
    public List<Caravan> Caravans { get; } = [];
    public long LastCaravanDay { get; internal set; }
    internal int NextCaravanId { get; set; } = 1;
    /// <summary>What the last caravan bought and sold (shown in the trade panel).</summary>
    public TradeRecord? LastTrade { get; internal set; }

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
        if (!Research.IsDone(def.RequiresTech)) return PlacementError.Locked;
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
        // Fields and other walkable buildings are worked from inside.
        if (Defs.Building(b.DefId).Walkable) return Nav.IsWalkable(b.Position) ? b.Position : null;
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
        // New buildings and upgrades alike.
        foreach (var (id, state) in _states)
            if (state.ActiveSite is { } site) yield return (_buildings[id], site);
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
        if (complete) Finish(def, state, b);
        else state.Site = new ConstructionSite(def.Cost, def.BuildWork);
        RecomputeNav(b.Footprint.Bounds());
        return b;
    }

    /// <summary>Turns a site into a working building. Returns false if it was not ready.</summary>
    internal bool CompleteConstruction(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Site is not { IsComplete: true }) return false;
        Finish(Defs.Building(_buildings[id.Value].DefId), state, _buildings[id.Value]);
        return true;
    }

    /// <summary>Finishes a built upgrade: next level, larger capacities. Returns false if it was not ready.</summary>
    internal bool CompleteUpgrade(BuildingId id)
    {
        var state = GetState(id);
        if (state?.Upgrade is not { IsComplete: true }) return false;
        var def = Defs.Building(_buildings[id.Value].DefId);
        var oldWorkers = WorkersOf(id);
        state.Upgrade = null;
        state.Level++;
        if (state.WorkerLimit >= oldWorkers) state.WorkerLimit = WorkersOf(id); // a full limit stays full
        if (state.Storage is { } storage) storage.Resize(StorageCapacityOf(def, state.Level));
        return true;
    }

    /// <summary>Why the building cannot be upgraded now; None when it can.</summary>
    public UpgradeError CheckUpgrade(BuildingId id)
    {
        if (GetBuilding(id) is not { } b || GetState(id) is not { } state) return UpgradeError.NotFound;
        if (!state.IsComplete) return UpgradeError.NotFinished;
        if (state.Upgrade is not null) return UpgradeError.InProgress;
        if (NextLevel(b.DefId, state.Level) is not { } next) return UpgradeError.MaxLevel;
        return Research.IsDone(next.RequiresTech) ? UpgradeError.None : UpgradeError.Locked;
    }

    /// <summary>Definition of the level after <paramref name="level"/>, or null at the top.</summary>
    public LevelDef? NextLevel(string defId, int level)
    {
        var levels = Defs.Building(defId).Levels;
        return level - 1 < levels.Count ? levels[level - 1] : null;
    }

    internal void StartUpgrade(BuildingId id)
    {
        var state = GetState(id)!;
        var next = NextLevel(_buildings[id.Value].DefId, state.Level)!;
        state.Upgrade = new ConstructionSite(next.Cost, next.BuildWork);
    }

    // ----- Values that depend on the building level -----

    private static T AtLevel<T>(BuildingDef def, int level, T baseValue, Func<LevelDef, T?> pick) where T : struct
    {
        var value = baseValue;
        for (var i = 0; i < level - 1 && i < def.Levels.Count; i++)
            if (pick(def.Levels[i]) is { } v) value = v;
        return value;
    }

    public int WorkersOf(BuildingId id) => GetBuilding(id) is { } b ? WorkersOf(Defs.Building(b.DefId), GetState(id)!.Level) : 0;
    public static int WorkersOf(BuildingDef def, int level) => AtLevel(def, level, def.Workers, l => l.Workers);
    public int BedsOf(BuildingId id) => GetBuilding(id) is { } b ? AtLevel(Defs.Building(b.DefId), GetState(id)!.Level, Defs.Building(b.DefId).Beds, l => l.Beds) : 0;
    public static int StorageCapacityOf(BuildingDef def, int level) => AtLevel(def, level, def.StorageCapacity, l => l.StorageCapacity);
    /// <summary>Work speed multiplier of the building's current level.</summary>
    public double WorkSpeedOf(BuildingId id)
    {
        if (GetBuilding(id) is not { } b) return 1;
        var def = Defs.Building(b.DefId);
        var level = GetState(id)!.Level;
        return level >= 2 && level - 2 < def.Levels.Count ? def.Levels[level - 2].WorkSpeed : 1;
    }

    private void Finish(BuildingDef def, BuildingState state, Building building)
    {
        state.Site = null;
        if (def.StorageCapacity > 0) state.Storage = new Stockpile(StorageCapacityOf(def, state.Level));
        if (def.Field)
        {
            state.Field = new FieldState
            {
                Crop = Defs.Crops[0].Id,
                Fertility = FertilityUnder(building.Footprint),
                AreaM2 = def.Width * def.Depth,
            };
        }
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
            // Materials already delivered to an unfinished upgrade come back in full.
            if (state.Upgrade is { } upgrade)
                foreach (var (res, amount) in upgrade.Delivered)
                    refund[res] = refund.GetValueOrDefault(res) + amount;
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

    // ----- Research -----

    /// <summary>Technologies whose prerequisites are researched and that are not done yet.</summary>
    public bool CanResearch(string techId) =>
        Defs.TryGetTech(techId, out var t) && !Research.Done.Contains(techId) && t.Requires.All(Research.Done.Contains);

    internal void SetResearch(string? techId) => Research.Current = techId;

    /// <summary>Adds points to the current technology; returns its id when it gets researched.</summary>
    internal string? AddResearchPoints(double points)
    {
        if (Research.Current is not { } id) return null;
        var progress = Research.ProgressOf(id) + points;
        Research.Progress[id] = progress;
        if (progress + 1e-9 < Defs.Tech(id).Cost) return null;
        Research.Done.Add(id);
        Research.Current = null;
        return id;
    }

    /// <summary>Marks a technology researched (start bonuses, tests).</summary>
    internal void CompleteResearch(string techId)
    {
        Research.Done.Add(techId);
        if (Research.Current == techId) Research.Current = null;
    }

    // ----- Climate -----

    public SeasonDef Season => Defs.Seasons[Climate.Season];
    public WeatherDef Weather => Defs.Weather[Climate.Weather];
    /// <summary>How much faster than normal a need decays today (season × weather).</summary>
    public double NeedDecayFactor(string needId) =>
        Season.NeedDecay.GetValueOrDefault(needId, 1) * Weather.NeedDecay.GetValueOrDefault(needId, 1);
    public double CropGrowthFactor => Season.Growth * Weather.Growth;
    public double CropDamagePerDay => Season.CropDamage + Weather.CropDamage;
    public double WalkSpeedFactor => Weather.WalkSpeed;
    public bool IsHarvestBlocked(string resource) => Season.BlockedHarvest.Contains(resource);

    /// <summary>Average crop fertility (terrain × soil) of the cells under a footprint.</summary>
    public double FertilityUnder(OrientedRect rect)
    {
        double sum = 0;
        var n = 0;
        var step = Map.CellSize;
        var nx = Math.Max(1, (int)Math.Round(rect.Width / step));
        var ny = Math.Max(1, (int)Math.Round(rect.Depth / step));
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var p = rect.ToWorld(new Vec2(-rect.Width / 2 + step * (i + 0.5), -rect.Depth / 2 + step * (j + 0.5)));
            if (!Map.InWorldBounds(p)) continue;
            var (cx, cy) = Map.CellOf(p);
            sum += Defs.Terrain(Map.TerrainAt(cx, cy)).Fertility * Map.SoilAt(cx, cy);
            n++;
        }
        return n == 0 ? 0 : sum / n;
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
            case ReservationKind.SiteDelivery when r.Building is { } b && GetState(b)?.ActiveSite is { } site:
                site.ReleaseDelivery(r.Resource!, r.Amount);
                break;
            case ReservationKind.FieldWork when r.Building is { } b && GetState(b)?.Field is { } field:
                field.Claimed = false;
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
                if (!Defs.Building(b.DefId).Walkable && b.Footprint.Bounds().Contains(centre) && b.Footprint.Contains(centre)) { blocked = true; break; }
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
