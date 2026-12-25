using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Research;
using Settlement.Simulation.Trade;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Commands;

/// <summary>
/// A player action. Commands are the only way the presentation layer changes the
/// simulation; they are plain data so they can later be saved, replayed or sent over network.
/// </summary>
public interface IGameCommand
{
    void Execute(CommandContext context);
}

public sealed record CommandContext(GameWorld World, EventBus Events, long Tick)
{
    public void Reject(IGameCommand command, PlacementError reason) =>
        Events.Publish(new CommandRejected(command, reason));
}

public sealed record CommandRejected(IGameCommand Command, PlacementError Reason) : IDomainEvent;

public sealed record PlaceBuildingCommand(string DefId, Vec2 Position, double Rotation) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var error = c.World.CheckBuildingPlacement(DefId, Position, Rotation);
        if (error != PlacementError.None) { c.Reject(this, error); return; }
        var creative = c.World.Creative.Enabled;
        var b = c.World.AddBuilding(DefId, Position, Rotation, complete: creative);
        c.Events.Publish(new BuildingPlaced(b));
        if (creative) c.Events.Publish(new BuildingCompleted(b.Id)); // creative mode: free and finished at once
    }
}

public sealed record MoveBuildingCommand(BuildingId Id, Vec2 Position, double Rotation) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        // Only construction sites can be moved; finished buildings must be demolished and rebuilt.
        var error = c.World.CheckMove(Id, Position, Rotation);
        if (error != PlacementError.None) { c.Reject(this, error); return; }
        c.Events.Publish(new BuildingMoved(c.World.MoveBuilding(Id, Position, Rotation)));
    }
}

/// <summary>
/// Instant removal. A site returns all delivered materials; a finished building returns
/// part of its cost (population.json: demolishRefund). Goods inside a demolished storage are lost.
/// </summary>
public sealed record DemolishBuildingCommand(BuildingId Id) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!c.World.RemoveBuilding(Id)) { c.Reject(this, PlacementError.NotFound); return; }
        c.Events.Publish(new BuildingRemoved(Id));
    }
}

public sealed record PlaceRoadCommand(string DefId, Vec2 Start, Vec2 End) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var error = c.World.CheckRoadPlacement(DefId, Start, End);
        if (error != PlacementError.None) { c.Reject(this, error); return; }
        c.Events.Publish(new RoadPlaced(c.World.AddRoad(DefId, Start, End)));
    }
}

public sealed record DemolishRoadCommand(RoadId Id) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!c.World.RemoveRoad(Id)) { c.Reject(this, PlacementError.NotFound); return; }
        c.Events.Publish(new RoadRemoved(Id));
    }
}

// ----- Labour settings of a workplace (applied by the labour system on its next pass) -----

/// <summary>Raised after a player changed a building's labour settings.</summary>
public sealed record BuildingSettingsChanged(BuildingId Id) : IDomainEvent;

/// <summary>Sets how important a workplace is (1…5); workers fill higher priorities first.</summary>
public sealed record SetBuildingPriorityCommand(BuildingId Id, int Priority) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.Priority = Math.Clamp(Priority, BuildingState.MinPriority, BuildingState.MaxPriority);
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>
/// How a building is repaired (stage R9c). "Off" closes an open repair site: settlers drop the job
/// and the materials already delivered return to storage; the building wears on and may decay.
/// Any other priority lets ConditionSystem open a site when the building needs one.
/// </summary>
public sealed record SetRepairPriorityCommand(BuildingId Id, RepairPriority Priority) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state || !Enum.IsDefined(Priority)) { c.Reject(this, PlacementError.NotFound); return; }
        state.RepairPriority = Priority;
        if (Priority == RepairPriority.Off) c.World.CancelRepair(Id);
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>
/// Clears a ruin (stage R9d): builders work on it, then it is gone and a share of the building's cost
/// goes to storage. <paramref name="Clear"/> false stops the clearing (work done is lost).
/// In creative mode the ruin is cleared at once.
/// </summary>
public sealed record ClearRuinCommand(BuildingId Id, bool Clear = true) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetRuin(Id) is not { } ruin) { c.Reject(this, PlacementError.NotFound); return; }
        if (!Clear)
        {
            w.CancelClearing(Id);
            c.Events.Publish(new RuinSettingsChanged(Id));
            return;
        }
        w.StartClearing(Id);
        if (w.Creative.Enabled)
        {
            ruin.Clearing!.AddWork(ruin.Clearing.WorkRequired);
            w.CompleteClearing(Id);
            c.Events.Publish(new RuinCleared(Id));
            c.Events.Publish(new RuinRemoved(Id));
            return;
        }
        c.Events.Publish(new RuinSettingsChanged(Id));
    }
}

