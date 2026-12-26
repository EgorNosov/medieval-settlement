using Settlement.Core.Defs;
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
    FetchingInputs,
    Producing,
    CarryingOutputs,
    GettingSupplies,
    Eating,
    Visiting,
    Sowing,
    Reaping,
    Researching,
    Hiding,
    FetchingWater,
    Extinguishing,
    Treating,
    BeingTreated,
    Fighting,
    Marching,
    Garrisoned,
    Departing,
    Recovering,
    FetchingBody,
    CarryingBody,
    Burying,
    // Ideas after С2.
    Gathering,
    FetchingWounded,
    CarryingWounded,
    BeingCarried,
    AwaitingHelp,
    Remembering,
    // Families (С3).
    Celebrating,
    LyingIn,
    Nursed,
    Playing,
    Foraging,
    Learning,
    CarryingWater,
    Fading,
    SayingGoodbye,
}

public enum StepKind { MoveTo, Harvest, PickUp, Store, Deliver, Build, Wait, Produce, Consume, UseCargo, Visit, Equip, Sow, Reap, Research, Hide, FetchWater, Extinguish, Tend, Treat, Plant, LiftBody, Bury, Gather, LiftWounded, LayWounded, Remember, Celebrate, Play, BringWater, Learn, SayGoodbye }

/// <summary>Which stock of a building a step or reservation refers to.</summary>
public enum BufferKind { Storage, Input, Output }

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
    public BufferKind Buffer { get; init; }
    /// <summary>Need a Consume, UseCargo or Visit step satisfies.</summary>
    public string? Need { get; init; }
    public double Value { get; init; }
}

/// <summary>StorageOut/StorageIn apply to the stock named by <see cref="Reservation.Buffer"/>.</summary>
public enum ReservationKind { StorageOut, StorageIn, SiteDelivery, Deposit, SiteBuilder, FieldWork, Firefighting, Burial, Rescue }

/// <summary>A claim a settler holds; released if the plan is abandoned. Burial: a grave of the building for the body <c>Amount</c>. Rescue: the wounded settler <c>Amount</c>.</summary>
public sealed record Reservation(ReservationKind Kind)
{
    public BuildingId? Building { get; init; }
    public string? Resource { get; init; }
    public int Amount { get; init; }
    public int CellX { get; init; }
    public int CellY { get; init; }
    public BufferKind Buffer { get; init; }
}

public sealed class Settler(SettlerId id, string name, string raceId, Vec2 position)
{
    public SettlerId Id { get; } = id;
    public string Name { get; } = name;
    public string RaceId { get; } = raceId;
    /// <summary>Visual appearance type, independent of the name. Presentation only: no rule reads it.</summary>
    public Appearance Appearance { get; init; }
    public Sex Sex { get; init; }
    /// <summary>Game day of birth (С3), before the game began for those who came grown up. The age is <c>GameWorld.AgeOf</c>.</summary>
    public double Born { get; set; }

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

    /// <summary>Need values 0..1 in the order of <c>DefDatabase.Needs</c>.</summary>
    public double[] Needs { get; set; } = [];
    public double Health { get; set; } = 1;
    /// <summary>Weighted average of needs, 0..1 (updated by the needs system).</summary>
    public double Mood { get; set; } = 1;
    /// <summary>Work speed multiplier from mood (tools are applied on top).</summary>
    public double Efficiency { get; set; } = 1;
    /// <summary>Remaining work seconds of the equipped tool; 0 = no tool.</summary>
    public double ToolLife { get; set; }
    public bool HasTools => ToolLife > 0;

