namespace Settlement.Core.Defs;

/// <summary>Independent factions and the rules of diplomacy (diplomacy.json, GDD §9).</summary>
public sealed record DiplomacySettings
{
    /// <summary>False: no factions at all (and no faction caravans, requests or wars).</summary>
    public bool Enabled { get; init; } = true;

    // ----- Attitude (to the player, -100..100) -----
    /// <summary>Daily pull of the attitude toward the faction's own base attitude (share of the gap).</summary>
    public double AttitudeDriftPerDay { get; init; } = 0.05;
    /// <summary>Coins of goods' value per attitude point gained by a gift.</summary>
    public double GiftValuePerPoint { get; init; } = 4;
    /// <summary>Most attitude a single gift may add.</summary>
    public double MaxGiftAttitude { get; init; } = 25;
    /// <summary>Attitude gained per finished caravan visit with this faction.</summary>
    public double TradeVisitAttitude { get; init; } = 2;
    /// <summary>Attitude needed for a trade agreement and for an alliance.</summary>
    public double TradeAgreementFrom { get; init; } = 20;
    public double AllianceFrom { get; init; } = 60;
    /// <summary>Attitude change when the player breaks a treaty.</summary>
    public double BreakTreatyAttitude { get; init; } = -30;
    /// <summary>An aggressive faction declares war when its attitude falls to this.</summary>
    public double WarBelow { get; init; } = -50;
    /// <summary>Attitude right after a war is declared (by anyone) and after peace is made.</summary>
    public double WarAttitude { get; init; } = -80;
    public double PeaceAttitude { get; init; } = -20;
    /// <summary>Attitude change of every other faction when the player declares war, times their relation to the victim (−1..1).</summary>
    public double WarDeclaredReaction { get; init; } = 20;

    // ----- Treaties -----
    /// <summary>A trade agreement lowers the merchants' markup by this share and makes their caravans come first.</summary>
    public double TradeAgreementDiscount { get; init; } = 0.2;
    /// <summary>Days between caravans of factions with a trade agreement (others come every trade.json intervalDays).</summary>
    public int TradeAgreementIntervalDays { get; init; } = 2;
    /// <summary>Asking an ally for aid: minimum attitude, cooldown, the attitude it costs, and what the ally sends.</summary>
    public double AidMinAttitude { get; init; } = 50;
    public int AidCooldownDays { get; init; } = 8;
    public double AidAttitudeCost { get; init; } = 10;
    public Dictionary<string, int> AidGoods { get; init; } = [];

    // ----- Outposts (stage 8) -----
    /// <summary>Side of a faction's square camp on its map edge, metres; nothing may be built on it.</summary>
    public double OutpostSize { get; init; } = 14;
    /// <summary>Distance of the camp's centre from the map edge, metres (at least half its size).</summary>
    public double OutpostInset { get; init; } = 12;

    // ----- Parties on the map (stage 8): envoys, armies, reinforcements -----
    /// <summary>An envoy hands over its message within this distance of the settlement's heart, metres.</summary>
    public double EnvoyArrivalRadius { get; init; } = 8;
    /// <summary>Parties of factions at war with each other fight when this close, metres.</summary>
    public double EngageRadius { get; init; } = 8;
    /// <summary>
    /// An army marching on a faction turns towards that faction's army when it is this close, metres
    /// (two armies on different roads would otherwise pass each other); 0 = never. Keeps armies from
    /// chasing each other across the whole map.
    /// </summary>
    public double ArmyInterceptRadius { get; init; } = 60;
    /// <summary>A faction at war with another sends an army this often (one at a time).</summary>
    public int ArmyEveryDays { get; init; } = 2;
    /// <summary>Share of the faction's strength that marches out; at most maxArmy warriors.</summary>
    public double ArmyShare { get; init; } = 0.6;
    public int MaxArmy { get; init; } = 8;
    /// <summary>Strength the enemy faction loses per warrior that reaches its camp.</summary>
    public double CampAttackPerWarrior { get; init; } = 3;
    /// <summary>A war between factions ends when one side's strength falls below this share of its peacetime strength.</summary>
    public double WarExhaustedBelow { get; init; } = 0.35;
    /// <summary>An ally at peace sends this share of its strength (at most maxReinforcement warriors) when the settlement is attacked.</summary>
    public double ReinforcementShare { get; init; } = 0.3;
    public int MaxReinforcement { get; init; } = 5;
    public int ReinforcementCooldownDays { get; init; } = 2;
    /// <summary>A party still on the map after this many days goes home (it got stuck).</summary>
    public int PartyMaxDays { get; init; } = 4;