/// <summary>
/// Restores the building of a ruin (stage R9d): it becomes a construction site of the same building —
/// same id, place, rotation, level and look — that needs a share of its cost (condition.json).
/// In creative mode the building is finished at once.
/// </summary>
public sealed record RestoreRuinCommand(BuildingId Id) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetRuin(Id) is null) { c.Reject(this, PlacementError.NotFound); return; }
        var b = w.RestoreRuin(Id)!;
        c.Events.Publish(new RuinRestoring(Id));
        c.Events.Publish(new RuinRemoved(Id));
        c.Events.Publish(new BuildingPlaced(b));
        if (w.Creative.Enabled)
        {
            var site = w.GetState(Id)!.Site!;
            foreach (var (res, n) in site.Required) site.Deliver(res, n);
            site.AddWork(site.WorkRequired);
            w.CompleteConstruction(Id);
            c.Events.Publish(new BuildingCompleted(Id));
        }
    }
}

/// <summary>The player changed what happens to a ruin (clearing started or stopped).</summary>
public sealed record RuinSettingsChanged(BuildingId Id) : IDomainEvent;

/// <summary>Limits how many of the building's job slots are used (0…workers).</summary>
public sealed record SetWorkerLimitCommand(BuildingId Id, int Limit) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetBuilding(Id) is not { } b || c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.WorkerLimit = Math.Clamp(Limit, 0, c.World.WorkersOf(b.Id));
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>Marks bare ground between two corners to be forest (Ф5), or takes the mark off: woodcutters nearby plant trees there.</summary>
public sealed record MarkGroveCommand(Vec2 From, Vec2 To, bool On) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.MarkGrove(From, To, On) == 0) c.Reject(this, PlacementError.NotAvailable);
        else c.Events.Publish(new GroveChanged());
    }
}

/// <summary>Cells were marked to be forest, or not any more.</summary>
public sealed record GroveChanged : Settlement.Core.Events.IDomainEvent;

/// <summary>Whether woodcutters plant new trees where they felled the last ones (Ф4).</summary>
public sealed record SetReplantCommand(BuildingId Id, bool Replant) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetBuilding(Id) is not { } b || w.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        if (w.Defs.Building(b.DefId).Harvest is not { } harvest || w.Regrowth(harvest.Resource) is null) { c.Reject(this, PlacementError.NotAvailable); return; }
        state.Replant = Replant;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>Stops or resumes work in a building (its workers are released while paused).</summary>
public sealed record SetBuildingPausedCommand(BuildingId Id, bool Paused) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.Paused = Paused;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>
/// Workers stop when the settlement holds this much of the product (null = no limit).
/// <paramref name="Auto"/> gives a farm back its own reckoning (see <see cref="BuildingState.AutoLimit"/>).
/// </summary>
public sealed record SetStockLimitCommand(BuildingId Id, int? Limit, bool Auto = false) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.StockLimit = Limit is { } l ? Math.Max(0, l) : null;
        state.AutoLimit = Auto && c.World.GetBuilding(Id) is { } b && c.World.Defs.Building(b.DefId).AutoLimit;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

// ----- Stage 4: fields, research, upgrades, trade -----

