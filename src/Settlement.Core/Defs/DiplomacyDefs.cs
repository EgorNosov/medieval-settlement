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

    // ----- What factions remember and what is known of them (factions stage Ф2) -----
    /// <summary>Deeds of the player a faction remembers, the newest.</summary>
    public int DeedsKept { get; init; } = 40;
    /// <summary>For so many days what a faction's merchants told is known exactly; after that there are only rumours.</summary>
    public int NewsDays { get; init; } = 10;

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

    /// <summary>The map of the wider world (factions stage Ф1).</summary>
    public WorldMapSettings World { get; init; } = new();

    /// <summary>The player's own people sent to factions (factions stage Ф3).</summary>
    public EmbassySettings Embassy { get; init; } = new();

    /// <summary>What each faction does besides (factions stage Ф4): fairs, loans, protection, orders, lessons, guests.</summary>
    public DealSettings Deals { get; init; } = new();
    public CampaignSettings Campaign { get; init; } = new();

    /// <summary>What people tell of the settlement (factions stage Ф8).</summary>
    public FameSettings Fame { get; init; } = new();

    // ----- Weighing strength before a war (factions stage Ф1) -----
    /// <summary>Two factions on at least these terms stand by each other: each counts part of the other's strength as its own.</summary>
    public double PactFrom { get; init; } = 40;
    /// <summary>Share of a friend's strength that counts when a war is weighed.</summary>
    public double PactShare { get; init; } = 0.5;
    /// <summary>Share of its strength a friend sends to the attacked side when a war breaks out.</summary>
    public double PactHelpShare { get; init; } = 0.3;
    /// <summary>How much worse a friend of the attacked side thinks of the attacker.</summary>
    public double PactAnger { get; init; } = -15;
    /// <summary>
    /// A faction starts a war only when its power is at least this many times the other side's: the first
    /// number for a wholly unaggressive one, the second for the most aggressive, in between by aggression.
    /// </summary>
    public double CautiousRatio { get; init; } = 1.3;
    public double BoldRatio { get; init; } = 0.8;
    /// <summary>At war with the player, a faction weaker than this share of the player's power asks for peace.</summary>
    public double FearRatio { get; init; } = 0.5;
    /// <summary>What an ordinary settler of the player counts for (a soldier counts as strengthPerWarrior).</summary>
    public double StrengthPerSettler { get; init; } = 0.5;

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
    /// <summary>Strength the enemy faction loses per warrior that reaches its town.</summary>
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

    // ----- Treasury (factions stage Ф1) -----
    /// <summary>Coins a day to keep one point of strength, and to raise a new one.</summary>
    public double UpkeepPerStrength { get; init; } = 0.4;
    public double CoinsPerStrength { get; init; } = 2;
    /// <summary>Share of the treasury the towns spend on themselves each day.</summary>
    public double SpendPerDay { get; init; } = 0.03;
    /// <summary>A treasury against the starting one makes the army and the caravans smaller or bigger, within these bounds.</summary>
    public double PoorFactor { get; init; } = 0.7;
    public double RichFactor { get; init; } = 1.3;
    /// <summary>Per warrior who reaches an enemy town: share of the treasury carried off, share of the town's people lost.</summary>
    public double PlunderPerWarrior { get; init; } = 0.02;
    public double TownLossPerWarrior { get; init; } = 0.01;
    /// <summary>Towns grow slower the nearer the faction is to this many times its starting people.</summary>
    public double MaxGrowthFactor { get; init; } = 3;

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