    // ----- Migrants -----
    /// <summary>Factions at peace with at least this attitude send some of the newcomers, of their own race.</summary>
    public double MigrantAttitudeFrom { get; init; } = 30;
    /// <summary>Chance that a newcomer comes from such a faction rather than from the player's own people.</summary>
    public double ForeignMigrantChance { get; init; } = 0.4;

    // ----- Requests and offers from factions -----
    public double RequestChancePerDay { get; init; } = 0.2;
    public int RequestDays { get; init; } = 5;
    /// <summary>Units asked for, per 10 of the faction's population.</summary>
    public int RequestAmountPer10 { get; init; } = 6;
    public double RequestDoneAttitude { get; init; } = 15;
    public double RequestRefusedAttitude { get; init; } = -8;
    public double RequestExpiredAttitude { get; init; } = -12;
    /// <summary>Share of the goods' base price the faction pays for a fulfilled request.</summary>
    public double RequestPayShare { get; init; } = 0.5;
    public double OfferChancePerDay { get; init; } = 0.15;
    public int OfferDays { get; init; } = 4;
    /// <summary>Supporting a side in a conflict between factions: attitude of that side and of its enemy.</summary>
    public double SupportAttitude { get; init; } = 15;
    public double OpposeAttitude { get; init; } = -15;

    // ----- War with the player -----
    /// <summary>Days between the war bands a faction at war sends.</summary>
    public int WarRaidEveryDays { get; init; } = 6;
    /// <summary>First band comes this many days after the declaration.</summary>
    public int WarFirstRaidDays { get; init; } = 2;
    /// <summary>Enemy (threats.json) the war bands are made of.</summary>
    public string WarEnemy { get; init; } = "";
    /// <summary>One warrior in a band per this much of the faction's strength (at least one, at most maxWarBand).</summary>
    public double StrengthPerWarrior { get; init; } = 5;
    public int MaxWarBand { get; init; } = 12;
    /// <summary>Faction strength lost per warrior killed.</summary>
    public double StrengthPerKill { get; init; } = 4;
    /// <summary>Coins of tribute per point of the faction's strength to buy peace.</summary>
    public double PeaceTributePerStrength { get; init; } = 2;
    /// <summary>A faction at war offers peace itself after this many days, or once its strength falls below this share of its peacetime strength.</summary>
    public int PeaceOfferAfterDays { get; init; } = 18;
    public double PeaceOfferBelowStrength { get; init; } = 0.5;

    // ----- Life without the player -----
    public double GrowthPerDay { get; init; } = 0.01;
    /// <summary>Peacetime strength = population × militaryShare; strength recovers toward it by this share a day.</summary>
    public double StrengthRecoveryPerDay { get; init; } = 0.05;
    public double WealthPerPersonPerDay { get; init; } = 0.2;
    /// <summary>Relations between factions drift toward 0 by this share a day.</summary>
    public double RelationDriftPerDay { get; init; } = 0.03;
    /// <summary>Daily chance that the two factions on the worst terms go to war (only while their relation is below warBelow).</summary>
    public double FactionWarChancePerDay { get; init; } = 0.2;
    public int FactionWarMinDays { get; init; } = 6;
    public int FactionWarMaxDays { get; init; } = 14;
    /// <summary>Strength each side of a war between factions loses a day (share).</summary>
    public double FactionWarLossPerDay { get; init; } = 0.01;
    /// <summary>Daily random change of relations between factions (± this much).</summary>
    public double RelationNoisePerDay { get; init; } = 6;

    public List<FactionDef> Factions { get; init; } = [];
}

public sealed record FactionDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Name of the settlement shown on the map.</summary>
    public string Settlement { get; init; } = "";
    public string Description { get; init; } = "";
    public string Race { get; init; } = "";
    public string Color { get; init; } = "#ffffff";
    /// <summary>The attitude the faction drifts back to: its temper toward newcomers.</summary>
    public double BaseAttitude { get; init; }
    /// <summary>0..1: 0 never declares war on the player, 1 declares it as soon as the attitude allows.</summary>
    public double Aggression { get; init; }
    public int Population { get; init; }
    public double MilitaryShare { get; init; } = 0.2;
    public int Wealth { get; init; }
    /// <summary>Goods it asks for in requests and values twice as gifts.</summary>
    public List<string> Wants { get; init; } = [];
    /// <summary>Goods its caravans bring (resource → units); empty = the common list in trade.json.</summary>
    public Dictionary<string, int> Goods { get; init; } = [];
    /// <summary>Where its settlement lies: map edge "north", "east", "south" or "west".</summary>
    public string Side { get; init; } = "north";
    /// <summary>Starting relations with other factions (−100..100); missing = 0.</summary>
    public Dictionary<string, double> Relations { get; init; } = [];
}
