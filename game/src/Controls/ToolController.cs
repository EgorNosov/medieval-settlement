using System;
using System.Collections.Generic;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Population;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Game.Controls;

public enum ToolMode { Select, PlaceBuilding, MoveBuilding, Road, Demolish }

/// <summary>
/// Turns mouse/keyboard input on the map into simulation commands and shows placement ghosts.
/// Validity shown on the ghost comes from the simulation's own placement check, so the
/// preview and the real result can never disagree.
/// </summary>
public partial class ToolController : Node2D
{
    public const double RotationStep = Math.PI / 12; // 15°

    private readonly List<IDisposable> _subscriptions = [];
    private GameSimulation _sim = null!;
    private WorldView _worldView = null!;
    private BuildingView? _ghost;
    private RoadView? _roadGhost;
    private Vector2 _mouseScreen;
    private bool _hasMouse;
    private Vec2? _roadStart;

    public ToolMode Mode { get; private set; } = ToolMode.Select;
    public string? BuildingDefId { get; private set; }
    public double GhostRotation { get; private set; }
    public BuildingId? Selected { get; private set; }
    public SettlerId? SelectedSettler { get; private set; }
    public PlacementError GhostError { get; private set; }

    /// <summary>Hint text of the placement ghost (soil fertility, missing technology), empty without a ghost.</summary>
    public string GhostNote => _ghost?.Note ?? "";
    public Vec2? RoadStart => _roadStart;

    /// <summary>Raised when the selection, mode or a status message changes.</summary>
    public event Action? StateChanged;
    public event Action<string>? Message;

    public override void _Ready() => ZIndex = 3;

