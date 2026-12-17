using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.Buildings;

public readonly record struct BuildingId(int Value)
{
    public override string ToString() => $"B{Value}";
}

/// <summary>
/// Where a building stands. Immutable: moving a site replaces the record.
/// Runtime state (construction, storage, workers) lives in World.BuildingState.
/// </summary>
public sealed record Building(BuildingId Id, string DefId, Vec2 Position, double Rotation, OrientedRect Footprint);

public sealed record BuildingPlaced(Building Building) : IDomainEvent;
public sealed record BuildingMoved(Building Building) : IDomainEvent;
public sealed record BuildingRemoved(BuildingId Id) : IDomainEvent;