    // ----- Stage 5 -----
    /// <summary>Non-null for soldiers.</summary>
    public SoldierInfo? Soldier { get; set; }
    public bool IsSoldier => Soldier is not null;
    /// <summary>Disease id while sick.</summary>
    public string? Disease { get; set; }
    /// <summary>Days until the disease passes by itself.</summary>
    public double DiseaseLeft { get; set; }
    /// <summary>Cannot fall sick again before this day.</summary>
    public double ImmuneUntilDay { get; set; }
    /// <summary>Hidden in a building from enemies.</summary>
    public bool Hiding { get; set; }
    /// <summary>The embassy it belongs to: it goes to the edge of the map and leaves (Ф3).</summary>
    public int? Embassy { get; set; }
    /// <summary>Journeys with an embassy it came home from: practice makes a better speaker (Ф4).</summary>
    public int Journeys { get; set; }
    /// <summary>Learnt the herbs from the forest folk (Ф4).</summary>
    public bool Herbalist { get; set; }
    /// <summary>The faction whose specialist taught it the craft (Ф5): it works better at the places of that craft.</summary>
    public string? Craft { get; set; }
    /// <summary>Settler id of its wife or husband.</summary>
    public int? Spouse { get; set; }
    // ----- Wounds and mourning (realism stage С2) -----
    public Wound? Wound { get; set; }
    /// <summary>A deep wound left it lame for good: it walks slower.</summary>
    public bool Lame { get; set; }
    /// <summary>The enemy whose scar it bears (told only; no rule reads it).</summary>
    public string? Scar { get; set; }
    /// <summary>Days of mourning left.</summary>
    public double Grief { get; set; }
    /// <summary>Settler id of the one it mourns.</summary>
    public int? GriefFor { get; set; }
    /// <summary>The neighbour in whose arms it is.</summary>
    public SettlerId? Carrier { get; set; }
    /// <summary>The game day it was at the graves on the last day of memory.</summary>
    public long? MemorialDay { get; set; }
    /// <summary>What hurt the settler last (cause of death if health reaches 0).</summary>
    public string? HarmCause { get; set; }
    // ----- Families (С3) -----
    /// <summary>Settler ids of its parents, if it was born here; they may be dead.</summary>
    public int? Mother { get; set; }
    public int? Father { get; set; }
    /// <summary>Settler id of the one it is promised to.</summary>
    public int? Betrothed { get; set; }
    public long WeddingDay { get; set; }
    /// <summary>Game days (with the fraction) at which she gives birth; null = expects nobody.</summary>
    public double? DueAt { get; set; }
    /// <summary>Settler id of the father of the child she expects.</summary>
    public int? ExpectsFrom { get; set; }
    public double? LastBirthAt { get; set; }
    /// <summary>In bed after giving birth until then (game days).</summary>
    public double LyingInUntil { get; set; }
    /// <summary>A baby: at home or in its carer's arms, it does nothing by itself.</summary>
    public bool Nursed { get; set; }
    /// <summary>Whom it was named after.</summary>
    public string? Namesake { get; set; }
    /// <summary>Settler id of the one who took the orphan in.</summary>
    public int? Guardian { get; set; }
    /// <summary>A child's next small chore: not before this time (game days).</summary>
    public double NextChoreAt { get; set; }
    // ----- Trades and lines (С3, П4) -----
    /// <summary>Game days of work done, by trade.</summary>
    public SortedDictionary<string, double> Skills { get; init; } = new(StringComparer.Ordinal);
    /// <summary>What it is remembered for, and how many times.</summary>
    public SortedDictionary<string, int> Deeds { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Goods the family's secret has added that do not make a whole piece yet.</summary>
    public double SecretWork { get; set; }
    /// <summary>Settler id of the master who teaches it, or taught it as a child.</summary>
    public int? Teacher { get; set; }
    /// <summary>The next lesson: not before this time (game days).</summary>
    public double NextLessonAt { get; set; }
    /// <summary>Settler id the line it belongs to begins with; null = its own.</summary>
    public int? Clan { get; set; }
    // ----- Old age and nicknames (С3, П5) -----
    /// <summary>Game days (with the fraction) at which it dies of old age; null = its time has not come.</summary>
    public double? FadesUntil { get; set; }
    /// <summary>Settler ids of those who came to say goodbye in its last days.</summary>
    public List<int> Farewells { get; init; } = [];
    public Heirloom? Heirloom { get; set; }
    public Nickname? Nickname { get; set; }
    /// <summary>What its mood has been like for long, 0..1.</summary>
    public double Temper { get; set; } = 0.65;
    /// <summary>The last day it was a guest at a wedding.</summary>
    public long? CelebratedDay { get; set; }
    /// <summary>Enemies cannot reach the settler (hiding, in the cradle or inside a tower).</summary>
    public bool Sheltered => Hiding || Nursed || Soldier?.GarrisonedIn is not null;
}

/// <param name="Age">Years it lived, if known.</param>
public sealed record SettlerDied(SettlerId Id, string Name, string Cause, Vec2 Position, int? Age = null, Sex? Sex = null) : IDomainEvent;
public sealed record CouplePromised(SettlerId Bride, SettlerId Groom) : IDomainEvent;
public sealed record WeddingHeld(SettlerId Bride, SettlerId Groom, bool Feast, Vec2 Place) : IDomainEvent;
public sealed record ChildExpected(SettlerId Mother) : IDomainEvent;
public sealed record ChildBorn(SettlerId Child, SettlerId? Mother) : IDomainEvent;
/// <summary>An orphan found a new home.</summary>
public sealed record OrphanTakenIn(SettlerId Child, SettlerId Guardian) : IDomainEvent;
/// <summary>The parents of a newly wed gave it something from the stores.</summary>
public sealed record BlessingGiven(SettlerId Id, string Resource) : IDomainEvent;
/// <summary>The child did not live.</summary>
public sealed record ChildLost(SettlerId Mother) : IDomainEvent;
public sealed record SettlerArrived(Settler Settler) : IDomainEvent;

public sealed record SettlerSpawned(Settler Settler) : IDomainEvent;
