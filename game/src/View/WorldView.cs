using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Trade;
using Settlement.Simulation.Population;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Mirrors simulation state on screen. Reacts to simulation events and reads state each frame;
/// never changes state.
/// </summary>
public partial class WorldView : Node2D
{
    private readonly Dictionary<BuildingId, BuildingView> _buildings = new();
    private readonly Dictionary<RoadId, RoadView> _roads = new();
    private readonly Dictionary<SettlerId, SettlerView> _settlers = new();
    private readonly Dictionary<int, CaravanView> _caravans = new();
    private readonly Dictionary<int, EnemyView> _enemies = new();
    private readonly List<int> _gone = [];
    private readonly Dictionary<string, Color> _resourceColours = new();
    private readonly List<IDisposable> _subscriptions = [];
    private TerrainView _terrain = null!;
    private Node2D _roadLayer = null!;
    private Node2D _buildingLayer = null!;
    private Node2D _settlerLayer = null!;
    private Node2D _caravanLayer = null!;
    private Node2D _enemyLayer = null!;
    private Node2D _factionLayer = null!;
    private readonly Dictionary<string, FactionMarkerView> _factionMarkers = new();
    private string _tintSource = "";
    private GameSimulation _sim = null!;
    private BuildingId? _selected;
    private SettlerId? _selectedSettler;
    private int? _selectedEnemy;
    private readonly Dictionary<int, PartyView> _parties = new();
    private readonly List<int> _goneParties = [];
    private int? _selectedParty;

    public int BuildingViewCount => _buildings.Count;
    public int RoadViewCount => _roads.Count;
    public int SettlerViewCount => _settlers.Count;
    public int CaravanViewCount => _caravans.Count;
    public int EnemyViewCount => _enemies.Count;
    /// <summary>Faction banners on the map edge (faction id → view).</summary>
    public IReadOnlyDictionary<string, FactionMarkerView> FactionMarkers => _factionMarkers;
    /// <summary>Settler discs currently drawn (hidden and garrisoned settlers are not).</summary>
    public int VisibleSettlerCount { get; private set; }
    public TerrainView Terrain => _terrain;

    /// <summary>Number of terrain cells redrawn after harvesting (for the automated test).</summary>
    public int CellUpdates { get; private set; }

    public BuildingView? GetBuildingView(BuildingId id) => _buildings.GetValueOrDefault(id);
    public SettlerView? GetSettlerView(SettlerId id) => _settlers.GetValueOrDefault(id);
    public EnemyView? GetEnemyView(int id) => _enemies.GetValueOrDefault(id);
    public PartyView? GetPartyView(int id) => _parties.GetValueOrDefault(id);
    public int PartyViewCount => _parties.Count;

    public override void _Ready()
    {
        _terrain = new TerrainView { Name = "Terrain" };
        _roadLayer = new Node2D { Name = "Roads", ZIndex = 1 };
        _buildingLayer = new Node2D { Name = "Buildings", ZIndex = 2 };
        _settlerLayer = new Node2D { Name = "Settlers", ZIndex = 4 };
        _caravanLayer = new Node2D { Name = "Caravans", ZIndex = 4 };
        _enemyLayer = new Node2D { Name = "Enemies", ZIndex = 5 };
        _factionLayer = new Node2D { Name = "Factions", ZIndex = 3 };
        AddChild(_terrain);
        AddChild(_factionLayer);
        AddChild(_roadLayer);
        AddChild(_buildingLayer);
        AddChild(_settlerLayer);
        AddChild(_caravanLayer);
        AddChild(_enemyLayer);
    }