/// <summary>Chooses the crop a field is sown with next time (the growing crop is not changed).</summary>
public sealed record SetFieldCropCommand(BuildingId Id, string CropId) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        if (state.Field is not { } field || !c.World.Defs.TryGetCrop(CropId, out _)) { c.Reject(this, PlacementError.NotAvailable); return; }
        field.Crop = CropId;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>Lets a field lie fallow: it is not sown and its soil recovers faster (stage С1). What grows on it is still reaped.</summary>
public sealed record SetFieldRestCommand(BuildingId Id, bool Rest) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        if (state.Field is not { } field) { c.Reject(this, PlacementError.NotAvailable); return; }
        field.Resting = Rest;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>Lets the workshops use up the grain kept for sowing, or keeps it again (stage С1).</summary>
public sealed record SetEatSeedCommand(bool Eat) : IGameCommand
{
    public void Execute(CommandContext c) => c.World.EatSeed = Eat;
}

/// <summary>Selects the technology schools work on (null = none). Progress of others is kept.</summary>
public sealed record SetResearchCommand(string? TechId) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (TechId is not null && !c.World.CanResearch(TechId))
        {
            c.Reject(this, c.World.Defs.TryGetTech(TechId, out _) ? PlacementError.Locked : PlacementError.UnknownDefinition);
            return;
        }
        c.World.SetResearch(TechId);
        c.Events.Publish(new ResearchChanged(TechId));
    }
}

public sealed record ResearchChanged(string? TechId) : IDomainEvent;

/// <summary>Starts an upgrade to the next level: builders deliver its cost and work on it; the building keeps working.</summary>
public sealed record UpgradeBuildingCommand(BuildingId Id) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var error = c.World.CheckUpgrade(Id);
        if (error != UpgradeError.None)
        {
            c.Reject(this, error switch
            {
                UpgradeError.NotFound => PlacementError.NotFound,
                UpgradeError.Locked => PlacementError.Locked,
                _ => PlacementError.NotAvailable,
            });
            return;
        }
        c.World.StartUpgrade(Id);
        if (c.World.Creative.Enabled && c.World.FinishUpgradeNow(Id))
            c.Events.Publish(new BuildingUpgraded(Id, c.World.GetState(Id)!.Level));
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}

/// <summary>
/// Trade order for a resource. Sell: caravans buy what is above <paramref name="Amount"/>.
/// Buy: caravans sell until storage holds <paramref name="Amount"/>. None: no trade.
/// </summary>
public sealed record SetTradeOrderCommand(string Resource, TradeMode Mode, int Amount) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!c.World.Defs.TryGetResource(Resource, out var def) || def.Price <= 0) { c.Reject(this, PlacementError.NotAvailable); return; }
        if (Mode == TradeMode.None) c.World.TradeOrders.Remove(Resource);
        else c.World.TradeOrders[Resource] = new TradeOrder(Mode, Math.Max(0, Amount));
        c.Events.Publish(new TradeOrdersChanged(Resource));
    }
}

public sealed record TradeOrdersChanged(string Resource) : IDomainEvent;

// ----- Stage 5: military and defence -----