/// <summary>The player's embassies: who goes, what may befall them, what a good speaker is worth.</summary>
public sealed record EmbassySettings
{
    public int MaxPeople { get; init; } = 3;
    /// <summary>At least so many settlers stay at home.</summary>
    public int StayHome { get; init; } = 2;
    /// <summary>Most units of goods carried as a gift.</summary>
    public int MaxCargo { get; init; } = 50;
    /// <summary>Days in the capital; food is taken for the journey, the stay and the spare days.</summary>
    public double StayDays { get; init; } = 0.5;
    public double SpareDays { get; init; } = 0.5;
    /// <summary>Whoever has not reached the end of the road after so many days stays at home; how near counts as there, metres.</summary>
    public double GatherDays { get; init; } = 2;
    public double GatherRadius { get; init; } = 4;
    /// <summary>What each of an armed embassy carries.</summary>
    public string Weapon { get; init; } = "spears";
    /// <summary>Chances for each day on the road; an armed embassy is robbed only in this share of attacks.</summary>
    public double RobberyPerDay { get; init; } = 0.08;
    public double ArmedRobbery { get; init; } = 0.25;
    public double StormPerDay { get; init; } = 0.08;
    public double MeetingPerDay { get; init; } = 0.12;
    /// <summary>Robbers take this share of the cargo and this much health of one of the people.</summary>
    public double RobbedShare { get; init; } = 0.5;
    public double Wound { get; init; } = 0.35;
    /// <summary>Enemy (threats.json) named as the cause of death.</summary>
    public string RobberCause { get; init; } = "";
    public double StormDelay { get; init; } = 0.5;
    /// <summary>Tact 0..1 (gift of speech and mood): a gift's effect is multiplied by tactLow..tactHigh, the attitude needed for a treaty shifts by ±tactAttitude, a peace gets cheaper by up to haggle.</summary>
    public double TactLow { get; init; } = 0.7;
    public double TactHigh { get; init; } = 1.3;
    public double TactAttitude { get; init; } = 8;
    public double Haggle { get; init; } = 0.3;
    /// <summary>Every journey a settler came home from makes them a better speaker by this much, up to the cap.</summary>
    public double PracticePerJourney { get; init; } = 0.1;
    public double MaxPractice { get; init; } = 0.3;
    public int RansomPerPerson { get; init; } = 25;
    /// <summary>Needs of those who come home are at least this full.</summary>
    public double HomecomingNeeds { get; init; } = 0.6;
}

/// <summary>
/// What factions deal in (factions stage Ф4); which faction deals in what is in its <see cref="FactionDef.Deals"/>.
/// Everything starts with an embassy; attitudes are the least needed.
/// </summary>
public sealed record DealSettings
{
    // ----- Fair: goods are sold in the capital at the base price times fairPrice (wanted goods times fairWanted more) -----
    public double FairFrom { get; init; } = -10;
    public double FairPrice { get; init; } = 1.25;
    public double FairWanted { get; init; } = 1.2;
    public int FairEveryDays { get; init; } = 6;
    /// <summary>Units one person carries to the fair.</summary>
    public int FairCargo { get; init; } = 40;

    // ----- Loan -----
    public double LoanFrom { get; init; }
    public int LoanMax { get; init; } = 120;
    public double LoanInterest { get; init; } = 0.2;
    public int LoanDays { get; init; } = 12;
    public double LoanRepaidAttitude { get; init; } = 5;
    /// <summary>Every day past due the debt grows by this share and the attitude changes by this much.</summary>
    public double OverdueInterest { get; init; } = 0.03;
    public double OverdueAttitude { get; init; } = -2;
    /// <summary>So many days past due the lender's caravans stay away, then it hires a band, again and again until the debt is paid.</summary>
    public int NoCaravansAfter { get; init; } = 3;
    public int CollectorsAfter { get; init; } = 8;
    public int CollectorsEveryDays { get; init; } = 7;
    public string Collectors { get; init; } = "";
    public int CollectorsCount { get; init; } = 3;

