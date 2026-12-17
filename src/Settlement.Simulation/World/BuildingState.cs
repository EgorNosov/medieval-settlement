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
    /// <summary>A recipe input is missing in every reachable storage.</summary>
    NoInputs,
    /// <summary>The settlement already holds the building's stock limit of its product.</summary>
    StockLimitReached,
    /// <summary>The building requires tools and there are none.</summary>
    NoTools,
    /// <summary>Stopped by the player.</summary>
    Paused,
}

/// <summary>Runtime state of a building, kept apart from its immutable placement record.</summary>
public sealed class BuildingState
{
    public const int MinPriority = 1;
    public const int MaxPriority = 5;
    public const int DefaultPriority = 3;

    /// <summary>Non-null while the building is under construction.</summary>
    public ConstructionSite? Site { get; set; }
    /// <summary>Non-null for finished storage buildings.</summary>
    public Stockpile? Storage { get; set; }
    /// <summary>Recipe inputs brought by workers (production buildings).</summary>
    public Stockpile? Input { get; set; }
    /// <summary>Products waiting to be carried to storage (production buildings).</summary>
    public Stockpile? Output { get; set; }
    public List<SettlerId> Workers { get; } = [];
    public List<SettlerId> Residents { get; } = [];
    public WorkStatus Status { get; set; }
    /// <summary>Settlers last found no way to its entrance (shown to the player).</summary>
    public bool Unreachable { get; set; }

    // ----- Player settings -----
    /// <summary>1 (lowest) … 5 (highest): workers go to higher priorities first.</summary>
    public int Priority { get; set; } = DefaultPriority;
    /// <summary>How many of the building's job slots may be filled.</summary>
    public int WorkerLimit { get; set; }
    public bool Paused { get; set; }
    /// <summary>Workers stop when the settlement holds this much of the product. Null = no limit.</summary>
    public int? StockLimit { get; set; }

    public bool IsComplete => Site is null;

    public Stockpile? Buffer(BufferKind kind) => kind switch
    {
        BufferKind.Storage => Storage,
        BufferKind.Input => Input,
        BufferKind.Output => Output,
        _ => null,
    };
}

public sealed record BuildingCompleted(BuildingId Id) : IDomainEvent;
