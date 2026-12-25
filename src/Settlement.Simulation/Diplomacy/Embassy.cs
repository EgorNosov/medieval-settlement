using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.Diplomacy;

/// <summary>
/// What an embassy is sent for. With a gift or a treaty whatever it carries is given first; coins of the
/// others pay for what they ask. From Fair on these are deals of single factions (Ф4).
/// </summary>
public enum EmbassyPurpose { Gift, TradeAgreement, Alliance, Peace, Fair, Loan, Protection, Order, Learn, Marriage, Invite, Truce, Assault, Atone }

/// <summary>What the player wants of a town they take.</summary>
public enum CampaignAim { Plunder, Tribute, Spare }

/// <summary>Warriors of an ally who go along on a campaign.</summary>
public sealed class AllyForce
{
    public string Faction { get; set; } = "";
    public int Men { get; set; }
    public int Lost { get; set; }
}

public enum EmbassyPhase
{
    /// <summary>Its people walk to the edge of the local map.</summary>
    Gathering,
    Going,
    /// <summary>In the faction's capital, its errand done.</summary>
    Staying,
    Returning,
    /// <summary>Seized: a war broke out. Peace or a ransom sets them free.</summary>
    Held,
    /// <summary>Called back or set free: turns home from where it is.</summary>
    TurningBack,
}

/// <summary>
/// The player's own people on a journey to a faction's capital (factions stage Ф3). While they are on the
/// road they are not in <c>GameWorld.Settlers</c> but in <c>GameWorld.Away</c>. Plain data: it is saved as is.
/// </summary>
public sealed class Embassy
{
    public int Id { get; set; }
    public string Faction { get; set; } = "";
    public EmbassyPurpose Purpose { get; set; }
    /// <summary>Settler ids; the dead are taken off.</summary>
    public List<int> People { get; set; } = [];
    public string? Resource { get; set; }
    public int Amount { get; set; }
    /// <summary>What it is to bring: things made to order, or the coins of a loan.</summary>
    public string? Product { get; set; }
    public int Wanted { get; set; }
    /// <summary>Goods the fair did not take (of <see cref="Product"/>): they go home.</summary>
    public int Unsold { get; set; }
    /// <summary>Who learns the herbs (settler id).</summary>
    public int? Learner { get; set; }
    /// <summary>Who marries (settler id).</summary>
    public int? Betrothed { get; set; }
    /// <summary>Weapons taken along; they come back to the stores.</summary>
    public int Weapons { get; set; }
    public EmbassyPhase Phase { get; set; }
    /// <summary>Called off while still gathering.</summary>
    public bool Recalled { get; set; }
    /// <summary>Game days (with their fraction) when the present leg of the journey, or the stay, began and ends.</summary>
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>Whole days on the road each way.</summary>
    public int RoadDays { get; set; }
    /// <summary>The faction's capital on the world map.</summary>
    public Vec2 Place { get; set; }
    /// <summary>Days on the road already looked at for adventures.</summary>
    public int Rolls { get; set; }
    // ----- A campaign (Ф6): soldiers against a town; it "stays" while it besieges -----
    public string? Town { get; set; }
    public int SiegeDays { get; set; }
    public CampaignAim Aim { get; set; }
    public List<AllyForce> Allies { get; set; } = [];
    public SortedDictionary<string, int> Loot { get; set; } = new(StringComparer.Ordinal);
    /// <summary>They took the town: a feast awaits them at home.</summary>
    public bool Victory { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Campaign => Purpose == EmbassyPurpose.Assault;
    /// <summary>What they saw in the capital: the player learns it when they are home.</summary>
    public FactionNews? News { get; set; }
}

/// <summary>How a storm of a town went. Plain data: it is saved as is.</summary>
public sealed class BattleReport
{
    public long Day { get; set; }
    public string Faction { get; set; } = "";
    public string Town { get; set; } = "";
    public bool Won { get; set; }
    /// <summary>Strength of both sides, in points; the allies' part of the attackers' is told apart.</summary>
    public double Ours { get; set; }
    public double Allied { get; set; }
    public double Theirs { get; set; }
    public int Sent { get; set; }
    public List<string> Dead { get; set; } = [];
    public List<string> Wounded { get; set; } = [];
    public List<AllyForce> Allies { get; set; } = [];
    public SortedDictionary<string, int> Loot { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The town pays from now on; or the whole faction is no more.</summary>
    public bool Tribute { get; set; }
    public bool Fell { get; set; }
    /// <summary>The town opened its gates without a fight; or it was taken and nothing was taken from it (Ф8).</summary>
    public bool Surrendered { get; set; }
    public bool Spared { get; set; }
}

/// <summary>A storm of a town is over.</summary>
public sealed record TownStormed(string Faction, string Town, bool Won) : IDomainEvent;
/// <summary>The player took a faction's capital: it is no more.</summary>
public sealed record FactionFell(string Faction) : IDomainEvent;

/// <summary>A settler left the local map with an embassy (it is not dead).</summary>
public sealed record SettlerDeparted(SettlerId Id) : IDomainEvent;
