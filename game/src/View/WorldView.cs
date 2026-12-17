using System;
using System.Collections.Generic;
using Godot;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Roads;

namespace Settlement.Game.View;

/// <summary>
/// Mirrors simulation state on screen. Reacts only to simulation events; never changes state.
/// </summary>
public partial class WorldView : Node2D
{
    private readonly Dictionary<BuildingId, BuildingView> _buildings = new();
    private readonly Dictionary<RoadId, RoadView> _roads = new();
    private readonly List<IDisposable> _subscriptions = [];
    private TerrainView _terrain = null!;
    private Node2D _roadLayer = null!;
    private Node2D _buildingLayer = null!;
    private GameSimulation _sim = null!;
    private BuildingId? _selected;

    public int BuildingViewCount => _buildings.Count;
    public int RoadViewCount => _roads.Count;

    public override void _Ready()
    {
        _terrain = new TerrainView { Name = "Terrain" };
        _roadLayer = new Node2D { Name = "Roads", ZIndex = 1 };
        _buildingLayer = new Node2D { Name = "Buildings", ZIndex = 2 };
        AddChild(_terrain);
        AddChild(_roadLayer);
        AddChild(_buildingLayer);
    }

    public void Bind(GameSimulation sim)
    {
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
        foreach (var v in _buildings.Values) v.QueueFree();
        foreach (var v in _roads.Values) v.QueueFree();
        _buildings.Clear();
        _roads.Clear();
        _selected = null;

        _sim = sim;
        _terrain.Build(sim.World.Map, sim.World.Defs);
        foreach (var b in sim.World.Buildings) AddBuilding(b);
        foreach (var r in sim.World.Roads) AddRoad(r);

        _subscriptions.Add(sim.Events.Subscribe<BuildingPlaced>(e => AddBuilding(e.Building)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e => _buildings[e.Building.Id].Place(e.Building.Position, e.Building.Rotation)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e => RemoveBuilding(e.Id)));
        _subscriptions.Add(sim.Events.Subscribe<RoadPlaced>(e => AddRoad(e.Road)));
        _subscriptions.Add(sim.Events.Subscribe<RoadRemoved>(e => RemoveRoad(e.Id)));
    }

    public void SetSelected(BuildingId? id)
    {
        if (_selected is { } old && _buildings.TryGetValue(old, out var oldView)) oldView.Selected = false;
        _selected = id;
        if (id is { } now && _buildings.TryGetValue(now, out var view)) view.Selected = true;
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

    private void RemoveRoad(RoadId id)
    {
        if (_roads.Remove(id, out var view)) view.QueueFree();
    }
}