    // ----- Protection and tribute -----
    public double ProtectionFrom { get; init; } = -30;
    public int ProtectionPay { get; init; } = 15;
    public int ProtectionEveryDays { get; init; } = 5;
    public double ProtectionUnpaidAttitude { get; init; } = -10;
    /// <summary>The protector's enemies (relations at most this) turn against the player by this much.</summary>
    public double ProtectorEnemyBelow { get; init; } = -30;
    public double ProtectorEnemyAttitude { get; init; } = -10;
    /// <summary>A faction that demands tribute does so below this attitude, from this day on, if it is the stronger side.</summary>
    public double TributeBelow { get; init; } = 10;
    public int TributeFromDay { get; init; } = 12;
    public int TributeEveryDays { get; init; } = 12;
    public double TributeChancePerDay { get; init; } = 0.2;
    public int TributeCoins { get; init; } = 15;
    public double TributePerSettler { get; init; } = 1;
    public double TributePaidAttitude { get; init; } = 8;
    public double TributeRefusedAttitude { get; init; } = -15;

    // ----- Orders: things made for coins -----
    public double OrderFrom { get; init; } = -10;
    public double OrderPrice { get; init; } = 1.1;
    public int OrderMax { get; init; } = 10;
    public double OrderDays { get; init; } = 2;

    // ----- Lessons: one of the people comes home a herbalist -----
    public double LearnFrom { get; init; } = 10;
    public int LearnPrice { get; init; } = 20;
    public double LearnDays { get; init; } = 3;
    /// <summary>With a herbalist in the settlement diseases pass this much faster and take this share of the health they usually do.</summary>
    public double HerbalistCure { get; init; } = 2;
    public double HerbalistHarm { get; init; } = 0.5;

    // ----- The forest folk count felled and planted forest cells over so many days -----
    public int ForestDays { get; init; } = 5;
    public int ForestTolerance { get; init; } = 8;
    public double FelledAttitude { get; init; } = -0.75;
    public double PlantedAttitude { get; init; } = 0.4;
    public double MaxForestAttitude { get; init; } = 10;

    // ----- Guests: a friendly faction sends one of its specialists now and then -----
    public double GuestFrom { get; init; } = 30;
    public double GuestChancePerDay { get; init; } = 0.15;
    public int GuestEveryDays { get; init; } = 15;
    public int GuestStayDays { get; init; } = 4;
    /// <summary>A guest nobody feeds leaves offended.</summary>
    public double GuestHungryAttitude { get; init; } = -5;
    /// <summary>Chance that a well-fed guest teaches one of the people its craft; otherwise it leaves a present.</summary>
    public double GuestTeaches { get; init; } = 0.5;
    /// <summary>Share of the specialist's advantage its pupil has at own work.</summary>
    public double CraftShare { get; init; } = 0.5;
    public double InviteFrom { get; init; } = 10;
    public int InvitePrice { get; init; } = 25;

    // ----- Marriage: a bride or a groom from the faction comes to live in the settlement -----
    public double MarriageFrom { get; init; } = 40;
    public int MarriagePrice { get; init; } = 40;
    /// <summary>By how much the faction's temper is warmer while its kin lives in the settlement.</summary>
    public double KinAttitude { get; init; } = 20;
    /// <summary>By how much a couple living under one roof is happier.</summary>
    public double CoupleMood { get; init; } = 0.08;

    // ----- The monastery: a healer in a time of sickness, refugees to take in -----
    public double HealerFrom { get; init; }
    public int HealerEveryDays { get; init; } = 8;
    public int RefugeesFromDay { get; init; } = 10;
    public int RefugeesEveryDays { get; init; } = 16;
    public double RefugeesChancePerDay { get; init; } = 0.1;
    public int RefugeesMin { get; init; } = 2;
    public int RefugeesMax { get; init; } = 4;
    /// <summary>Refugees come hungry and worn out.</summary>
    public double RefugeeNeeds { get; init; } = 0.4;
    public double RefugeeHealth { get; init; } = 0.7;
    public double RefugeesTakenAttitude { get; init; } = 15;
    public double RefugeesRefusedAttitude { get; init; } = -4;