/// <summary>
/// Makes a soldier of a unit type at a barracks: the nearest settler who is not a soldier (jobless
/// ones first, never the sick) takes the unit's equipment from storage and joins the barracks'
/// squad. Training is instant.
/// </summary>
public sealed record TrainSoldierCommand(BuildingId Barracks, string Unit) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetBuilding(Barracks) is not { } b) { c.Reject(this, PlacementError.NotFound); return; }
        if (w.Defs.Building(b.DefId).Barracks is not { } barracks || !w.IsComplete(Barracks) || !barracks.Units.Contains(Unit)
            || !w.Defs.TryGetUnit(Unit, out var unit))
        {
            c.Reject(this, PlacementError.NotAvailable);
            return;
        }
        if (!w.Research.IsDone(unit.RequiresTech)) { c.Reject(this, PlacementError.Locked); return; }
        if (unit.Equipment.Any(kv => w.Storages().Sum(x => x.Storage.Available(kv.Key)) < kv.Value))
        {
            c.Reject(this, PlacementError.NotEnoughResources);
            return;
        }
        var recruit = w.Settlers
            .Where(s => s is { IsSoldier: false, Disease: null, Wound: null, HasCargo: false, Embassy: null } && FamilyRules.CanLeave(w, s))
            .OrderBy(s => s.Workplace is null ? 0 : 1).ThenBy(s => s.Position.DistanceTo(b.Position)).ThenBy(s => s.Id.Value)
            .FirstOrDefault();
        if (recruit is null) { c.Reject(this, PlacementError.NoOneAvailable); return; }

        foreach (var (res, n) in unit.Equipment.OrderBy(kv => kv.Key, StringComparer.Ordinal)) w.TakeFromStorages(res, n, b.Position);
        var squad = w.SquadFor(Barracks);
        w.Enlist(recruit, Unit, squad);
        c.Events.Publish(new Military.SoldierTrained(recruit.Id, Unit, squad.Id));
    }
}

/// <summary>A soldier becomes a settler again; the equipment goes back to storage.</summary>
public sealed record DisbandSoldierCommand(Population.SettlerId Settler) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetSettler(Settler) is not { Soldier: not null } s) { c.Reject(this, PlacementError.NotFound); return; }
        w.Discharge(s);
        c.Events.Publish(new Military.SoldierDisbanded(s.Id));
    }
}

/// <summary>
/// "To arms!": every healthy settler who is not a soldier takes the levy unit's equipment (a spear)
/// from storage, as long as there is some, and joins a levy squad that gets orders like any other.
/// With <paramref name="Arm"/> false ("stand down") all levies lay the spears back in storage and
/// return to their work.
/// </summary>
public sealed record CallToArmsCommand(bool Arm) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        var levyUnit = w.Defs.Military.LevyUnit;
        if (levyUnit.Length == 0) { c.Reject(this, PlacementError.NotAvailable); return; }
        if (!Arm)
        {
            var levies = w.Settlers.Where(s => s.Soldier?.Unit == levyUnit).ToList();
            foreach (var s in levies) w.Discharge(s);
            c.Events.Publish(new Military.LevyChanged(0));
            return;
        }
        if (w.StoragesByDistance(w.Map.StartPosition).Select(x => x.Building).FirstOrDefault() is not { } home)
        {
            c.Reject(this, PlacementError.NotAvailable);
            return;
        }
        var unit = w.Defs.Unit(levyUnit);
        bool Equipped() => unit.Equipment.All(kv => w.Storages().Sum(x => x.Storage.Available(kv.Key)) >= kv.Value);
        if (!Equipped()) { c.Reject(this, PlacementError.NotEnoughResources); return; }
        var recruits = w.Settlers
            .Where(s => s is { IsSoldier: false, Disease: null, Wound: null, HasCargo: false, Embassy: null } && FamilyRules.CanLeave(w, s))
            .OrderBy(s => s.Id.Value)
            .ToList();
        if (recruits.Count == 0) { c.Reject(this, PlacementError.NoOneAvailable); return; }
        foreach (var s in recruits)
        {
            if (!Equipped()) break;
            foreach (var (res, n) in unit.Equipment.OrderBy(kv => kv.Key, StringComparer.Ordinal)) w.TakeFromStorages(res, n, s.Position);
            var squad = w.LevySquad(home.Id);
            w.Enlist(s, levyUnit, squad);
            c.Events.Publish(new Military.SoldierTrained(s.Id, levyUnit, squad.Id));
        }
        c.Events.Publish(new Military.LevyChanged(w.Settlers.Count(s => s.Soldier?.Unit == levyUnit)));
    }
}

