using Settlement.Core.Events;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Construction;
using Settlement.Simulation.Population;
using Settlement.Simulation.Resources;

namespace Settlement.Simulation.World;

public enum WorkStatus
{
    Ok,
    /// <summary>No unclaimed deposits of the right kind within the radius.</summary>
    NoDeposits,
    /// <summary>Workers cannot unload: every storage is full or unreachable.</summary>
    StorageFull,
}

/// <summary>Runtime state of a building, kept apart from its immutable placement record.</summary>
public sealed class BuildingState
{
    /// <summary>Non-null while the building is under construction.</summary>
    public ConstructionSite? Site { get; set; }
    /// <summary>Non-null for finished storage buildings.</summary>
    public Stockpile? Storage { get; set; }
    public List<SettlerId> Workers { get; } = [];
    public List<SettlerId> Residents { get; } = [];
    public WorkStatus Status { get; set; }
    /// <summary>Settlers last found no way to its entrance (shown to the player).</summary>
    public bool Unreachable { get; set; }

    public bool IsComplete => Site is null;
}

public sealed record BuildingCompleted(BuildingId Id) : IDomainEvent;
