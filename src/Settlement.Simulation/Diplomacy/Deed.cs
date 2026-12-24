namespace Settlement.Simulation.Diplomacy;

/// <summary>What a faction remembers the player for (factions stage Ф2).</summary>
public enum DeedKind
{
    Gift, Trade,
    TradeAgreement, Alliance, TreatyBroken,
    RequestDone, RequestRefused, RequestIgnored,
    SupportedUs, SupportedEnemy, AskedAid,
    WarByPlayer, WarByFaction, WarOnFriend, WarOnFoe, Peace,
    LoanRepaid, LoanOverdue, Protection, ProtectionEnded, ProtectedByFoe, TributePaid, TributeRefused, Felling, Planting, GuestHungry,
    Marriage, KinDied, RefugeesTaken, RefugeesRefused, Truce, ThievesCaught,
    FriendFell, FoeFell, FoughtTogether, LostTogether, Spared,
}

/// <summary>
/// One line of a faction's memory. Its weight fades day by day exactly as the attitude drifts back to the
/// faction's temper, so temper + weights explain the present attitude. Plain data: it is saved as is.
/// </summary>
public sealed class Deed
{
    public long Day { get; set; }
    public DeedKind Kind { get; set; }
    /// <summary>The goods given, or the other faction it was about.</summary>
    public string? Subject { get; set; }
    public int Amount { get; set; }
    /// <summary>How often it happened that day.</summary>
    public int Count { get; set; } = 1;
    /// <summary>By how much it changed the attitude, and how much of that is left.</summary>
    public double Change { get; set; }
    public double Weight { get; set; }
}

/// <summary>What the player last learnt of a faction at first hand (from its merchants).</summary>
public sealed class FactionNews
{
    public long Day { get; set; }
    public double Strength { get; set; }
    public double Wealth { get; set; }
    /// <summary>People of its towns, in the order of <see cref="Faction.Towns"/>.</summary>
    public List<double> Towns { get; set; } = [];
}