    // ----- The horde: once a year it demands a share of the harvest, or comes for it -----
    public string HordeSeason { get; init; } = "";
    public string HordeResource { get; init; } = "";
    public int HordeWarnDays { get; init; } = 8;
    /// <summary>Days to answer the demand.</summary>
    public int HordeAnswerDays { get; init; } = 8;
    public int HordeMinPeople { get; init; } = 12;
    public int HordeBase { get; init; } = 10;
    public double HordePerSettler { get; init; } = 2;
    public string HordeEnemy { get; init; } = "";
    /// <summary>What the horde takes instead of the grain, and how much more it must be worth.</summary>
    public List<string> HordeAccepts { get; init; } = [];
    public double HordeSubstitute { get; init; } = 1.25;
    public int HordeBand { get; init; } = 3;
    /// <summary>One more rider per this many settlers.</summary>
    public int HordeBandPerSettlers { get; init; } = 8;

    // ----- The brotherhood: thefts and raids, until it is paid off or beaten -----
    public int TheftFromDay { get; init; } = 10;
    public int TheftMinPeople { get; init; } = 8;
    public int TheftEveryDays { get; init; } = 6;
    public double TheftChancePerDay { get; init; } = 0.3;
    /// <summary>Share of the fullest heap a thief takes, at most what it can carry (its loot).</summary>
    public double TheftShare { get; init; } = 0.1;
    /// <summary>Enemy (threats.json, behavior thief) who comes by night, and how many of them.</summary>
    public string Thief { get; init; } = "";
    public int Thieves { get; init; } = 1;
    /// <summary>They step out of the dark so many metres of the way from the stores (the map's edge is a whole night away).</summary>
    public double ThiefFrom { get; init; } = 70;
    /// <summary>Below this share of its peacetime strength the brotherhood licks its wounds: no thefts, no raids.</summary>
    public double BrigandsBeaten { get; init; } = 0.4;
    public double TruceFrom { get; init; } = -80;
    public int TrucePrice { get; init; } = 30;
    public int TruceDays { get; init; } = 24;
}

/// <summary>
/// The player's campaigns against the towns of a faction at war with them (factions stage Ф6). The fight is
/// reckoned, not played: strength against strength, with some luck, and told in a report.
/// </summary>
public sealed record CampaignSettings
{
    /// <summary>Days before the walls the player may choose, and the share of the defence each of them breaks.</summary>
    public int MaxSiegeDays { get; init; } = 4;
    public double SiegeWeakens { get; init; } = 0.12;
    /// <summary>The storm itself takes this part of a day.</summary>
    public double StormDays { get; init; } = 0.25;
    /// <summary>The garrison (a town's share of the army by its people; the whole army in the capital) counts for more behind walls.</summary>
    public double TownWalls { get; init; } = 1.2;
    public double CapitalWalls { get; init; } = 1.5;
    /// <summary>Strength of the townsfolk who take up arms beside the garrison, per inhabitant.</summary>
    public double TownMilitia { get; init; } = 0.3;
    /// <summary>A plundered town keeps watch: its defence is so much greater (a share) for so many days.</summary>
    public double TownWatch { get; init; } = 1;
    public int WatchDays { get; init; } = 48;
    /// <summary>Luck: the attackers' strength is multiplied by 1 ± this.</summary>
    public double Luck { get; init; } = 0.15;
    /// <summary>Share of the attackers hit: at an even victory (less the greater the odds, by their square) and at a defeat; half of them fall, half are wounded.</summary>
    public double WonLoss { get; init; } = 0.5;
    public double LostLoss { get; init; } = 0.8;
    public double Wound { get; init; } = 0.4;
    /// <summary>Share of the garrison lost with the town, and when the storm is beaten off.</summary>
    public double DefendersLost { get; init; } = 0.7;
    public double DefendersHurt { get; init; } = 0.3;
    /// <summary>Plunder: share of the town's part of the treasury and of the faction's goods; units of goods a man carries; people the town loses.</summary>
    public double PlunderShare { get; init; } = 0.6;
    public double PlunderGoods { get; init; } = 0.5;
    public int Carry { get; init; } = 25;
    public double TownLoss { get; init; } = 0.3;
    /// <summary>Tribute of a taken town at the beginning of every season: coins per person, for so many days, while the player keeps soldiers.</summary>
    public double TributePerPerson { get; init; } = 0.6;
    public int TributeDays { get; init; } = 48;
    /// <summary>An ally comes along against those it is on such terms with (or at war), with this share of its strength, if the odds are at least so good.</summary>
    public double AllyBelow { get; init; } = -20;
    public double AllyShare { get; init; } = 0.75;
    public double AllyDares { get; init; } = 0.6;
    public double AllyAnger { get; init; } = -15;
    /// <summary>What the ally thinks of the player after a common victory, and after a defeat.</summary>
    public double AllyPleased { get; init; } = 8;
    public double AllySorry { get; init; } = -6;
    /// <summary>When a capital falls: attitude of the others, times their relation to the fallen (−1..1), turned round.</summary>
    public double FallReaction { get; init; } = 30;
    public int ReportsKept { get; init; } = 10;
    /// <summary>Kinsmen of a fallen faction set out once, after so many days, to avenge it: this share of its people, at most so many.</summary>
    public int RevengeDays { get; init; } = 10;
    public double RevengeShare { get; init; } = 0.04;
    public int RevengeMax { get; init; } = 5;
    /// <summary>When soldiers come home from a victory the settlement feasts: everybody's mood, for so long.</summary>
    public double FeastMood { get; init; } = 0.1;
    public double FeastDays { get; init; } = 1;
}