/// <summary>An order for a squad (see <see cref="Military.OrderKind"/>).</summary>
public sealed record SquadOrderCommand(int Squad, Military.OrderKind Kind, Vec2 Point = default, int? Enemy = null, BuildingId? Building = null)
    : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.Squads.GetValueOrDefault(Squad) is not { } squad) { c.Reject(this, PlacementError.NotFound); return; }
        var point = Point;
        switch (Kind)
        {
            case Military.OrderKind.Attack when Enemy is not { } e || w.GetEnemy(e) is null:
            case Military.OrderKind.Garrison when Building is not { } t || w.GetBuilding(t) is not { } tower
                                                  || w.Defs.Building(tower.DefId).Defense is null:
                c.Reject(this, PlacementError.NotAvailable);
                return;
            case Military.OrderKind.Hold:
            {
                // Hold where the squad stands.
                var members = squad.Members.Select(w.GetSettler).OfType<Population.Settler>().ToList();
                if (members.Count > 0) point = new Vec2(members.Average(s => s.Position.X), members.Average(s => s.Position.Y));
                break;
            }
            case Military.OrderKind.Move or Military.OrderKind.Guard when !w.Map.InWorldBounds(Point) || !w.Nav.IsGround(Point):
                c.Reject(this, PlacementError.BlockedTerrain);
                return;
        }
        squad.Order = new Military.SquadOrder(Kind) { Point = point, Enemy = Enemy, Building = Building };
        c.Events.Publish(new Military.SquadOrdered(squad.Id, Kind));
    }
}

/// <summary>
/// Debug tool (the events panel, like <see cref="TriggerEventCommand"/>): destroys a building as if
/// by enemies, so it leaves a ruin (stage R9d). Cause "debug".
/// </summary>
public sealed record DebugWreckBuildingCommand(BuildingId Id) : IGameCommand
{
    public const string Cause = "debug";

    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.GetBuilding(Id) is not { } b) { c.Reject(this, PlacementError.NotFound); return; }
        var ruin = w.WreckBuilding(Id, Cause);
        c.Events.Publish(new Threats.BuildingDestroyed(Id, b.DefId, Cause));
        c.Events.Publish(new BuildingRemoved(Id));
        if (ruin is not null) c.Events.Publish(new RuinAppeared(Id));
    }
}

/// <summary>
/// Places wall segments (or a single gate) along a line, one per map cell. Cells where a segment
/// cannot stand are skipped; rejected only if none could be placed.
/// </summary>
/// <summary>
/// Debug/testing: starts an event from threats.json now, skipping chance, day, cooldown, season and
/// weather. It still needs something to act on (fields for hail, free beds for migrants…); if there
/// is nothing, it does not happen.
/// </summary>
public sealed record TriggerEventCommand(string EventId) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (!c.World.Defs.Threats.Events.Any(e => e.Id == EventId))
        {
            c.Reject(this, PlacementError.UnknownDefinition);
            return;
        }
        c.World.ForcedEvents.Add(EventId);
    }
}

public sealed record PlaceWallCommand(string DefId, Vec2 Start, Vec2 End) : IGameCommand
{
    /// <summary>Longest wall placed at once, in segments.</summary>
    public const int MaxSegments = 120;

    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (!w.Defs.TryGetBuilding(DefId, out var def) || !def.Wall) { c.Reject(this, PlacementError.NotAvailable); return; }
        if (!w.Research.IsDone(def.RequiresTech)) { c.Reject(this, PlacementError.Locked); return; }
        var placed = 0;
        PlacementError last = PlacementError.None;
        var cells = w.WallCells(Start, End).ToList();
        if (cells.Count > MaxSegments) { c.Reject(this, PlacementError.TooLong); return; }
        foreach (var p in cells)
        {
            var error = w.CheckBuildingPlacement(DefId, p, 0);
            if (error != PlacementError.None) { last = error; continue; }
            var b = w.AddBuilding(DefId, p, 0, complete: w.Creative.Enabled);
            c.Events.Publish(new BuildingPlaced(b));
            if (w.Creative.Enabled) c.Events.Publish(new BuildingCompleted(b.Id));
            placed++;
        }
        if (placed == 0) c.Reject(this, last == PlacementError.None ? PlacementError.TooShort : last);
    }
}
