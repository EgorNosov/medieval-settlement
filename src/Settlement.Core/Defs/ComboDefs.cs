namespace Settlement.Core.Defs;

/// <summary>What a building combination gives (combos.json).</summary>
public enum ComboBonusKind
{
    /// <summary>Workers of the building work faster: + share of their speed (production, harvest, research, fields).</summary>
    WorkSpeed,
    /// <summary>Workers of the building carry more per trip: + units (logistics).</summary>
    Carry,
    /// <summary>Residents of the house are happier: + mood (attractiveness, immigration, work efficiency).</summary>
    Mood,
}

/// <summary>Which building of the pair gets a bonus.</summary>
public enum ComboTarget { A, B, Both }

public sealed record ComboBonusDef
{
    public ComboBonusKind Kind { get; init; }
    public ComboTarget Target { get; init; } = ComboTarget.Both;
    public double Amount { get; init; }
}

/// <summary>
/// A building combination: two building types standing close give their own bonuses. Active when
/// both buildings are finished, not burning and at least <see cref="MinHpShare"/> whole, and the
/// gap between their footprints is at most <see cref="Within"/> metres.
/// </summary>
public sealed record ComboDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string A { get; init; } = "";
    public string B { get; init; } = "";
    /// <summary>Largest gap between the two footprints, metres (0 = touching).</summary>
    public double Within { get; init; } = 6;
    /// <summary>How many partners one building of type A (B) may pair with in this combination.</summary>
    public int MaxPerA { get; init; } = 1;
    public int MaxPerB { get; init; } = 1;
    /// <summary>Both buildings need at least this share of their hit points.</summary>
    public double MinHpShare { get; init; } = 0.6;
    public List<ComboBonusDef> Bonuses { get; init; } = [];
}

/// <summary>Building combinations (combos.json, redesign stage R5).</summary>
public sealed record CombosSettings
{
    public bool Enabled { get; init; } = true;
    public List<ComboDef> Combos { get; init; } = [];
    /// <summary>
    /// Caps on the sum of every combination's bonus on one building: however many partners stand
    /// around, a building never gains more than this.
    /// </summary>
    public double MaxWorkSpeed { get; init; } = 0.25;
    public int MaxCarry { get; init; } = 3;
    public double MaxMood { get; init; } = 0.08;
}