/// <summary>The settlement's fame, −100..100: what its deeds add to it, and what it brings.</summary>
public sealed record FameSettings
{
    /// <summary>A tale fades evenly and is forgotten after so many days.</summary>
    public int Days { get; init; } = 96;
    public double TreatyBroken { get; init; } = -20;
    public double LoanOverdue { get; init; } = -10;
    public double LoanRepaid { get; init; } = 8;
    public double RefugeesTaken { get; init; } = 12;
    public double Plundered { get; init; } = -15;
    public double CapitalRazed { get; init; } = -30;
    public double TownSpared { get; init; } = 15;
    public double CapitalSpared { get; init; } = 30;
    /// <summary>Harm done to brigands is praised: this share of the blame, turned round.</summary>
    public double BrigandShare { get; init; } = 0.5;
    /// <summary>What a spared faction itself thinks of the player.</summary>
    public double SparedAttitude { get; init; } = 25;
    /// <summary>Attitude needed for treaties and deals is lowered by this share of the fame.</summary>
    public double TreatyShare { get; init; } = 0.2;
    /// <summary>For every point of ill fame merchants ask this much more, and the settlement seems this much stronger.</summary>
    public double PriceShare { get; init; } = 0.005;
    public double FearShare { get; init; } = 0.005;
    /// <summary>From this fame (good or ill) so many more or fewer newcomers come at once.</summary>
    public double ArrivalFrom { get; init; } = 20;
    public int ArrivalBonus { get; init; } = 1;
    /// <summary>With such ill fame a town pays tribute without a fight to an army so many times stronger than its defence.</summary>
    public double SurrenderFrom { get; init; } = 25;
    public double SurrenderRatio { get; init; } = 1.5;
    /// <summary>A wandering singer comes when there is a good tale nobody has sung yet: not before this day, so often at most, with this chance a day.</summary>
    public int BardFromDay { get; init; } = 12;
    public int BardEveryDays { get; init; } = 16;
    public double BardChancePerDay { get; init; } = 0.15;
    /// <summary>What he eats (worth of the food need); so many days after his song everybody knows the tale.</summary>
    public double BardMeal { get; init; } = 2;
    public int BardDays { get; init; } = 1;
    /// <summary>Monks who are given alms speak for the settlement: the worst tale loses this share of its weight, once.</summary>
    public int AtonePrice { get; init; } = 60;
    public double AtoneFrom { get; init; } = -10;
    public double AtoneShare { get; init; } = 0.5;
    /// <summary>What neighbours call the settlement, by the deed that weighs most, from this weight on.</summary>
    public double NicknameFrom { get; init; } = 10;
    public Dictionary<string, string> Nicknames { get; init; } = [];
}

