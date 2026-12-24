using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;
using Settlement.Game.View;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Game.Controls;

public enum ToolMode { Select, PlaceBuilding, MoveBuilding, Road, Demolish, Wall, SquadOrder, Grove }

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
    private WallGhostView? _wallGhost;
    private BuildGridView? _grid;
    private GroveView? _grove;
    private Vector2 _mouseScreen;
    private bool _hasMouse;
    private Vec2? _roadStart;

    public ToolMode Mode { get; private set; } = ToolMode.Select;
    public string? BuildingDefId { get; private set; }
    /// <summary>What the map shows (the small map draws the same).</summary>
    public WorldView WorldView => _worldView;
    public double GhostRotation { get; private set; }
    public BuildingId? Selected { get; private set; }
    public SettlerId? SelectedSettler { get; private set; }
    public int? SelectedEnemy { get; private set; }
    public int? SelectedParty { get; private set; }
    /// <summary>Squad and order waiting for a click on the map (mode <see cref="ToolMode.SquadOrder"/>).</summary>
    public int? OrderSquad { get; private set; }
    public OrderKind PendingOrder { get; private set; }
    /// <summary>Wall segments the current line would place.</summary>
    public int WallGhostCells { get; private set; }
    public PlacementError GhostError { get; private set; }

    /// <summary>Hint text of the placement ghost (soil fertility, missing technology), empty without a ghost.</summary>
    public string GhostNote => _ghost?.Note ?? "";
    /// <summary>Combinations the building being placed would make where the ghost stands.</summary>
    public List<string> GhostCombos { get; private set; } = [];
    public Vec2? RoadStart => _roadStart;

    /// <summary>Whether the cell grid is shown (only while building).</summary>
    public bool GridVisible => _grid?.Visible ?? false;

    /// <summary>Raised when the selection, mode or a status message changes.</summary>
    public event Action? StateChanged;
    public event Action<string>? Message;
    /// <summary>The camera should turn to a place (world metres).</summary>
    public event Action<Vec2>? LookAtRequested;
    /// <summary>A faction's camp was clicked in select mode (faction id).</summary>
    /// <summary>A squad was ordered against a party of a faction at peace: the player must confirm the war (squad, party).</summary>
    public event Action<int, int>? PartyAttackRequested;

    public override void _Ready() => ZIndex = 3;

    public void Bind(GameSimulation sim, WorldView worldView)
    {
        foreach (var s in _subscriptions) s.Dispose();
        _subscriptions.Clear();
        _sim = sim;
        _worldView = worldView;
        _grid?.QueueFree();
        _grid = Marks.Unshaded(new BuildGridView { Name = "BuildGrid", Visible = false });
        _grid.SetCellSize(sim.World.Map.CellSize);
        worldView.GroundOverlay.AddChild(_grid);
        _grove?.QueueFree();
        _grove = Marks.Unshaded(GroveView.Create(sim.World.Map.CellSize));
        _grove.Name = "Grove";
        worldView.GroundOverlay.AddChild(_grove);
        SetMode(ToolMode.Select);
        Select(null);

        _subscriptions.Add(sim.Events.Subscribe<GroveChanged>(_ => { ShowGrove(); UpdateGhosts(); }));
        _subscriptions.Add(sim.Events.Subscribe<CommandRejected>(OnRejected));
        _subscriptions.Add(sim.Events.Subscribe<BuildingMoved>(e =>
        {
            if (Mode == ToolMode.MoveBuilding && e.Building.Id == Selected) SetMode(ToolMode.Select);
            StateChanged?.Invoke();
        }));
        _subscriptions.Add(sim.Events.Subscribe<BuildingRemoved>(e =>
        {
            // A building that leaves a ruin keeps its id: the selection stays, on the ruin (stage R9e).
            if (e.Id == Selected && _sim.World.GetRuin(e.Id) is null) Select(null);
        }));
        _subscriptions.Add(sim.Events.Subscribe<RuinRemoved>(e =>
        {
            // Cleared: nothing left to select. Restored: the same id is a building site again.
            if (e.Id == Selected && _sim.World.GetBuilding(e.Id) is null) Select(null);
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

    /// <summary>Wall tool: clicks give the ends of a line of segments.</summary>
    public void BeginWall(string defId)
    {
        BuildingDefId = defId;
        SetMode(ToolMode.Wall);
    }

    /// <summary>The next left click on the map gives the squad's order its point, enemy or tower.</summary>
    public void BeginSquadOrder(int squad, OrderKind kind)
    {
        SetMode(ToolMode.SquadOrder);
        OrderSquad = squad;
        PendingOrder = kind;
        StateChanged?.Invoke();
    }

    public void DemolishSelected()
    {
        if (Selected is { } id) _sim.Enqueue(Demolish(id));
    }

    /// <summary>Demolishing a ruin means clearing it (stage R9d); a building is demolished.</summary>
    private IGameCommand Demolish(BuildingId id) =>
        _sim.World.GetRuin(id) is not null ? new ClearRuinCommand(id) : new DemolishBuildingCommand(id);

    public void SetMode(ToolMode mode)
    {
        if (Mode == ToolMode.MoveBuilding && Selected is { } moving) _worldView?.SetDimmed(moving, false);
        Mode = mode;
        _roadStart = null;
        if (mode is not (ToolMode.PlaceBuilding or ToolMode.MoveBuilding or ToolMode.Wall)) BuildingDefId = null;
        if (mode != ToolMode.SquadOrder) OrderSquad = null;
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
                OnLeftClick(click.Position);
                GetViewport().SetInputAsHandled();
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }:
                if (Mode is ToolMode.Road or ToolMode.Wall or ToolMode.Grove && _roadStart is not null) { _roadStart = null; UpdateGhosts(); }
                else SetMode(ToolMode.Select);
                GetViewport().SetInputAsHandled();
                break;

            default:
                if (@event.IsActionPressed(InputActions.RotateLeft)) Rotate(-RotationStep);
                else if (@event.IsActionPressed(InputActions.RotateRight)) Rotate(RotationStep);
                else if (@event.IsActionPressed(InputActions.Cancel))
                {
                    // Nothing to cancel: let Esc through to open the game menu.
                    if (Mode == ToolMode.Select && Selected is null && SelectedSettler is null && SelectedEnemy is null && SelectedParty is null) return;
                    SetMode(ToolMode.Select);
                    Select(null);
                }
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
        if (_hasMouse && (_ghost is not null || _roadGhost is not null || _wallGhost is not null)) UpdateGhosts();
    }

    /// <summary>Building drawn under a screen point (walls and roof count, not only the footprint), with its depth.</summary>
    public (BuildingId Id, double Depth)? BuildingAtScreen(Vector2 screen) =>
        _worldView.BuildingAtCanvas(GetViewport().GetCanvasTransform().AffineInverse() * screen);

    private void OnLeftClick(Vector2 screen)
    {
        var world = ScreenToWorld(screen);
        switch (Mode)
        {
            case ToolMode.Select:
            {
                // People first, by their drawn figure under the cursor (else the ground point where a
                // figure stands, for tiny figures far out), even when a building stands in front of
                // them (a silhouette shows them there); buildings by their whole drawn silhouette.
                if ((_worldView.EnemyAtCanvas(GetViewport().GetCanvasTransform().AffineInverse() * screen) ?? _sim.World.FindEnemyAt(world)?.Id) is { } enemy) SelectEnemy(enemy);
                else if (PartyRules.FindAt(_sim.World, world) is { } party) SelectParty(party.Id);
                else if ((_worldView.SettlerAtCanvas(GetViewport().GetCanvasTransform().AffineInverse() * screen) ?? _worldView.SettlerAt(world)) is { } settler)
                    SelectSettler(settler);
                else if (BuildingAtScreen(screen) is { } hit) Select(hit.Id);
                else Select(null);
                break;
            }
            case ToolMode.Wall when BuildingDefId is not null:
                if (_roadStart is not { } from) { _roadStart = world; UpdateGhosts(); }
                else { _sim.Enqueue(new PlaceWallCommand(BuildingDefId, from, world)); _roadStart = null; UpdateGhosts(); }
                break;
            case ToolMode.SquadOrder when OrderSquad is { } squad:
                IssueOrder(squad, world, BuildingAtScreen(screen)?.Id);
                break;
            case ToolMode.PlaceBuilding when BuildingDefId is not null:
                _sim.Enqueue(new PlaceBuildingCommand(BuildingDefId, world, GhostRotation));
                break;
            case ToolMode.MoveBuilding when Selected is { } id:
                _sim.Enqueue(new MoveBuildingCommand(id, world, GhostRotation));
                break;
            case ToolMode.Road:
                var point = SnapRoadPoint(world);
                if (_roadStart is not { } start) { _roadStart = point; UpdateGhosts(); }
                else _sim.Enqueue(new PlaceRoadCommand(RoadDefId, start, point));
                break;
            case ToolMode.Grove:
                if (_roadStart is not { } corner) _roadStart = world;
                else { _sim.Enqueue(new MarkGroveCommand(corner, world, !Marked(corner))); _roadStart = null; }
                UpdateGhosts();
                break;
            case ToolMode.Demolish:
                if (BuildingAtScreen(screen) is { } b) _sim.Enqueue(Demolish(b.Id));
                else if (_sim.World.FindRoadAt(world) is { } r) _sim.Enqueue(new DemolishRoadCommand(r.Id));
                break;
        }
    }

    private void IssueOrder(int squad, Vec2 world, BuildingId? building)
    {
        var w = _sim.World;
        if (PendingOrder == OrderKind.Attack && w.FindEnemyAt(world, 3) is null && PartyRules.FindAt(w, world) is { } party)
        {
            // A faction's party: at peace, attacking it is a declaration of war the player confirms first.
            SetMode(ToolMode.Select);
            if (w.Diplomacy.Get(party.Faction)?.Stance == Settlement.Simulation.Diplomacy.Stance.War)
                _sim.Enqueue(new AttackPartyCommand(squad, party.Id, Confirmed: true));
            else PartyAttackRequested?.Invoke(squad, party.Id);
            return;
        }
        IGameCommand? command = PendingOrder switch
        {
            OrderKind.Attack => w.FindEnemyAt(world, 3) is { } e ? new SquadOrderCommand(squad, OrderKind.Attack, Enemy: e.Id) : null,
            OrderKind.Garrison => building is { } id && w.GetBuilding(id) is { } b && w.Defs.Building(b.DefId).Defense is not null
                ? new SquadOrderCommand(squad, OrderKind.Garrison, Building: b.Id) : null,
            _ => new SquadOrderCommand(squad, PendingOrder, world),
        };
        if (command is null)
        {
            Message?.Invoke(PendingOrder == OrderKind.Attack ? "Клацніть по ворогу" : "Клацніть по вежі");
            return;
        }
        _sim.Enqueue(command);
        SetMode(ToolMode.Select);
    }

    private void OnRejected(CommandRejected e)
    {
        var maxRoad = _sim.World.Defs.Road(RoadDefId).MaxLength;
        Message?.Invoke("Неможливо: " + Units.Describe(e.Reason, maxRoad));
    }

    private void Select(BuildingId? id)
    {
        ClearSelection();
        Selected = id;
        _worldView?.SetSelected(id);
        StateChanged?.Invoke();
    }

    /// <summary>Finished buildings of the selected one's kind that have a room to look into, by id (stage R11e); empty when it has none.</summary>
    public IReadOnlyList<BuildingId> RoomsLikeSelected()
    {
        if (Selected is not { } id || _sim.World.GetBuilding(id) is not { } b || !_sim.World.IsComplete(id) || _worldView.Visuals.Interiors.Room(b.DefId) is null) return [];
        return [.. _sim.World.Buildings.Where(x => x.DefId == b.DefId && _sim.World.IsComplete(x.Id)).Select(x => x.Id).OrderBy(x => x.Value)];
    }

    /// <summary>Selects the next (or the previous) building of the same kind and brings it into view.</summary>
    public void SelectNextRoom(int step)
    {
        var rooms = RoomsLikeSelected().ToList();
        if (rooms.Count < 2) return;
        var next = rooms[((rooms.IndexOf(Selected!.Value) + step) % rooms.Count + rooms.Count) % rooms.Count];
        Select(next);
        LookAtRequested?.Invoke(_sim.World.GetBuilding(next)!.Position);
    }

    /// <summary>Selects a settler and turns the camera to them.</summary>
    public void ShowSettler(SettlerId id)
    {
        if (_sim.World.GetSettler(id) is not { } s) return;
        if (Mode != ToolMode.Select) SetMode(ToolMode.Select);
        SelectSettler(id);
        LookAt(s.Position);
    }

    /// <summary>Selects a building or a ruin and brings it into view (a click in a panel).</summary>
    public void ShowBuilding(BuildingId id)
    {
        var at = _sim.World.GetBuilding(id)?.Position ?? _sim.World.GetRuin(id)?.Position;
        if (at is not { } p) return;
        if (Mode != ToolMode.Select) SetMode(ToolMode.Select);
        Select(id);
        LookAtRequested?.Invoke(p);
    }

    /// <summary>Brings a place of the map into view.</summary>
    public void LookAt(Vec2 at) => LookAtRequested?.Invoke(at);

    public void ClearSelected() => Select(null);

    /// <summary>People inside a building now, by id (stage R11a).</summary>
    public IReadOnlyList<SettlerId> PeopleInside(BuildingId id) => _worldView?.PeopleInside(id) ?? [];

    /// <summary>The building a settler is inside of, null outdoors.</summary>
    public BuildingId? InsideOf(SettlerId id) => _worldView?.GetSettlerView(id)?.Door.Building ?? _sim.World.GetSettler(id)?.Soldier?.GarrisonedIn;

    /// <summary>Selects a settler (also one inside a building, who cannot be clicked on the map).</summary>
    public void SelectSettler(SettlerId id)
    {
        ClearSelection();
        SelectedSettler = id;
        _worldView?.SetSelectedSettler(id);
        StateChanged?.Invoke();
    }

    public void SelectEnemy(int id)
    {
        ClearSelection();
        SelectedEnemy = id;
        _worldView?.SetSelectedEnemy(id);
        StateChanged?.Invoke();
    }

    private void SelectParty(int id)
    {
        ClearSelection();
        SelectedParty = id;
        _worldView?.SetSelectedParty(id);
        StateChanged?.Invoke();
    }

    private void ClearSelection()
    {
        Selected = null;
        SelectedSettler = null;
        SelectedEnemy = null;
        SelectedParty = null;
        _worldView?.SetSelectedParty(null);
        _worldView?.SetSelected(null);
        _worldView?.SetSelectedSettler(null);
        _worldView?.SetSelectedEnemy(null);
    }

    private void Rotate(double delta)
    {
        if (Mode is not (ToolMode.PlaceBuilding or ToolMode.MoveBuilding)) return;
        GhostRotation = Mathf.Wrap(GhostRotation + delta, -Math.PI, Math.PI);
        UpdateGhosts();
        StateChanged?.Invoke();
    }

    // ---------- Ghosts ----------

    /// <summary>Whether a point lies in a marked grove: a click there starts taking marks off.</summary>
    private bool Marked(Vec2 p)
    {
        var (x, y) = _sim.World.Map.CellOf(p);
        return _sim.World.Map.InBounds(x, y) && _sim.World.Map.Deposits.InGrove(x, y);
    }

    /// <summary>Marked cells, while the grove tool is on.</summary>
    private void ShowGrove()
    {
        if (_grove is null) return;
        _grove.Visible = Mode == ToolMode.Grove;
        var map = _sim.World.Map;
        if (_grove.Visible) _grove.SetCells(map.Deposits.Grove.Select(i => map.CellCenter(i % map.Width, i / map.Width)));
    }

    private string RoadDefId => _sim.World.Defs.Roads[0].Id;

    private void RebuildGhosts()
    {
        var view = _worldView; // may be unset before the world is attached
        if (view is not null) view.ComboPreview = null;
        GhostCombos = [];
        _ghost?.QueueFree();
        _ghost = null;
        _roadGhost?.QueueFree();
        _roadGhost = null;
        _wallGhost?.QueueFree();
        _wallGhost = null;
        WallGhostCells = 0;
        ShowGrove();
        if (_grid is not null) _grid.Visible = Mode is ToolMode.Grove or ToolMode.PlaceBuilding or ToolMode.MoveBuilding or ToolMode.Road or ToolMode.Wall;

        if (Mode is ToolMode.PlaceBuilding or ToolMode.MoveBuilding && BuildingDefId is not null)
        {
            _ghost = BuildingView.Create(_sim.World.Defs.Building(BuildingDefId), _worldView.Visuals, _worldView.GroundOverlay);
            _ghost.Name = "Ghost";
            _ghost.Ghost = GhostState.Valid;
            AddChild(_ghost);
        }
        else if (Mode == ToolMode.Road)
        {
            _roadGhost = Marks.Unshaded(RoadView.Create(_sim.World.Defs.Road(RoadDefId)));
            _roadGhost.Name = "RoadGhost";
            _worldView.GroundOverlay.AddChild(_roadGhost);
        }
        else if (Mode is ToolMode.Wall or ToolMode.Grove)
        {
            _wallGhost = Marks.Unshaded(WallGhostView.Create(_sim.World.Map.CellSize));
            _wallGhost.Name = "WallGhost";
            _worldView.GroundOverlay.AddChild(_wallGhost);
        }
        UpdateGhosts();
    }

    private void UpdateGhosts()
    {
        if (!_hasMouse || _sim is null) return;
        var world = ScreenToWorld(_mouseScreen);
        if (_grid is { Visible: true }) _grid.Focus(world);

        if (_ghost is not null && BuildingDefId is not null)
        {
            GhostError = Mode == ToolMode.MoveBuilding && Selected is { } moving
                ? _sim.World.CheckMove(moving, world, GhostRotation)
                : _sim.World.CheckBuildingPlacement(BuildingDefId, world, GhostRotation);
            _ghost.Place(world, GhostRotation);
            _ghost.Ghost = GhostError == PlacementError.None ? GhostState.Valid : GhostState.Invalid;
            // Fields show the soil they would get.
            var def = _sim.World.Defs.Building(BuildingDefId);
            var notes = new List<string>();
            if (def.Field) notes.Add($"Родючість {_sim.World.FertilityUnder(_sim.World.BuildingFootprint(def, world, GhostRotation)) * 100:0}%");
            if (GhostError == PlacementError.Locked) notes.Add("Потрібна технологія");
            // Combinations the building would make here: named over the ghost, linked on the ground.
            var footprint = _sim.World.BuildingFootprint(def, world, GhostRotation);
            var preview = ComboRules.Preview(_sim.World, BuildingDefId, world, GhostRotation)
                .Where(p => Mode != ToolMode.MoveBuilding || Selected != p.Partner).ToList();
            GhostCombos = preview.Select(p => p.Rule.Id).Distinct().ToList();
            foreach (var name in preview.Select(p => p.Rule.Name).Distinct()) notes.Add("+ " + name);
            _worldView.ComboPreview = preview
                .Where(p => _sim.World.GetBuilding(p.Partner) is not null)
                .Select(p => WorldView.Link(footprint, _sim.World.GetBuilding(p.Partner)!.Footprint, ComboLinkKind.Preview)).ToList();
            _ghost.Note = string.Join("\n", notes);
        }

        if (_wallGhost is not null && BuildingDefId is not null)
        {
            var w = _sim.World;
            var cells = new List<(Vec2, bool)>();
            foreach (var p in w.WallCells(_roadStart ?? world, world))
                cells.Add((p, w.CheckBuildingPlacement(BuildingDefId, p, 0) == PlacementError.None));
            _wallGhost.SetCells(cells);
            WallGhostCells = cells.Count;
            GhostError = cells.Exists(c => c.Item2) ? PlacementError.None : w.CheckBuildingPlacement(BuildingDefId, world, 0);
        }

        if (_wallGhost is not null && Mode == ToolMode.Grove)
        {
            var w = _sim.World;
            var remove = Marked(_roadStart ?? world);
            var cells = w.GroveCells(_roadStart ?? world, world).Select(p => (w.Map.CellCenter(p.X, p.Y), !remove && w.CanBeGrove(p.X, p.Y))).ToList();
            _wallGhost.SetCells(cells);
            WallGhostCells = cells.Count;
        }

        if (_roadGhost is not null)
        {
            if (_roadStart is { } start)
            {
                var end = SnapRoadPoint(world);
                GhostError = _sim.World.CheckRoadPlacement(RoadDefId, start, end);
                _roadGhost.Visible = true;
                _roadGhost.SetSegment(start, end, GhostError == PlacementError.None ? GhostState.Valid : GhostState.Invalid);
            }
            else _roadGhost.Visible = false;
        }
    }

    /// <summary>A road point near an existing road end or side moves onto it, so roads join cleanly.</summary>
    public Vec2 SnapRoadPoint(Vec2 world) =>
        Settlement.Presentation.Roads.RoadSnapping.Snap(world,
            _sim.World.Roads.Select(r => new Settlement.Presentation.Roads.RoadSegment(r.Id.Value, r.Start, r.End, 0)),
            _worldView.Visuals.Roads.SnapRadius);

    public Vec2 ScreenToWorld(Vector2 screen) => Units.ToWorld(GetViewport().GetCanvasTransform().AffineInverse() * screen);
    public Vector2 WorldToScreen(Vec2 world) => GetViewport().GetCanvasTransform() * Units.ToScreen(world);
}
