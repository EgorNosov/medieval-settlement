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