/// <summary>What a guest of the faction is good at: while it stays, the whole settlement gains.</summary>
public sealed record SpecialistDef
{
    public string Name { get; init; } = "";
    /// <summary>What it does, for the player.</summary>
    public string Does { get; init; } = "";
    /// <summary>Work speed at buildings: by building id, else by category; "construction" for building sites.</summary>
    public Dictionary<string, double> Work { get; init; } = [];
    /// <summary>It knows herbs: the sick recover as with a herbalist (deals: herbalistCure, herbalistHarm).</summary>
    public bool Herbalist { get; init; }
    /// <summary>The soldiers' attack is multiplied by this.</summary>
    public double SoldierAttack { get; init; } = 1;
    /// <summary>How many of the sick it cures every day.</summary>
    public int Treats { get; init; }
    /// <summary>Keeps the thieves away and tells how all the factions stand.</summary>
    public bool Scout { get; init; }
    /// <summary>What it leaves as a present for a good stay.</summary>
    public Dictionary<string, int> Gift { get; init; } = [];
}

/// <summary>The map of the wider world; distances in leagues, the player's settlement in the middle.</summary>
public sealed record WorldMapSettings
{
    public double Width { get; init; } = 100;
    public double Height { get; init; } = 80;
    /// <summary>No town lies closer to the map's edge.</summary>
    public double Margin { get; init; } = 5;
    public double LeaguesPerDay { get; init; } = 14;
    /// <summary>How far capitals lie from the player: shares of the way to the map's edge.</summary>
    public double CapitalNear { get; init; } = 0.6;
    public double CapitalFar { get; init; } = 1;
    /// <summary>Towns lie this far from their capital at most, and this far from each other and from the player at least.</summary>
    public double TownRadius { get; init; } = 18;
    public double TownSpacing { get; init; } = 7;
    public double PlayerSpacing { get; init; } = 12;
    /// <summary>Share of a faction's people living in its capital.</summary>
    public double CapitalShare { get; init; } = 0.5;
    /// <summary>A road that runs this close to the player's settlement crosses the local map.</summary>
    public double PassDistance { get; init; } = 10;
}

public sealed record FactionDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Name of its capital.</summary>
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
    /// <summary>Names of its towns besides the capital (<see cref="Settlement"/>).</summary>
    public List<string> Towns { get; init; } = [];
    /// <summary>Starting relations with other factions (−100..100); missing = 0.</summary>
    public Dictionary<string, double> Relations { get; init; } = [];
    /// <summary>What an embassy can agree on with it besides gifts and treaties: ids of <see cref="DealKinds"/>.</summary>
    public List<string> Deals { get; init; } = [];
    /// <summary>What it makes to order.</summary>
    public List<string> Crafts { get; init; } = [];
    public bool DemandsTribute { get; init; }
    /// <summary>It minds felled forests and likes planted ones.</summary>
    public bool LovesForest { get; init; }
    /// <summary>It sends a healer when there is sickness, and asks to take refugees in.</summary>
    public bool Merciful { get; init; }
    /// <summary>Once a year it demands a share of the harvest; refused, it comes for it.</summary>
    public bool Horde { get; init; }
    /// <summary>It steals from the stores and stands behind the bandits' raids.</summary>
    public bool Brigands { get; init; }
    /// <summary>Whether it sends caravans and signs treaties.</summary>
    public bool Trades { get; init; } = true;
    public SpecialistDef? Specialist { get; init; }
}

public static class DealKinds
{
    public const string Fair = "fair", Loan = "loan", Protection = "protection", Order = "order", Learn = "learn",
        Marriage = "marriage", Truce = "truce", Atone = "atone";
    public static readonly IReadOnlyList<string> All = [Fair, Loan, Protection, Order, Learn, Marriage, Truce, Atone];
}
