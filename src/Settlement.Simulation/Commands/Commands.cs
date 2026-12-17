using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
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
        c.Events.Publish(new BuildingPlaced(c.World.AddBuilding(DefId, Position, Rotation)));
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

/// <summary>Limits how many of the building's job slots are used (0…workers).</summary>
public sealed record SetWorkerLimitCommand(BuildingId Id, int Limit) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetBuilding(Id) is not { } b || c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.WorkerLimit = Math.Clamp(Limit, 0, c.World.Defs.Building(b.DefId).Workers);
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

/// <summary>Workers stop when the settlement holds this much of the product (null = no limit).</summary>
public sealed record SetStockLimitCommand(BuildingId Id, int? Limit) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.GetState(Id) is not { } state) { c.Reject(this, PlacementError.NotFound); return; }
        state.StockLimit = Limit is { } l ? Math.Max(0, l) : null;
        c.Events.Publish(new BuildingSettingsChanged(Id));
    }
}