    public void Bind(GameSimulation sim)
    {
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
        foreach (var v in _buildings.Values) v.QueueFree();
        foreach (var v in _roads.Values) v.QueueFree();
        foreach (var v in _settlers.Values) v.QueueFree();
        foreach (var v in _caravans.Values) v.QueueFree();
        _caravans.Clear();
        foreach (var v in _enemies.Values) v.QueueFree();
        _enemies.Clear();
        _selectedEnemy = null;
        foreach (var v in _parties.Values) v.QueueFree();
        _parties.Clear();
        _selectedParty = null;
        _tintSource = "";
        _buildings.Clear();
        _roads.Clear();
        _settlers.Clear();
        _selected = null;
        _selectedSettler = null;
        CellUpdates = 0;

        _sim = sim;
        _resourceColours.Clear();
        foreach (var r in sim.World.Defs.Resources) _resourceColours[r.Id] = Units.ParseColour(r.Color);
        _terrain.Build(sim.World.Map, sim.World.Defs);
        foreach (var b in sim.World.Buildings) AddBuilding(b);
        foreach (var r in sim.World.Roads) AddRoad(r);
        foreach (var s in sim.World.Settlers) AddSettler(s);
        foreach (var c in sim.World.Caravans) AddCaravan(c);
        foreach (var v in _factionMarkers.Values) v.QueueFree();
        _factionMarkers.Clear();
        foreach (var f in sim.World.Diplomacy.Factions)
        {
            var def = sim.World.Defs.Factions.First(x => x.Id == f.Id);
            var camp = sim.World.Outposts[f.Id];
            var marker = FactionMarkerView.Create(Units.ParseColour(def.Color), def.Settlement, (float)camp.Width);
            marker.Name = "Faction_" + f.Id;
            marker.Position = Units.ToPixels(camp.Center);
            _factionLayer.AddChild(marker);
            _factionMarkers[f.Id] = marker;
        }

        _subscriptions.Add(sim.Events.Subscribe<BuildingPlaced>(e => AddBuilding(e.Building)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e => _buildings[e.Building.Id].Place(e.Building.Position, e.Building.Rotation)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e => RemoveBuilding(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<RoadPlaced>(e => AddRoad(e.Road)));
        _subscriptions.Add(sim.Events.Subscribe<RoadRemoved>(e => RemoveRoad(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerSpawned>(e => AddSettler(e.Settler)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerDied>(e => RemoveSettler(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Commands.SettlerRemoved>(e => RemoveSettler(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<CaravanSpawned>(e => AddCaravan(e.Caravan)));
        _subscriptions.Add(sim.Events.Subscribe<CaravanLeft>(e => { if (_caravans.Remove(e.Caravan, out var v)) v.QueueFree(); }));
        _subscriptions.Add(sim.Events.Subscribe<CellChanged>(e => { _terrain.UpdateCell(e.X, e.Y); CellUpdates++; }));
    }

    public override void _Process(double delta)
    {
        if (_sim is null) return;
        var world = _sim.World;

        // Settlers move once per tick; draw them between the last two ticks for smooth motion.
        var alpha = _sim.Clock.Alpha;
        var visible = 0;
        foreach (var s in world.Settlers)
        {
            if (!_settlers.TryGetValue(s.Id, out var view)) continue;
            var p = s.PreviousPosition + (s.Position - s.PreviousPosition) * alpha;
            view.Position = Units.ToPixels(p);
            view.Cargo = s.HasCargo ? _resourceColours.GetValueOrDefault(s.CargoResource!, Colors.White) : null;
            // Settlers hiding in buildings and soldiers in towers are not on the map.
            view.Visible = !s.Sheltered;
            if (view.Visible) visible++;
            view.Soldier = s.Soldier is { } soldier ? world.Defs.Unit(soldier.Unit) is { Label.Length: > 0 } unit ? unit.Label : soldier.Unit[..1] : null;
            view.Sick = s.Disease is not null;
            view.Health = (float)s.Health;
        }
        VisibleSettlerCount = visible;

        SyncEnemies(world, alpha);
        SyncParties(world, alpha);
        foreach (var f in world.Diplomacy.Factions)
            if (_factionMarkers.TryGetValue(f.Id, out var marker)) marker.SetWar(f.Stance == Settlement.Simulation.Diplomacy.Stance.War);

        foreach (var b in world.Buildings)
        {
            if (!_buildings.TryGetValue(b.Id, out var view) || world.GetState(b.Id) is not { } state) continue;
            view.SiteProgress = state.Site is { } site ? (float)site.Progress : null;
            view.Warning = state.Site is not null
                ? (state.Unreachable ? "!" : "")
                : Units.IsQuiet(state.Status) ? "" : "!";
            view.Level = state.Level;
            var def = world.Defs.Building(b.DefId);
            view.Fire = (float)state.Fire;
            view.HpShare = def.Hp > 0 ? (float)(state.Hp / def.Hp) : 1f;
            view.Badge = def.Defense is { } defense && state.Site is null ? $"{state.Garrison.Count}/{defense.Garrison}" : "";
            view.UpgradeProgress = state.Upgrade is { } up ? (float)up.Progress : null;
            if (state.Field is { } field)
            {
                var crop = field.Growing is { } c ? _resourceColours.GetValueOrDefault(world.Defs.Crop(c).Resource, Colors.Green) : (Color?)null;
                // Young crops are green; they take the colour of the harvest as they ripen.
                if (crop is { } colour && field.Stage == FieldStage.Growing) crop = new Color(0.35f, 0.65f, 0.25f).Lerp(colour, (float)field.Growth);
                view.SetCrop(crop, field.Stage == FieldStage.Ripe ? 1f : (float)field.Growth);
            }
        }

        foreach (var c in world.Caravans)
        {
            if (!_caravans.TryGetValue(c.Id, out var view)) continue;
            view.Position = Units.ToPixels(c.PreviousPosition + (c.Position - c.PreviousPosition) * alpha);
        }

        // Season colours the land (snowy winter, golden autumn).
        if (world.Season.Tint != _tintSource)
        {
            _tintSource = world.Season.Tint;
            _terrain.Modulate = Units.ParseColour(_tintSource);
        }
    }

    public void SetSelected(BuildingId? id)
    {
        if (_selected is { } old && _buildings.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selected = id;
        if (id is { } now && _buildings.TryGetValue(now, out var view)) view.Selected = true;
    }

    public void SetSelectedEnemy(int? id)
    {
        if (_selectedEnemy is { } old && _enemies.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedEnemy = id;
        if (id is { } now && _enemies.TryGetValue(now, out var view)) view.Selected = true;
    }

    /// <summary>Enemies come and go without an event in some paths (tests); mirror the list each frame.</summary>
    public void SetSelectedParty(int? id)
    {
        if (_selectedParty is { } old && _parties.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedParty = id;
        if (id is { } now && _parties.TryGetValue(now, out var view)) view.Selected = true;
    }

    /// <summary>Faction parties are few: their views follow the list every frame.</summary>
    private void SyncParties(GameWorld world, double alpha)
    {
        var parties = world.Diplomacy.Parties;
        foreach (var p in parties)
        {
            if (!_parties.TryGetValue(p.Id, out var view))
            {
                var def = world.Defs.Factions.First(x => x.Id == p.Faction);
                view = PartyView.Create(Units.ParseColour(def.Color));
                view.Name = "Party" + p.Id;
                view.Selected = _selectedParty == p.Id;
                _enemyLayer.AddChild(view);
                _parties[p.Id] = view;
            }
            view.Position = Units.ToPixels(p.PreviousPosition + (p.Position - p.PreviousPosition) * alpha);
            var max = Settlement.Simulation.World.PartyRules.MaxHp(world, p.Faction) * Math.Max(1, p.Members.Count);
            view.Show(Units.PartyCaption(world, p), p.Members.Count, (float)(p.Members.Sum(m => m.Hp) / max), p.Fighting is not null);
        }
        if (_parties.Count == parties.Count) return;
        _goneParties.Clear();
        foreach (var id in _parties.Keys)
            if (parties.All(p => p.Id != id)) _goneParties.Add(id);
        foreach (var id in _goneParties)
        {
            _parties.Remove(id, out var view);
            view!.QueueFree();
            if (_selectedParty == id) _selectedParty = null;
        }
    }

    private void SyncEnemies(GameWorld world, double alpha)
    {
        foreach (var e in world.Enemies)
        {
            var def = world.Defs.Enemy(e.DefId);
            if (!_enemies.TryGetValue(e.Id, out var view))
            {
                view = EnemyView.Create(Units.ParseColour(def.Color), def.Label, def.Name, def.Hp);
                view.Name = "Enemy" + e.Id;
                _enemyLayer.AddChild(view);
                _enemies[e.Id] = view;
                view.Selected = _selectedEnemy == e.Id;
            }
            view.Position = Units.ToPixels(e.PreviousPosition + (e.Position - e.PreviousPosition) * alpha);
            view.HpShare = (float)(e.Hp / _sim.World.EnemyMaxHp(e));
            view.Loot = e.LootResource is { } loot && e.LootAmount > 0 ? _resourceColours.GetValueOrDefault(loot, Colors.White) : null;
        }
        if (_enemies.Count == world.EnemyCount) return;
        _gone.Clear();
        foreach (var id in _enemies.Keys)
            if (world.GetEnemy(id) is null) _gone.Add(id);
        foreach (var id in _gone)
        {
            _enemies.Remove(id, out var view);
            view!.QueueFree();
            if (_selectedEnemy == id) _selectedEnemy = null;
        }
    }

    public void SetSelectedSettler(SettlerId? id)
    {
        if (_selectedSettler is { } old && _settlers.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selectedSettler = id;
        if (id is { } now && _settlers.TryGetValue(now, out var view)) view.Selected = true;
    }

    public void SetDimmed(BuildingId id, bool dimmed)
    {
        if (_buildings.TryGetValue(id, out var view)) view.Modulate = dimmed ? new Color(1, 1, 1, 0.35f) : Colors.White;
    }

    private void AddBuilding(Building b)
    {
        var view = BuildingView.Create(_sim.World.Defs.Building(b.DefId));
        view.Name = b.Id.ToString();
        view.Place(b.Position, b.Rotation);
        if (_sim.World.GetState(b.Id)?.Site is { } site) view.SiteProgress = (float)site.Progress;
        _buildingLayer.AddChild(view);
        _buildings[b.Id] = view;
    }

    private void RemoveBuilding(BuildingId id)
    {
        if (!_buildings.Remove(id, out var view)) return;
        view.QueueFree();
        if (_selected == id) _selected = null;
    }

    private void AddRoad(Road r)
    {
        var view = RoadView.Create(_sim.World.Defs.Road(r.DefId));
        view.Name = r.Id.ToString();
        view.SetSegment(r.Start, r.End);
        _roadLayer.AddChild(view);
        _roads[r.Id] = view;
    }

    private void RemoveSettler(SettlerId id)
    {
        if (_selectedSettler == id) SetSelectedSettler(null);
        if (_settlers.Remove(id, out var view)) view.QueueFree();
    }

    private void RemoveRoad(RoadId id)
    {
        if (_roads.Remove(id, out var view)) view.QueueFree();
    }

    private void AddCaravan(Caravan c)
    {
        var owner = c.Faction is { } f ? _sim!.World.Defs.Factions.FirstOrDefault(x => x.Id == f)?.Settlement ?? "" : "";
        var view = new CaravanView { Name = "Caravan" + c.Id, Position = Units.ToPixels(c.Position), Merchant = owner };
        _caravanLayer.AddChild(view);
        _caravans[c.Id] = view;
    }

    private void AddSettler(Settler s)
    {
        var view = SettlerView.Create(Units.ParseColour(_sim.World.Defs.Race(s.RaceId).Color), s.Name);
        view.Name = s.Id.ToString();
        view.Position = Units.ToPixels(s.Position);
        _settlerLayer.AddChild(view);
        _settlers[s.Id] = view;
    }
}
