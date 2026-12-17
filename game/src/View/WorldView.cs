using System;
using System.Collections.Generic;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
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
    private readonly Dictionary<string, Color> _resourceColours = new();
    private readonly List<IDisposable> _subscriptions = [];
    private TerrainView _terrain = null!;
    private Node2D _roadLayer = null!;
    private Node2D _buildingLayer = null!;
    private Node2D _settlerLayer = null!;
    private Node2D _caravanLayer = null!;
    private string _tintSource = "";
    private GameSimulation _sim = null!;
    private BuildingId? _selected;
    private SettlerId? _selectedSettler;

    public int BuildingViewCount => _buildings.Count;
    public int RoadViewCount => _roads.Count;
    public int SettlerViewCount => _settlers.Count;
    public int CaravanViewCount => _caravans.Count;
    public TerrainView Terrain => _terrain;

    /// <summary>Number of terrain cells redrawn after harvesting (for the automated test).</summary>
    public int CellUpdates { get; private set; }

    public BuildingView? GetBuildingView(BuildingId id) => _buildings.GetValueOrDefault(id);
    public SettlerView? GetSettlerView(SettlerId id) => _settlers.GetValueOrDefault(id);

    public override void _Ready()
    {
        _terrain = new TerrainView { Name = "Terrain" };
        _roadLayer = new Node2D { Name = "Roads", ZIndex = 1 };
        _buildingLayer = new Node2D { Name = "Buildings", ZIndex = 2 };
        _settlerLayer = new Node2D { Name = "Settlers", ZIndex = 4 };
        _caravanLayer = new Node2D { Name = "Caravans", ZIndex = 4 };
        AddChild(_terrain);
        AddChild(_roadLayer);
        AddChild(_buildingLayer);
        AddChild(_settlerLayer);
        AddChild(_caravanLayer);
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

        _subscriptions.Add(sim.Events.Subscribe<BuildingPlaced>(e => AddBuilding(e.Building)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e => _buildings[e.Building.Id].Place(e.Building.Position, e.Building.Rotation)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e => RemoveBuilding(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<RoadPlaced>(e => AddRoad(e.Road)));
        _subscriptions.Add(sim.Events.Subscribe<RoadRemoved>(e => RemoveRoad(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerSpawned>(e => AddSettler(e.Settler)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerDied>(e => RemoveSettler(e.Id)));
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
        foreach (var s in world.Settlers)
        {
            if (!_settlers.TryGetValue(s.Id, out var view)) continue;
            var p = s.PreviousPosition + (s.Position - s.PreviousPosition) * alpha;
            view.Position = Units.ToPixels(p);
            view.Cargo = s.HasCargo ? _resourceColours.GetValueOrDefault(s.CargoResource!, Colors.White) : null;
        }

        foreach (var b in world.Buildings)
        {
            if (!_buildings.TryGetValue(b.Id, out var view) || world.GetState(b.Id) is not { } state) continue;
            view.SiteProgress = state.Site is { } site ? (float)site.Progress : null;
            view.Warning = state.Site is not null
                ? (state.Unreachable ? "!" : "")
                : Units.IsQuiet(state.Status) ? "" : "!";
            view.Level = state.Level;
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
        var view = new CaravanView { Name = "Caravan" + c.Id, Position = Units.ToPixels(c.Position) };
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
