using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.Military;

/// <summary>What a squad was told to do.</summary>
public enum OrderKind
{
    /// <summary>No order: soldiers live like settlers and defend themselves and their surroundings.</summary>
    None,
    /// <summary>Walk to a point without stopping to fight, then guard it.</summary>
    Move,
    /// <summary>Stay at a point and fight enemies that come near it.</summary>
    Guard,
    /// <summary>Chase and fight one enemy.</summary>
    Attack,
    /// <summary>Stand still; hit only enemies within weapon range.</summary>
    Hold,
    /// <summary>Go back to the barracks without fighting.</summary>
    Retreat,
    /// <summary>Go into a tower and shoot from it.</summary>
    Garrison,
}

public sealed record SquadOrder(OrderKind Kind)
{
    public Vec2 Point { get; init; }
    public int? Enemy { get; init; }
    public BuildingId? Building { get; init; }
    public static readonly SquadOrder None = new(OrderKind.None);
}

/// <summary>A group of soldiers that receives orders together.</summary>
public sealed class Squad(int id, string name, BuildingId home)
{
    public int Id { get; } = id;
    public string Name { get; } = name;
    /// <summary>Barracks the squad belongs to (retreat target).</summary>
    public BuildingId Home { get; set; } = home;
    public List<SettlerId> Members { get; } = [];
    public SquadOrder Order { get; set; } = SquadOrder.None;
    /// <summary>Settlers called to arms (disbanded together by the "stand down" command).</summary>
    public bool Levy { get; init; }
}

public enum RaidPhase { Attacking, Leaving }

/// <summary>Enemies that came together (one event).</summary>
public sealed class Raid(int id, string eventId, string enemy, Vec2 exit, double startSeconds)
{
    public int Id { get; } = id;
    public string EventId { get; } = eventId;
    public string Enemy { get; } = enemy;
    /// <summary>Where they came from and where they run to.</summary>
    public Vec2 Exit { get; set; } = exit;
    public double StartSeconds { get; internal set; } = startSeconds;
    public List<int> Members { get; } = [];
    public RaidPhase Phase { get; set; } = RaidPhase.Attacking;
    public int Killed { get; set; }
    public int InitialCount { get; set; }
    /// <summary>Goods carried away by raiders who escaped.</summary>
    public SortedDictionary<string, int> Stolen { get; } = new(StringComparer.Ordinal);
    /// <summary>The faction that sent this war band (null for bandits, beasts and monsters).</summary>
    public string? Faction { get; set; }
}

public sealed class Enemy(int id, string defId, int raid, Vec2 position, double hp)
{
    public int Id { get; } = id;
    public string DefId { get; } = defId;
    public int Raid { get; } = raid;
    public Vec2 Position { get; set; } = position;
    public Vec2 PreviousPosition { get; set; } = position;
    public double Hp { get; set; } = hp;
    public double Cooldown { get; set; }
    public List<Vec2>? Path { get; set; }
    public int PathIndex { get; set; }
    public Vec2 PathGoal { get; set; }
    public double RepathTimer { get; set; }
    public bool Leaving { get; set; }
    /// <summary>Seconds spent at a storage filling the sack.</summary>
    public double Stealing { get; set; }
    public string? LootResource { get; set; }
    public int LootAmount { get; set; }
    /// <summary>What it attacks now (for the renderer and tests).</summary>
    public SettlerId? TargetSettler { get; set; }
    public BuildingId? TargetBuilding { get; set; }
}

/// <summary>Damage rules shared by soldiers, towers and enemies.</summary>
public static class Combat
{
    /// <summary>Damage of one hit: attack minus armour (at least <paramref name="minDamage"/>), times the target's cover.</summary>
    public static double Damage(double attack, double defense, double cover, double minDamage) =>
        Math.Max(minDamage, attack - defense) * cover;
}

public sealed record SoldierTrained(SettlerId Settler, string Unit, int Squad) : IDomainEvent;
public sealed record SoldierDisbanded(SettlerId Settler) : IDomainEvent;
/// <summary>Settlers took up spears (<paramref name="Count"/> &gt; 0) or laid them down (0).</summary>
public sealed record LevyChanged(int Count) : IDomainEvent;
public sealed record SquadOrdered(int Squad, OrderKind Kind) : IDomainEvent;
public sealed record RaidArrived(int Raid, string EventId, string Enemy, int Count) : IDomainEvent;
/// <summary>The last enemy of a raid died or left the map.</summary>
public sealed record RaidEnded(int Raid, int Killed, int Escaped, IReadOnlyDictionary<string, int> Stolen) : IDomainEvent;
public sealed record EnemyKilled(int Enemy, string DefId) : IDomainEvent;
public sealed record EnemyRemoved(int Enemy) : IDomainEvent;
public sealed record EnemySpawned(Enemy Enemy) : IDomainEvent;
