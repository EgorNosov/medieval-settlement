using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.Population;

public readonly record struct SettlerId(int Value)
{
    public override string ToString() => $"S{Value}";
}

/// <summary>What a settler is doing right now (shown in the UI).</summary>
public enum SettlerActivity
{
    Idle,
    GoingHome,
    Resting,
    GoingToWork,
    Harvesting,
    CarryingToStorage,
    FetchingMaterials,
    DeliveringMaterials,
    Building,
    Waiting,
}

public enum StepKind { MoveTo, Harvest, PickUp, Store, Deliver, Build, Wait }

/// <summary>One step of a settler's plan. Plain data so plans can be saved later.</summary>
public sealed record TaskStep(StepKind Kind)
{
    public Vec2 Point { get; init; }
    public BuildingId? Building { get; init; }
    public string? Resource { get; init; }
    public int Amount { get; init; }
    public int CellX { get; init; }
    public int CellY { get; init; }
    public double Duration { get; init; }
    public SettlerActivity Activity { get; init; }
}

public enum ReservationKind { StorageOut, StorageIn, SiteDelivery, Deposit, SiteBuilder }

/// <summary>A claim a settler holds; released if the plan is abandoned.</summary>
public sealed record Reservation(ReservationKind Kind)
{
    public BuildingId? Building { get; init; }
    public string? Resource { get; init; }
    public int Amount { get; init; }
    public int CellX { get; init; }
    public int CellY { get; init; }
}

public sealed class Settler(SettlerId id, string name, string raceId, Vec2 position)
{
    public SettlerId Id { get; } = id;
    public string Name { get; } = name;
    public string RaceId { get; } = raceId;

    public Vec2 Position { get; set; } = position;
    /// <summary>Position at the start of the last tick; renderers interpolate between the two.</summary>
    public Vec2 PreviousPosition { get; set; } = position;

    public BuildingId? Home { get; set; }
    public BuildingId? Workplace { get; set; }

    public string? CargoResource { get; set; }
    public int CargoAmount { get; set; }
    public bool HasCargo => CargoAmount > 0 && CargoResource is not null;

    public List<TaskStep> Plan { get; } = [];
    public int StepIndex { get; set; }
    public TaskStep? CurrentStep => StepIndex < Plan.Count ? Plan[StepIndex] : null;

    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }

    /// <summary>Seconds left in the current timed step (work or wait).</summary>
    public double Timer { get; set; }
    public bool StepStarted { get; set; }

    public SettlerActivity Activity { get; set; } = SettlerActivity.Idle;
    public List<Reservation> Reservations { get; } = [];
}

public sealed record SettlerSpawned(Settler Settler) : IDomainEvent;