    public void Bind(GameSimulation sim, WorldView worldView)
    {
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
        _sim = sim;
        _worldView = worldView;
        SetMode(ToolMode.Select);
        Select(null);

        _subscriptions.Add(sim.Events.Subscribe<CommandRejected>(OnRejected));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e =>
        {
            if (Mode == ToolMode.MoveBuilding && e.Building.Id == Selected) SetMode(ToolMode.Select);
            StateChanged?.Invoke();
        }));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e =>
        {
            if (e.Id == Selected) Select(null);
        }));
        _subscriptions.Add(sim.Events.Subscribe<RoadPlaced>(e =>
        {
            if (Mode == ToolMode.Road) _roadStart = e.Road.End; // keep drawing from the end
            UpdateGhosts();
        }));
    }

    // ---------- Mode switching (also called by the HUD) ----------

    public void BeginPlacing(string defId)
    {
        BuildingDefId = defId;
        SetMode(ToolMode.PlaceBuilding);
    }

    public void BeginMovingSelected()
    {
        if (Selected is not { } id || _sim.World.GetBuilding(id) is not { } b) return;
        BuildingDefId = b.DefId;
        GhostRotation = b.Rotation;
        SetMode(ToolMode.MoveBuilding);
        _worldView.SetDimmed(id, true);
    }

    public void DemolishSelected()
    {
        if (Selected is { } id) _sim.Enqueue(new DemolishBuildingCommand(id));
    }

    public void SetMode(ToolMode mode)
    {
        if (Mode == ToolMode.MoveBuilding && Selected is { } moving) _worldView?.SetDimmed(moving, false);
        Mode = mode;
        _roadStart = null;
        if (mode != ToolMode.PlaceBuilding && mode != ToolMode.MoveBuilding) BuildingDefId = null;
        if (mode == ToolMode.PlaceBuilding) GhostRotation = 0;
        RebuildGhosts();
        StateChanged?.Invoke();
    }

    // ---------- Input ----------

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion:
                _mouseScreen = motion.Position;
                _hasMouse = true;
                UpdateGhosts();
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click:
                _mouseScreen = click.Position;
                _hasMouse = true;
                OnLeftClick(ScreenToWorld(click.Position));
                GetViewport().SetInputAsHandled();
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }:
                if (Mode == ToolMode.Road && _roadStart is not null) { _roadStart = null; UpdateGhosts(); }
                else SetMode(ToolMode.Select);
                GetViewport().SetInputAsHandled();
                break;

            default:
                if (@event.IsActionPressed(InputActions.RotateLeft)) Rotate(-RotationStep);
                else if (@event.IsActionPressed(InputActions.RotateRight)) Rotate(RotationStep);
                else if (@event.IsActionPressed(InputActions.Cancel)) { SetMode(ToolMode.Select); Select(null); }
                else if (@event.IsActionPressed(InputActions.Demolish)) SetMode(ToolMode.Demolish);
                else if (@event.IsActionPressed(InputActions.Road)) SetMode(ToolMode.Road);
                else return;
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    public override void _Process(double delta)
    {
        // The camera may move under a still mouse; keep ghosts glued to the cursor.
        if (_hasMouse && (_ghost is not null || _roadGhost is not null)) UpdateGhosts();
    }

    private void OnLeftClick(Vec2 world)
    {
        switch (Mode)
        {
            case ToolMode.Select:
                if (_sim.World.FindSettlerAt(world) is { } settler) SelectSettler(settler.Id);
                else Select(_sim.World.FindBuildingAt(world)?.Id);
                break;
            case ToolMode.PlaceBuilding when BuildingDefId is not null:
                _sim.Enqueue(new PlaceBuildingCommand(BuildingDefId, world, GhostRotation));
                break;
            case ToolMode.MoveBuilding when Selected is { } id:
                _sim.Enqueue(new MoveBuildingCommand(id, world, GhostRotation));
                break;
            case ToolMode.Road:
                if (_roadStart is not { } start) { _roadStart = world; UpdateGhosts(); }
                else _sim.Enqueue(new PlaceRoadCommand(RoadDefId, start, world));
                break;
            case ToolMode.Demolish:
                if (_sim.World.FindBuildingAt(world) is { } b) _sim.Enqueue(new DemolishBuildingCommand(b.Id));
                else if (_sim.World.FindRoadAt(world) is { } r) _sim.Enqueue(new DemolishRoadCommand(r.Id));
                break;
        }
    }

    private void OnRejected(CommandRejected e)
    {
        var maxRoad = _sim.World.Defs.Road(RoadDefId).MaxLength;
        Message?.Invoke("Неможливо: " + Units.Describe(e.Reason, maxRoad));
    }

    private void Select(BuildingId? id)
    {
        Selected = id;
        _worldView?.SetSelected(id);
        SelectedSettler = null;
        _worldView?.SetSelectedSettler(null);
        StateChanged?.Invoke();
    }

    private void SelectSettler(SettlerId id)
    {
        Selected = null;
        _worldView?.SetSelected(null);
        SelectedSettler = id;
        _worldView?.SetSelectedSettler(id);
        StateChanged?.Invoke();
    }

    private void Rotate(double delta)
    {
        if (Mode is not (ToolMode.PlaceBuilding or ToolMode.MoveBuilding)) return;
        GhostRotation = Mathf.Wrap(GhostRotation + delta, -Math.PI, Math.PI);
        UpdateGhosts();
        StateChanged?.Invoke();
    }

    // ---------- Ghosts ----------

    private string RoadDefId => _sim.World.Defs.Roads[0].Id;

    private void RebuildGhosts()
    {
        _ghost?.QueueFree();
        _ghost = null;
        _roadGhost?.QueueFree();
        _roadGhost = null;

        if (Mode is ToolMode.PlaceBuilding or ToolMode.MoveBuilding && BuildingDefId is not null)
        {
            _ghost = BuildingView.Create(_sim.World.Defs.Building(BuildingDefId));
            _ghost.Name = "Ghost";
            AddChild(_ghost);
        }
        else if (Mode == ToolMode.Road)
        {
            _roadGhost = RoadView.Create(_sim.World.Defs.Road(RoadDefId));
            _roadGhost.Name = "RoadGhost";
            AddChild(_roadGhost);
        }
        UpdateGhosts();
    }

    private void UpdateGhosts()
    {
        if (!_hasMouse || _sim is null) return;
        var world = ScreenToWorld(_mouseScreen);

        if (_ghost is not null && BuildingDefId is not null)
        {
            GhostError = Mode == ToolMode.MoveBuilding && Selected is { } moving
                ? _sim.World.CheckMove(moving, world, GhostRotation)
                : _sim.World.CheckBuildingPlacement(BuildingDefId, world, GhostRotation);
            _ghost.Place(world, GhostRotation);
            _ghost.Ghost = GhostError == PlacementError.None ? GhostState.Valid : GhostState.Invalid;
            // Fields show the soil they would get.
            var def = _sim.World.Defs.Building(BuildingDefId);
            _ghost.Note = def.Field
                ? $"Родючість {_sim.World.FertilityUnder(_sim.World.BuildingFootprint(def, world, GhostRotation)) * 100:0}%"
                : GhostError == PlacementError.Locked ? "Потрібна технологія" : "";
        }

        if (_roadGhost is not null)
        {
            if (_roadStart is { } start)
            {
                GhostError = _sim.World.CheckRoadPlacement(RoadDefId, start, world);
                _roadGhost.Visible = true;
                _roadGhost.SetSegment(start, world, GhostError == PlacementError.None ? GhostState.Valid : GhostState.Invalid);
            }
            else _roadGhost.Visible = false;
        }
    }

    public Vec2 ScreenToWorld(Vector2 screen) => Units.ToWorld(GetViewport().GetCanvasTransform().AffineInverse() * screen);
    public Vector2 WorldToScreen(Vec2 world) => GetViewport().GetCanvasTransform() * Units.ToPixels(world);
}
