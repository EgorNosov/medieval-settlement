namespace Settlement.Core.Defs;

// Plain data loaded from data/defs/*.json. Only fields that are actually used by the
// implemented stages are defined; later stages extend these records.

public sealed record TerrainDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Hex colour "#RRGGBB" used by the placeholder renderer.</summary>
    public string Color { get; init; } = "#000000";
    public bool Buildable { get; init; }
    public bool Water { get; init; }
    public bool Walkable { get; init; } = true;
    /// <summary>Walking cost multiplier (1 = plain ground; higher is slower).</summary>
    public double MoveCost { get; init; } = 1;
    /// <summary>How well crops grow on this terrain (0 = not at all, 1 = best).</summary>
    public double Fertility { get; init; }
    /// <summary>Damage taken by someone standing here is multiplied by this (forest gives cover).</summary>
    public double Cover { get; init; } = 1;
    /// <summary>Still water: thick ice on it can be walked on (stage R10c, climate.json "ground").</summary>
    public bool Freezes { get; init; }
}

public sealed record ResourceCategoryDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

public sealed record ResourceDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Color { get; init; } = "#ffffff";
    /// <summary>How much one unit restores of each need when consumed (e.g. food: 0.5).</summary>
    public Dictionary<string, double> Needs { get; init; } = new();
    /// <summary>Base trade value in the currency resource (0 = merchants do not trade it).</summary>
    public double Price { get; init; }
    /// <summary>Days a home's hearth burns after one unit is used there (fuel; 0 = not burnt).</summary>
    public double BurnDays { get; init; }
    /// <summary>Share of the stock that goes bad per day in an ordinary storehouse (stage С1; 0 = it keeps).</summary>
    public double SpoilPerDay { get; init; }
}

/// <summary>How the settlement keeps goods that spoil (resources.json, stage С1).</summary>
public sealed record StoringSettings
{
    /// <summary>Goods losing at least this share per day are kept in cellars first and eaten first.</summary>
    public double QuickSpoil { get; init; } = 0.03;
    /// <summary>The loss of a day is told when it is at least this share of what the people eat a day.</summary>
    public double TellShare { get; init; } = 0.15;
}

/// <summary>How fields tire and recover (crops.json, stage С1).</summary>
public sealed record SoilSettings
{
    /// <summary>The least strength of worn out soil (share of the full harvest).</summary>
    public double Floor { get; init; } = 0.4;
    /// <summary>Exhaustion after a crop other than the one before it.</summary>
    public double OtherCropFactor { get; init; } = 0.5;
    /// <summary>Strength regained per day without a crop.</summary>
    public double RecoverPerDay { get; init; }
    /// <summary>How much faster a field recovers that the player lets rest.</summary>
    public double RestFactor { get; init; } = 2;
    /// <summary>Harvest of a field sown without seed, with what is gathered from wild ears (share of the full one).</summary>
    public double WildSowing { get; init; } = 0.4;
    /// <summary>Seed for so many fields is kept in a farming settlement before its first harvest, however few it has yet.</summary>
    public int FirstFields { get; init; } = 8;
    /// <summary>Strength below which the interface warns.</summary>
    public double TiredBelow { get; init; } = 0.7;
}

public sealed record BuildingCategoryDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

public sealed record HarvestDef
{
    public string Resource { get; init; } = "";
    /// <summary>Workers look for deposits within this distance of the building (metres).</summary>
    public double Radius { get; init; }
    /// <summary>Game seconds of work per trip.</summary>
    public double WorkTime { get; init; }
    public int AmountPerTrip { get; init; }
}

public sealed record BuildingDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    /// <summary>Footprint size along local X, metres.</summary>
    public double Width { get; init; }
    /// <summary>Footprint size along local Y, metres. The entrance is on the +Y side.</summary>
    public double Depth { get; init; }
    public string Color { get; init; } = "#888888";
    /// <summary>Short text drawn on the placeholder shape.</summary>
    public string Label { get; init; } = "";
    /// <summary>Materials that must be delivered to the site before construction work starts.</summary>
    public Dictionary<string, int> Cost { get; init; } = new();
    /// <summary>Builder-seconds of work after all materials are delivered.</summary>
    public double BuildWork { get; init; }
    public int Workers { get; init; }
    public int StorageCapacity { get; init; }
    /// <summary>The store takes food only (stage С1).</summary>
    public bool FoodOnly { get; init; }
    /// <summary>How fast food goes bad in it (1 = as in a storehouse, less = slower).</summary>
    public double SpoilFactor { get; init; } = 1;
    public int Beds { get; init; }
    public HarvestDef? Harvest { get; init; }
    /// <summary>Workers cannot work here without tools (otherwise tools only speed them up).</summary>
    public bool ToolsRequired { get; init; }
    /// <summary>Default cap on the settlement stock of what this building makes; workers stop at it. Null = none.</summary>
    public int? StockLimit { get; init; }
    /// <summary>
    /// Farms: food crops are limited by what the settlement needs until next year's harvest instead
    /// of <see cref="StockLimit"/>, until the player sets a limit.
    /// </summary>
    public bool AutoLimit { get; init; }
    /// <summary>
    /// Workshops with <see cref="AutoLimit"/>: they make food for so many days of the people's need
    /// (stage С1), so that it does not go bad waiting.
    /// </summary>
    public double AutoDays { get; init; }
    /// <summary>Needs restored by visiting the building (need id → amount per visit).</summary>
    public Dictionary<string, double> Services { get; init; } = new();
    /// <summary>Game seconds one visit takes.</summary>
    public double ServiceTime { get; init; }
    /// <summary>A need satisfied for everyone whose home is within <see cref="CoverageRadius"/>.</summary>
    public string? CoverageNeed { get; init; }
    public double CoverageRadius { get; init; }
    /// <summary>Settlers walk across it (fields); it does not block paths.</summary>
    public bool Walkable { get; init; }
    /// <summary>A crop field: farmers of a nearby farm sow and harvest it.</summary>
    public bool Field { get; init; }
    /// <summary>A farm: its workers tend fields within this radius (metres).</summary>
    public FarmingDef? Farming { get; init; }
    /// <summary>Workers produce research points for the selected technology.</summary>
    public ResearchDef? Research { get; init; }
    /// <summary>Caravans come here to trade.</summary>
    public bool TradePost { get; init; }
    /// <summary>Cannot be built before this technology is researched.</summary>
    public string? RequiresTech { get; init; }
    /// <summary>Upgrades: level 2, 3… (level 1 is the building itself).</summary>
    public List<LevelDef> Levels { get; init; } = [];
    /// <summary>Hit points: enemies and fire destroy the building at 0.</summary>
    public double Hp { get; init; } = 150;
    /// <summary>Can catch fire.</summary>
    public bool Flammable { get; init; } = true;
    /// <summary>Firefighters fetch water here.</summary>
    public bool WaterSource { get; init; }
    /// <summary>A wall segment: placed along a line, blocks everyone; enemies break through it.</summary>
    public bool Wall { get; init; }
    /// <summary>Settlers walk through, enemies cannot.</summary>
    public bool Gate { get; init; }
    /// <summary>A tower that shoots enemies while soldiers garrison it.</summary>
    public DefenseDef? Defense { get; init; }
    /// <summary>Trains soldiers of these units.</summary>
    public BarracksDef? Barracks { get; init; }
    /// <summary>Sick settlers are treated here while a worker is present.</summary>
    public HealingDef? Healing { get; init; }
    /// <summary>A cemetery: how many graves it has room for.</summary>
    public int Graves { get; init; }
    /// <summary>A bell that warns of enemies.</summary>
    public AlarmDef? Alarm { get; init; }
    /// <summary>
    /// Days a finished building takes to wear out completely (stage R9); null = condition.json's
    /// <see cref="ConditionSettings.WearDays"/>, 0 = it never wears (fields).
    /// </summary>
    public double? WearDays { get; init; }
    /// <summary>How much storms harm the building (stage R10c): 1 = normal, 0 = not at all.</summary>
    public double StormFactor { get; init; } = 1;
}

public sealed record FarmingDef
{
    public double Radius { get; init; }
}

public sealed record ResearchDef
{
    public double PointsPerCycle { get; init; }
    public double WorkTime { get; init; }
}

/// <summary>An upgrade level. Null values keep the previous level's value.</summary>
public sealed record LevelDef
{
    public Dictionary<string, int> Cost { get; init; } = new();
    public double BuildWork { get; init; }
    public string? RequiresTech { get; init; }
    public int? Workers { get; init; }
    public int? Beds { get; init; }
    public int? StorageCapacity { get; init; }
    /// <summary>Work speed multiplier of this level (1 = level 1).</summary>
    public double WorkSpeed { get; init; } = 1;
}

public sealed record RoadDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double Width { get; init; }
    public double MinLength { get; init; }
    public double MaxLength { get; init; }
    public string Color { get; init; } = "#8b6b45";
    /// <summary>Walking speed multiplier on the road.</summary>
    public double SpeedMultiplier { get; init; } = 1;
}

public sealed record RaceDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Color { get; init; } = "#e8c39e";
    public double SpeedMultiplier { get; init; } = 1;
    /// <summary>
    /// Work speed multipliers. Keys: a building id (most specific), a building category, or
    /// <c>construction</c> for building sites. Missing = 1.
    /// </summary>
    public Dictionary<string, double> WorkSpeed { get; init; } = [];
    /// <summary>How fast needs run down (need id → multiplier, missing = 1).</summary>
    public Dictionary<string, double> NeedRates { get; init; } = [];
    /// <summary>Hit points and attack of the race's people, civilians and soldiers alike.</summary>
    public double HpMultiplier { get; init; } = 1;
    public double AttackMultiplier { get; init; } = 1;
    /// <summary>Given names by sex; see <see cref="NamesOf"/>.</summary>
    public List<string> MaleNames { get; init; } = [];
    public List<string> FemaleNames { get; init; } = [];
    public IReadOnlyList<string> NamesOf(Sex sex) => sex == Sex.Male ? MaleNames : FemaleNames;
    /// <summary>
    /// How often each visual appearance type occurs among newborn settlers (key: masculine,
    /// feminine or neutral; missing = <see cref="AppearanceTypes.DefaultWeight"/>). Purely visual:
    /// no game rule reads it.
    /// </summary>
    public Dictionary<string, double> Appearances { get; init; } = [];
}

/// <summary>Sex of a person (С3): rules (names, couples, births) read this, never the looks.</summary>
public enum Sex { Male, Female }

/// <summary>
/// What a person is born with, rolled as a pure hash of the world and the person: it draws nothing from the
/// simulation's random streams, and an old save without the field gets the same value on every load.
/// </summary>
public static class BirthRoll
{
    /// <summary>0..1 for one trait (<paramref name="salt"/>) of settler <paramref name="settlerId"/>.</summary>
    public static double Unit(ulong worldSeed, int settlerId, ulong salt)
    {
        var z = worldSeed ^ salt ^ ((ulong)(uint)settlerId * 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>The sex that goes with an appearance; people of neutral looks are of either.</summary>
    public static Sex SexFor(Appearance appearance, ulong worldSeed, int settlerId) => appearance switch
    {
        Appearance.Masculine => Sex.Male,
        Appearance.Feminine => Sex.Female,
        _ => Unit(worldSeed, settlerId, 0x5E8_0F_B1A7_0001UL) < 0.5 ? Sex.Male : Sex.Female,
    };

    /// <summary>The age (years, with the fraction) somebody who comes as a grown-up has.</summary>
    public static double AgeWithin(IReadOnlyList<int> range, ulong worldSeed, int settlerId) =>
        range[0] + Unit(worldSeed, settlerId, 0xA6E_0F_B1A7_0002UL) * (range[1] + 1 - range[0]);
}

/// <summary>
/// Visual appearance type of a person, kept apart from the name so a renderer never guesses it.
/// Only presentation reads it; no game rule may depend on it.
/// </summary>
public enum Appearance { Masculine, Feminine, Neutral }

public static class AppearanceTypes
{
    public static readonly IReadOnlyList<Appearance> All = [Appearance.Masculine, Appearance.Feminine, Appearance.Neutral];

    public static string Key(Appearance a) => a switch
    {
        Appearance.Masculine => "masculine",
        Appearance.Feminine => "feminine",
        _ => "neutral",
    };

    /// <summary>Weight of a type a race does not list.</summary>
    public static double DefaultWeight(Appearance a) => a == Appearance.Neutral ? 0.15 : 1;

    public static double Weight(RaceDef race, Appearance a) =>
        race.Appearances.TryGetValue(Key(a), out var w) ? w : DefaultWeight(a);

    /// <summary>
    /// The appearance of settler <paramref name="settlerId"/> in a world of <paramref name="worldSeed"/>:
    /// a pure hash, so it draws nothing from the simulation's random streams and an old save
    /// without the field gets the same value a new game would.
    /// </summary>
    public static Appearance For(RaceDef race, ulong worldSeed, int settlerId)
    {
        var total = All.Sum(a => Weight(race, a));
        var roll = BirthRoll.Unit(worldSeed, settlerId, 0xA77E_A2A9_CE5E_77E1UL) * total;
        foreach (var a in All)
        {
            roll -= Weight(race, a);
            if (roll < 0) return a;
        }
        return All.Last(a => Weight(race, a) > 0);
    }
}

public sealed record PopulationSettings
{
    /// <summary>Base walking speed, metres per game second.</summary>
    public double WalkSpeed { get; init; }
    public int CarryCapacity { get; init; }
    /// <summary>While construction sites exist, at least this many settlers stay free for building.</summary>
    public int MinBuilders { get; init; }
    public int MaxBuildersPerSite { get; init; }
    /// <summary>How close (metres) a settler must be to a building entrance to use it.</summary>
    public double InteractDistance { get; init; }
    /// <summary>Game seconds an idle settler waits before looking for work again.</summary>
    public double IdleWait { get; init; }
    /// <summary>Share of construction materials returned when a finished building is demolished.</summary>
    public double DemolishRefund { get; init; }
    /// <summary>Resource that workers equip as tools.</summary>
    public string ToolResource { get; init; } = "";
    /// <summary>Work seconds one tool lasts.</summary>
    public double ToolLifetime { get; init; }
    /// <summary>Work speed bonus with tools in buildings that do not require them (0.5 = +50 %).</summary>
    public double ToolBonus { get; init; }
    /// <summary>Game seconds to eat or use one unit of a consumable.</summary>
    public double ConsumeTime { get; init; }
    /// <summary>
    /// Share of every storage kept free of raw goods (what is neither made in a workshop nor used by
    /// people), so a big harvest cannot stop the mills and bakeries.
    /// </summary>
    public double FinishedGoodsShare { get; init; }
    /// <summary>The same for raw goods that are no food either (wood, stone, ore): kept for harvests and finished goods.</summary>
    public double FoodAndGoodsShare { get; init; }
    /// <summary>Raw goods with a place of their own: the share of every storage other raw goods leave to each.</summary>
    public IReadOnlyDictionary<string, double> KeptShare { get; init; } = new Dictionary<string, double>();
    public LifeSettings Life { get; init; } = new();
    public FamilySettings Family { get; init; } = new() { Enabled = false };
    public ChildhoodSettings Childhood { get; init; } = new() { Enabled = false };
    public OldAgeSettings OldAge { get; init; } = new() { Enabled = false };
    public List<NicknameDef> Nicknames { get; init; } = [];
    /// <summary>How much of the difference between today's mood and somebody's temper stays in the temper each day.</summary>
    public double TemperPace { get; init; } = 0.1;
}

/// <summary>Old age and its end (realism stage С3). Ages are years of life.</summary>
public sealed record OldAgeSettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>The age it begins at, and the age from which it weighs in full.</summary>
    public int From { get; init; } = 55;
    public int Full { get; init; } = 75;
    /// <summary>Speeds at the full weight: of walking, of heavy and of light work.</summary>
    public double WalkSpeed { get; init; } = 1;
    public double HeavyWork { get; init; } = 1;
    public double LightWork { get; init; } = 1;
    /// <summary>How much more pupils learn from an old master.</summary>
    public double Teaching { get; init; } = 1;
    /// <summary>People die of old age between these ages, most often in the middle.</summary>
    public List<int> Lifespan { get; init; } = [60, 82];
    /// <summary>Game days in bed before the end: the warning.</summary>
    public double FadingDays { get; init; } = 3;
    /// <summary>Share of the usual days of mourning: such a death is expected.</summary>
    public double Grief { get; init; } = 1;
    /// <summary>Seconds the family stays to say goodbye, and the share of its mourning that is left then.</summary>
    public double FarewellTime { get; init; } = 10;
    public double FarewellGrief { get; init; } = 1;
    /// <summary>The need clothes are for, and how much better the clothes of the dead must be than the heir's.</summary>
    public string ClothesNeed { get; init; } = "clothing";
    public double ClothesBetter { get; init; } = 0.3;
    /// <summary>So many respected old people make a council (0 = never), which adds to everybody's mood.</summary>
    public int CouncilSize { get; init; }
    public double CouncilMood { get; init; }
    /// <summary>The settlement is ageing when the old are at least, and the children less than, such a share of the people; told again after so many days.</summary>
    public double AgeingShare { get; init; } = 0.25;
    public double ChildrenShare { get; init; } = 0.1;
    public int AgeingWarnDays { get; init; } = 12;
}

/// <summary>A nickname people may get (population.json); what earns it is told by the id.</summary>
public sealed record NicknameDef
{
    public string Id { get; init; } = "";
    /// <summary>«бо кульгає після рани», after the nickname.</summary>
    public string For { get; init; } = "";
    /// <summary>The number that earns it: an age, journeys, a temper 0..1.</summary>
    public double From { get; init; }
    /// <summary>Chance a day for one whom it suits.</summary>
    public double PerDay { get; init; }
    /// <summary>[man, woman] each.</summary>
    public List<List<string>> Names { get; init; } = [];
}

/// <summary>How people age (realism stage С3).</summary>
public sealed record LifeSettings
{
    /// <summary>Game days in one year of a person's life: much shorter than the year of the seasons, so that generations change within a game.</summary>
    public double DaysPerYear { get; init; } = 6;
    /// <summary>Ages [from, to] of the founders and of those who come to live here.</summary>
    public List<int> NewcomerAge { get; init; } = [18, 42];
    /// <summary>Ages [from, to] of a bride or a groom from a faction.</summary>
    public List<int> KinAge { get; init; } = [17, 24];
    /// <summary>From this age one works, fights and travels; younger ones are children.</summary>
    public int AdultAge { get; init; } = 14;
    /// <summary>Younger children are nursed: always at home or in their mother's arms, they live as she does.</summary>
    public int NursedAge { get; init; } = 3;
    /// <summary>Share of a grown-up's food a newborn needs; it grows evenly to the whole at <see cref="AdultAge"/>.</summary>
    public double NewbornFood { get; init; } = 0.3;
}

/// <summary>Couples, weddings and births (realism stage С3).</summary>
public sealed record FamilySettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>Ages [from, to] at which people look for a match by themselves.</summary>
    public List<int> MatchAge { get; init; } = [17, 48];
    public int MaxAgeGap { get; init; } = 14;
    /// <summary>First game day on which a couple may be promised: people have to get to know each other.</summary>
    public int FromDay { get; init; } = 4;
    /// <summary>Chance a day that an unmarried woman finds a match, if there is one.</summary>
    public double MatchPerDay { get; init; }
    public double MinMood { get; init; } = 0.5;
    /// <summary>Days from the promise to the wedding.</summary>
    public int BetrothalDays { get; init; } = 3;
    /// <summary>Seconds a guest stays at the wedding.</summary>
    public double WeddingTime { get; init; } = 20;
    /// <summary>Mood of those who were at a wedding, and for how many days.</summary>
    public double WeddingMood { get; init; }
    public double WeddingMoodDays { get; init; }
    /// <summary>Season whose weddings the whole settlement celebrates; "" = none.</summary>
    public string FeastSeason { get; init; } = "";
    /// <summary>Food in the stores per person (in days of eating) without which there is no feast.</summary>
    public double FeastFoodDays { get; init; }
    /// <summary>Days between two feasts at least; weddings between them are quiet.</summary>
    public int FeastEveryDays { get; init; } = 6;
    /// <summary>Ages [from, to] at which women bear children.</summary>
    public List<int> BearingAge { get; init; } = [17, 42];
    /// <summary>Chance a day that a couple under one roof expects a child when there is room, food and peace.</summary>
    public double ConceivePerDay { get; init; }
    public double PregnancyDays { get; init; } = 4.5;
    /// <summary>Days after a birth before the next child may be expected.</summary>
    public double RestDays { get; init; }
    /// <summary>Days the mother stays in bed after the birth.</summary>
    public double LyingInDays { get; init; }
    /// <summary>A couple with so many children under <see cref="LifeSettings.AdultAge"/> has no more.</summary>
    public int MaxChildren { get; init; } = 4;
    /// <summary>Chance that a birth kills the mother or the child; with a healer or somebody who knows the herbs, the other one.</summary>
    public double BirthRisk { get; init; }
    public double BirthRiskHelped { get; init; }
    /// <summary>Of the births that go wrong, the share in which it is the mother who dies.</summary>
    public double RiskIsMothers { get; init; } = 0.5;
    /// <summary>Chance to name the child after a dead grandparent or somebody the settlement buried.</summary>
    public double NamesakeChance { get; init; }
    /// <summary>Goods living parents give a newly wed from the stores: the first of these that is there and of use.</summary>
    public List<string> Blessing { get; init; } = [];
}

/// <summary>Children between the cradle and work (realism stage С3): play, small chores, danger, orphans.</summary>
public sealed record ChildhoodSettings
{
    public bool Enabled { get; init; } = true;
    /// <summary>Hours of the day [from, to] children are out of doors, 0..1 (0 = midnight).</summary>
    public List<double> OutTime { get; init; } = [0.3, 0.78];
    /// <summary>Weather in which they stay at home.</summary>
    public List<string> IndoorWeather { get; init; } = [];
    /// <summary>They play within so many metres of a door, together with those who live this near.</summary>
    public double PlayRadius { get; init; } = 7;
    public double FriendsWithin { get; init; } = 30;
    /// <summary>Seconds at one spot, and what it gives which need.</summary>
    public double PlayTime { get; init; } = 5;
    public string PlayNeed { get; init; } = "leisure";
    public double PlayValue { get; init; }
    /// <summary>From this age they do small chores, resting this many days after each.</summary>
    public int HelpAge { get; init; } = 8;
    public double ChorePauseDays { get; init; } = 0.1;
    /// <summary>Farthest from home a chore takes them (m).</summary>
    public double ChoreRadius { get; init; } = 30;
    public string Forage { get; init; } = "berries";
    public int ForageAmount { get; init; } = 2;
    public double ForageTime { get; init; } = 6;
    /// <summary>A bucket brought home gives everybody living there so much of this need.</summary>
    public string WaterNeed { get; init; } = "water";
    public double WaterBrought { get; init; }
    /// <summary>In danger they run to whoever looks after them, or to a grown-up, within so many metres.</summary>
    public double RunToCarer { get; init; } = 45;
    /// <summary>Days of mourning an orphan nobody has taken in always has before it.</summary>
    public double LonelyGrief { get; init; }
}

public sealed record StartBuilding
{
    public string Id { get; init; } = "";
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public double Rotation { get; init; }
}

public sealed record StartSettings
{
    public string Race { get; init; } = "";
    public int Settlers { get; init; }
    public List<StartBuilding> Buildings { get; init; } = [];
    public Dictionary<string, int> Resources { get; init; } = new();
}

public sealed record NoiseSettings
{
    /// <summary>Noise frequency per map cell.</summary>
    public double Scale { get; init; }
    public int Octaves { get; init; }
    public double Persistence { get; init; } = 0.5;
}

public sealed record ElevationLevels
{
    public double DeepWater { get; init; }
    public double Water { get; init; }
    public double Beach { get; init; }
    public double Hills { get; init; }
    public double Mountain { get; init; }
}

public sealed record RiverSettings
{
    public int Count { get; init; }
    public double MinSourceHeight { get; init; }
    public int MaxLength { get; init; }
    public int MinLength { get; init; }
}

/// <summary>Which terrain id each generated band maps to.</summary>
public sealed record TerrainMapping
{
    public string DeepWater { get; init; } = "";
    public string Water { get; init; } = "";
    public string Beach { get; init; } = "";
    public string Grass { get; init; } = "";
    public string Forest { get; init; } = "";
    public string Hills { get; init; } = "";
    public string Mountain { get; init; } = "";
    public string River { get; init; } = "";
    /// <summary>Terrain of wet lowland; empty when the map has no marsh.</summary>
    public string Marsh { get; init; } = "";
}

/// <summary>Wet lowland: plains above the beach but below <see cref="MaxElevation"/> with enough moisture.</summary>
public sealed record MarshSettings
{
    public double MinMoisture { get; init; }
    public double MaxElevation { get; init; }
}

/// <summary>Natural resource placed on cells of one terrain type.</summary>
public sealed record DepositRule
{
    public string Resource { get; init; } = "";
    public string Terrain { get; init; } = "";
    /// <summary>Fraction of matching cells that get a deposit (0..1).</summary>
    public double Chance { get; init; }
    public int Amount { get; init; }
    /// <summary>Terrain the cell turns into when exhausted (e.g. cleared forest → grass). Null keeps it.</summary>
    public string? DepletedTerrain { get; init; }
    /// <summary>Days until a cell planted anew bears the resource again (0 = it cannot be planted), and seconds of work to plant one.</summary>
    public double RegrowDays { get; init; }
    public double PlantTime { get; init; } = 4;
}

public sealed record WorldGenSettings
{
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>Size of one internal map cell in metres. The grid is never shown to the player.</summary>
    public double CellSize { get; init; }
    public NoiseSettings Elevation { get; init; } = new();
    public NoiseSettings Moisture { get; init; } = new();
    public ElevationLevels Levels { get; init; } = new();
    public double ForestMoisture { get; init; }
    /// <summary>Null: no marsh.</summary>
    public MarshSettings? Marsh { get; init; }
    public RiverSettings Rivers { get; init; } = new();
    public TerrainMapping Terrain { get; init; } = new();
    /// <summary>The longest side of a grove marked at once, in cells.</summary>
    public int GroveSide { get; init; } = 16;
    /// <summary>The trees in reach lasting fewer days than this are worth a warning (0 = none), reckoned at the pace of the last days.</summary>
    public double ForestWarningDays { get; init; }
    public int ForestPaceDays { get; init; } = 6;
    /// <summary>Side of the square area (metres) that must be fully buildable at the start position.</summary>
    public double StartAreaSize { get; init; }
    public List<DepositRule> Deposits { get; init; } = [];
}

/// <summary>Everything the definition files contain, before validation.</summary>
public sealed record DefSet
{
    public List<TerrainDef> Terrains { get; init; } = [];
    public List<ResourceCategoryDef> ResourceCategories { get; init; } = [];
    public List<ResourceDef> Resources { get; init; } = [];
    public List<BuildingCategoryDef> Categories { get; init; } = [];
    public List<BuildingDef> Buildings { get; init; } = [];
    public List<RoadDef> Roads { get; init; } = [];
    public List<RaceDef> Races { get; init; } = [];
    public WorldGenSettings WorldGen { get; init; } = new();
    public PopulationSettings Population { get; init; } = new();
    public StartSettings Start { get; init; } = new();
    public List<RecipeDef> Recipes { get; init; } = [];
    public NeedsSettings Needs { get; init; } = new();
    public CalendarSettings Calendar { get; init; } = new();
    public ClimateSettings Climate { get; init; } = new();
    public List<CropDef> Crops { get; init; } = [];
    public SoilSettings Soil { get; init; } = new();
    public StoringSettings Storing { get; init; } = new();
    public List<TechDef> Techs { get; init; } = [];
    public TradeSettings Trade { get; init; } = new();
    public MilitarySettings Military { get; init; } = new();
    public ThreatSettings Threats { get; init; } = new();
    public CreativeSettings Creative { get; init; } = new();
    public DiplomacySettings Diplomacy { get; init; } = new() { Enabled = false };
    public CombosSettings Combos { get; init; } = new();
    public ConditionSettings Condition { get; init; } = new();
    public DifficultySettings Difficulty { get; init; } = new();
    public SkillsSettings Skills { get; init; } = new();
}

/// <summary>What the family and its men and women are called after a trade.</summary>
public sealed record SkillNames(string Family, string Man, string Woman);

/// <summary>A trade people grow skilled in (skills.json).</summary>
public sealed record SkillDef
{
    public string Id { get; init; } = "";
    /// <summary>Buildings where it is practised.</summary>
    public List<string> Buildings { get; init; } = [];
    /// <summary>Practised on building sites.</summary>
    public bool Construction { get; init; }
    /// <summary>Asks for skilled hands more than for strength: work for the old.</summary>
    public bool Light { get; init; }
    /// <summary>What a man and a woman of the trade are called.</summary>
    public List<string> Master { get; init; } = [];
    /// <summary>Family names: [family, man, woman] each.</summary>
    public List<List<string>> Names { get; init; } = [];
    public IReadOnlyList<SkillNames> NamesOf => [.. Names.Select(n => new SkillNames(n[0], n[1], n[2]))];
    public string Title(Sex sex) => Master[sex == Sex.Male ? 0 : 1];
}

/// <summary>Something people are remembered for: it may give their family a name (skills.json).</summary>
public sealed record DeedDef
{
    public string Id { get; init; } = "";
    /// <summary>«за двох убитих вовків», after the family's name.</summary>
    public string For { get; init; } = "";
    /// <summary>How many times one has to do it.</summary>
    public int Times { get; init; } = 1;
    /// <summary>Great enough to replace a name after a trade.</summary>
    public bool Great { get; init; }
    /// <summary>Enemies whose killing counts.</summary>
    public List<string> Enemies { get; init; } = [];
    public List<List<string>> Names { get; init; } = [];
    public IReadOnlyList<SkillNames> NamesOf => [.. Names.Select(n => new SkillNames(n[0], n[1], n[2]))];
}

/// <summary>Skill in the trades, teaching and family names (realism stage С3). Days are whole game days of work.</summary>
public sealed record SkillsSettings
{
    public double JourneymanDays { get; init; } = 5;
    public double MasterDays { get; init; } = 14;
    public double JourneymanSpeed { get; init; } = 1;
    public double MasterSpeed { get; init; } = 1;
    /// <summary>Learning speed in the same workplace as a master.</summary>
    public double BesideMaster { get; init; } = 1;
    /// <summary>Learning speed of a journeyman while no master of the trade lives here.</summary>
    public double WithoutMaster { get; init; } = 1;
    public int ApprenticeAge { get; init; } = 10;
    public int PupilsPerMaster { get; init; } = 1;
    /// <summary>Seconds of a lesson, days between lessons, and how much of work a lesson is worth.</summary>
    public double LessonTime { get; init; } = 20;
    public double LessonPauseDays { get; init; } = 0.2;
    public double LessonWorth { get; init; } = 1;
    public double RenameAfterDays { get; init; } = 6;
    /// <summary>Generations of masters in a row that make a trade's secret (0 = never), and what it adds to their work.</summary>
    public int SecretGenerations { get; init; }
    public double SecretBonus { get; init; }
    /// <summary>Chance that a newcomer is a journeyman already.</summary>
    public double SkilledNewcomers { get; init; }
    public List<SkillDef> Skills { get; init; } = [];
    public List<DeedDef> Deeds { get; init; } = [];
    public bool Enabled => Skills.Count > 0;
}

/// <summary>How forgiving a new game can be (difficulty.json).</summary>
public sealed record DifficultySettings
{
    /// <summary>The level of a new game unless chosen otherwise, and of saves older than the choice.</summary>
    public string Default { get; init; } = "normal";
    public List<DifficultyDef> Levels { get; init; } = [new DifficultyDef { Id = "normal", Name = "normal" }];
}

/// <summary>One level of difficulty; its numbers are factors on the common rules.</summary>
public sealed record DifficultyDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Goods the founders bring.</summary>
    public double StartGoods { get; init; } = 1;
    /// <summary>Crop yields.</summary>
    public double Harvest { get; init; } = 1;
    /// <summary>Health lost for lack of food.</summary>
    public double Hunger { get; init; } = 1;
    /// <summary>Chance of a random event a day.</summary>
    public double ThreatChance { get; init; } = 1;
    /// <summary>How many come in a raid.</summary>
    public double RaidSize { get; init; } = 1;
}

/// <summary>
/// Condition of buildings (condition.json, redesign stage R9): wear with time, damage, decay of a
/// building worn out completely. The simulation alone decides a building's condition from these.
/// </summary>
public sealed record ConditionSettings
{
    /// <summary>Wear (0..1) from which a building is worn.</summary>
    public double WornAt { get; init; } = 0.5;
    /// <summary>A building below this share of its hit points (or burning) is damaged.</summary>
    public double DamagedBelow { get; init; } = 0.6;
    /// <summary>Workers of a damaged building work slower by this share.</summary>
    public double DamagedWorkPenalty { get; init; } = 0.15;
    /// <summary>Days a building takes to wear out completely, unless its definition says otherwise.</summary>
    public double WearDays { get; init; } = 96;
    /// <summary>Share of its hit points a completely worn building loses per day (not while burning).</summary>
    public double DecayPerDay { get; init; } = 0.02;
    /// <summary>
    /// Each building wears up to this share faster or slower than its type (fixed for the building:
    /// from its id and the world seed), so buildings put up together do not wear out on one day.
    /// </summary>
    public double WearSpread { get; init; } = 0.15;
    /// <summary>A storm (a weather's buildingDamage) harms a building 1 + this × its wear times as much (stage R10c).</summary>
    public double StormWearFactor { get; init; } = 3;
    /// <summary>Each day's storm hits each building up to this share harder or softer than the average.</summary>
    public double StormSpread { get; init; } = 0.8;
    /// <summary>Wear from which a repair is called for (stage R9c).</summary>
    public double RepairAtWear { get; init; } = 0.5;
    /// <summary>A building below this share of its hit points calls for a repair.</summary>
    public double RepairBelowHp { get; init; } = 0.9;
    /// <summary>Repair materials: this share × need × the building's cost up to its level (rounded up).</summary>
    public double RepairCostShare { get; init; } = 0.3;
    /// <summary>Repair work: this share × need × the building's build work up to its level.</summary>
    public double RepairWorkShare { get; init; } = 0.3;
    /// <summary>Movement cost multiplier on a ruin's cells (stage R9d), for settlers and enemies alike.</summary>
    public double RuinMoveCost { get; init; } = 2;
    /// <summary>Clearing a ruin: this share × the building's build work up to its level.</summary>
    public double ClearWorkShare { get; init; } = 0.3;
    /// <summary>A cleared ruin gives back this share of the building's cost up to its level (rounded down).</summary>
    public double ClearSalvageShare { get; init; } = 0.25;
    /// <summary>Restoring a ruin: this share of the building's cost up to its level (rounded up).</summary>
    public double RestoreCostShare { get; init; } = 0.5;
    /// <summary>Restoring a ruin: this share of the building's build work up to its level.</summary>
    public double RestoreWorkShare { get; init; } = 0.5;
    /// <summary>
    /// Wear at which the look steps up (stage R9e): the stage is how many of these the building's
    /// wear has reached. The look has a few fixed steps, not a smooth ramp.
    /// </summary>
    public List<double> WearStages { get; init; } = [0.25, 0.5, 0.75];
    /// <summary>Soot (strongest fire since the last repair) at which the soot look steps up.</summary>
    public List<double> SootStages { get; init; } = [0.05, 0.35, 0.7];
}

/// <summary>Creative mode (creative.json, GDD §13).</summary>
public sealed record CreativeSettings
{
    /// <summary>With infinite resources each storable resource is topped up to this amount.</summary>
    public int KeepStock { get; init; } = 200;
    /// <summary>With infinite resources every storage holds at least this much.</summary>
    public int StorageCapacity { get; init; } = 10000;
    /// <summary>Most settlers one population command may add or remove.</summary>
    public int MaxSettlersPerCommand { get; init; } = 20;
    /// <summary>Most units of a resource one command may add or remove.</summary>
    public int MaxResourcePerCommand { get; init; } = 1000;
    /// <summary>Resources the infinite stock leaves alone (e.g. coins).</summary>
    public List<string> NotInfinite { get; init; } = [];
    /// <summary>Snow covers the creative "snow" button steps through (then back to the climate's own).</summary>
    public List<double> SnowSteps { get; init; } = [0, 0.35, 0.7, 1];
    /// <summary>Strengths of the weather its creative button steps through (then back to the spell's own; stage R10f).</summary>
    public List<double> WeatherSteps { get; init; } = [0.3, 0.6, 1];
    /// <summary>Wind strengths the creative button steps through (then back to the weather's own).</summary>
    public List<double> WindSteps { get; init; } = [0, 0.3, 0.6, 1];
    /// <summary>Degrees the creative button turns the wind by.</summary>
    public double WindTurn { get; init; } = 45;
    /// <summary>Share of its hit points the creative "damage" tool takes from a building (stage R9e).</summary>
    public double DamageStep { get; init; } = 0.25;
}

/// <summary>A production recipe: workers turn inputs (from the building's input buffer) into outputs.</summary>
public sealed record RecipeDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Building that runs the recipe (one recipe per building for now).</summary>
    public string Building { get; init; } = "";
    public Dictionary<string, int> Inputs { get; init; } = new();
    public Dictionary<string, int> Outputs { get; init; } = new();
    /// <summary>Worker-seconds per cycle at full efficiency.</summary>
    public double WorkTime { get; init; }
}

public enum NeedKind
{
    /// <summary>Eat/use a resource that has a value for this need (see <see cref="ResourceDef.Needs"/>).</summary>
    Consume,
    /// <summary>Visit a building that offers it as a service.</summary>
    Visit,
    /// <summary>Satisfied while the settler has a home.</summary>
    Home,
    /// <summary>Satisfied while the settler's home is covered by a building (e.g. a watchtower).</summary>
    Coverage,
}

public sealed record NeedDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public NeedKind Kind { get; init; }
    /// <summary>Loss per game day (needs range 0..1). Passive needs also recover at this rate.</summary>
    public double DecayPerDay { get; init; }
    /// <summary>Settlers act on the need when it drops below this value (active needs only).</summary>
    public double SeekBelow { get; init; }
    /// <summary>Share in mood.</summary>
    public double Weight { get; init; } = 1;
    /// <summary>At zero the settler loses health (food, water).</summary>
    public bool Vital { get; init; }
    /// <summary>Vital needs only: health lost per day at zero; null = <see cref="HealthSettings.DamagePerDay"/>.</summary>
    public double? DamagePerDay { get; init; }
    /// <summary>Work speed of a settler whose need is at zero (1 = no worse than the mood makes it).</summary>
    public double LackWorkSpeed { get; init; } = 1;
    /// <summary>Consume needs only: the resource is carried home and used there (firewood).</summary>
    public bool AtHome { get; init; }
}

public sealed record HealthSettings
{
    /// <summary>Health lost per game day while any vital need is at zero.</summary>
    public double DamagePerDay { get; init; }
    /// <summary>Health regained per game day while vital needs are above <see cref="RecoverAbove"/>.</summary>
    public double RecoveryPerDay { get; init; }
    public double RecoverAbove { get; init; }
    /// <summary>People bear want differently: their loss of health varies by up to this share either way.</summary>
    public double DamageSpread { get; init; }
}

public sealed record MoodSettings
{
    /// <summary>Work speed at mood 0; it rises linearly to 1 at mood 1.</summary>
    public double MinEfficiency { get; init; } = 1;
}

public sealed record ImmigrationSettings
{
    public double IntervalDays { get; init; }
    public double MinMood { get; init; }
    public int MaxPerArrival { get; init; }
    /// <summary>Food units (sum of food values) in storage required per current settler.</summary>
    public double MinFoodPerSettler { get; init; }
    /// <summary>
    /// Newcomers look at the food outlook: of the food needed until next year's harvest so much may be
    /// missing × the share of the year during which more can still be sown (none once it is too late).
    /// </summary>
    public double MaxMissingFood { get; init; } = 1;
    /// <summary>Chance that those who come are a family, if there is room for all of it.</summary>
    public double FamilyChance { get; init; }
    /// <summary>Ages of the couple, and how many children it brings: [from, to].</summary>
    public List<int> FamilyAge { get; init; } = [20, 32];
    public List<int> FamilyChildren { get; init; } = [0, 2];
}

/// <summary>How the food outlook (will the food last until next year's harvest?) is reckoned.</summary>
public sealed record OutlookSettings
{
    /// <summary>Days from a ripe field to bread in the stores.</summary>
    public int HarvestDelayDays { get; init; } = 1;
    /// <summary>Share of a full harvest to count on: frost, storms and late sowing take the rest.</summary>
    public double HarvestShare { get; init; } = 1;
    /// <summary>Days over which the gatherers' pace is averaged.</summary>
    public int PaceDays { get; init; } = 4;
    /// <summary>Farms with an automatic limit stop sowing once this many days of food are to spare.</summary>
    public double ReserveDays { get; init; } = 10;
    /// <summary>
    /// Days of food the player is advised to have to spare where thieves, fires and beasts are about:
    /// the outlook itself knows nothing of them. 0 in a game without threats.
    /// </summary>
    public double ThreatReserveDays { get; init; }
    /// <summary>The player is warned this many days before it is too late to sow.</summary>
    public int SowWarningDays { get; init; } = 4;
    /// <summary>The player is warned this many days ahead of a harvest the stores have no room for (and not more often).</summary>
    public int RoomWarningDays { get; init; } = 4;
}

public sealed record NeedsSettings
{
    public List<NeedDef> Needs { get; init; } = [];
    public HealthSettings Health { get; init; } = new();
    public MoodSettings Mood { get; init; } = new();
    public ImmigrationSettings Immigration { get; init; } = new();
    public OutlookSettings Outlook { get; init; } = new();
    /// <summary>Need whose lack means famine (shown to the player).</summary>
    public string FoodNeed { get; init; } = "";
}

public sealed record CalendarSettings
{
    public double SecondsPerDay { get; init; }
    public int DaysPerYear { get; init; }
    /// <summary>Days of economy statistics kept.</summary>
    public int StatsDays { get; init; }
    /// <summary>Time of day (0..1, 0 = midnight, 0.5 = noon) at which the game starts.</summary>
    public double DayStart { get; init; } = 0.3;
}

// ----- Stage 4: climate, farming, technologies, trade -----

/// <summary>A fixed time of day in creative mode.</summary>
public enum DayPhase { Dawn, Day, Dusk, Night }

public sealed record SeasonDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Days { get; init; }
    /// <summary>Crop growth speed multiplier (0 = nothing grows).</summary>
    public double Growth { get; init; } = 1;
    /// <summary>Share of crop health lost per day (winter kills what is left on the fields).</summary>
    public double CropDamage { get; init; }
    /// <summary>How fast food goes bad in this season (1 = normal, stage С1).</summary>
    public double Spoil { get; init; } = 1;
    /// <summary>Need decay multipliers (e.g. warmth × 2.5 in winter).</summary>
    public Dictionary<string, double> NeedDecay { get; init; } = new();
    /// <summary>Resources that cannot be gathered in this season (berries in winter).</summary>
    public List<string> BlockedHarvest { get; init; } = [];
    /// <summary>Change of the snow cover per day in this season (share of full cover; negative melts).</summary>
    public double Snow { get; init; }
    /// <summary>Change of the ice on still water per day in this season (negative thaws).</summary>
    public double Ice { get; init; }
    /// <summary>Share of the day the sun is up in the middle of this season (sunrise to sunset).</summary>
    public double Daylight { get; init; } = 0.6;
    /// <summary>How fast buildings wear in this season (1 = the normal rate, stage R9).</summary>
    public double Wear { get; init; } = 1;
}

public sealed record WeatherDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Chance of this weather on a day of each season (season id → weight).</summary>
    public Dictionary<string, double> Chance { get; init; } = new();
    public double Growth { get; init; } = 1;
    public double CropDamage { get; init; }
    public Dictionary<string, double> NeedDecay { get; init; } = new();
    /// <summary>Walking speed multiplier.</summary>
    public double WalkSpeed { get; init; } = 1;
    /// <summary>Fire intensity put out per second by the weather (rain).</summary>
    public double FireDamp { get; init; }
    /// <summary>Change of the snow cover on a day of this weather, added to the season's (snowfall +, rain and heat −).</summary>
    public double Snow { get; init; }
    /// <summary>Change of the ice on a day of this weather, added to the season's (frost +).</summary>
    public double Ice { get; init; }
    /// <summary>How fast this weather wets the ground, in full soakings per day (rain +, sun and frost −: it dries).</summary>
    public double Wet { get; init; }
    /// <summary>
    /// Stage R10: chance that a day of this weather is followed by another (fronts last for days).
    /// Otherwise the next weather is drawn from the season's chances × <see cref="Next"/>.
    /// </summary>
    public double Persist { get; init; } = 0.5;
    /// <summary>Weights of the weather that follows this one (weather id → multiplier of its season chance; default 1).</summary>
    public Dictionary<string, double> Next { get; init; } = new();
    /// <summary>Strength range [min, max] of a spell (0..1]; the effects above are those at full strength.</summary>
    public List<double> Intensity { get; init; } = [1, 1];
    /// <summary>Wind strength range [min, max] (0..1) of a spell.</summary>
    public List<double> Wind { get; init; } = [0, 0.3];
    /// <summary>
    /// A weather of the morning only (fog): it forms at the start of the day and gives way to the
    /// next weather at this share of the day. Null: it lasts until the front changes.
    /// </summary>
    public double? Until { get; init; }
    /// <summary>
    /// How far one can see (1 = clear; fog and blizzards less): multiplies how far soldiers, enemies
    /// and civilians notice each other and how far towers and archers shoot (stage R10c).
    /// </summary>
    public double Visibility { get; init; } = 1;
    /// <summary>Share of its hit points a new building loses in a day of this weather (condition.json: stormWearFactor, stormSpread).</summary>
    public double BuildingDamage { get; init; }
}

/// <summary>What snow and ice do to walking (stage R10c, climate.json "ground").</summary>
public sealed record GroundCoverSettings
{
    /// <summary>Snow covers (0..1, rising) at which walking off the roads gets harder.</summary>
    public List<double> SnowStages { get; init; } = [];
    /// <summary>Walking cost multiplier off the roads at each of <see cref="SnowStages"/>.</summary>
    public List<double> SnowMoveCost { get; init; } = [];
    /// <summary>Ice (0..1) from which still water can be walked on.</summary>
    public double IceHolds { get; init; } = 0.86;
    /// <summary>Ice that held breaks up below this; between the two it is thin and paths avoid it.</summary>
    public double IceBreaks { get; init; } = 0.78;
    /// <summary>Walking cost on firm ice (1 = plain ground).</summary>
    public double IceMoveCost { get; init; } = 1.3;
    /// <summary>Walking cost on thin ice.</summary>
    public double ThinIceMoveCost { get; init; } = 4;
}

/// <summary>What soaked ground does (stage R10f, climate.json "wet"); half as wet, half the effect.</summary>
public sealed record WetGroundSettings
{
    /// <summary>Crop growth multiplier.</summary>
    public double CropGrowth { get; init; } = 1;
    /// <summary>Fire intensity put out per second.</summary>
    public double FireDamp { get; init; }
    /// <summary>Multiplier of how often a fire jumps to another building.</summary>
    public double FireSpread { get; init; } = 1;
}

/// <summary>How weather fronts change (stage R10, climate.json "fronts").</summary>
public sealed record WeatherFrontSettings
{
    /// <summary>How long a change of weather takes, in days.</summary>
    public double TransitionDays { get; init; } = 0.1;
    /// <summary>A morning weather (fog) forms this fast, in days.</summary>
    public double FormDays { get; init; } = 0.03;
    /// <summary>Earliest and latest share of the day a planned change begins.</summary>
    public List<double> ChangeWindow { get; init; } = [0.05, 0.75];
    /// <summary>How long a change chosen in creative mode takes, in game seconds.</summary>
    public double CreativeTransitionSeconds { get; init; } = 8;
    /// <summary>Direction the wind mostly blows towards, degrees in world coordinates (0 = +X, 90 = +Y).</summary>
    public double PrevailingWind { get; init; } = 30;
    /// <summary>Share of the way a new front's wind turns back towards the prevailing one (0..1).</summary>
    public double WindReturn { get; init; } = 0.3;
    /// <summary>Largest random turn of the wind from one front to the next, degrees.</summary>
    public double WindDrift { get; init; } = 50;
}

public sealed record ClimateSettings
{
    public List<SeasonDef> Seasons { get; init; } = [];
    public List<WeatherDef> Weather { get; init; } = [];
    public WeatherFrontSettings Fronts { get; init; } = new();
    public GroundCoverSettings Ground { get; init; } = new();
    public WetGroundSettings Wet { get; init; } = new();
}

public sealed record CropDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Resource the harvest gives.</summary>
    public string Resource { get; init; } = "";
    /// <summary>Days from sowing to ripe at growth 1.</summary>
    public double GrowDays { get; init; }
    /// <summary>Harvest of a 100 m² field at fertility 1 and full crop health.</summary>
    public double YieldPer100M2 { get; init; }
    /// <summary>Units of its own harvest needed to sow 100 m² (stage С1; 0 = needs no seed).</summary>
    public double SeedPer100M2 { get; init; }
    /// <summary>Strength one harvest takes out of the soil (0..1).</summary>
    public double Exhausts { get; init; }
    /// <summary>Worker-seconds to sow 100 m².</summary>
    public double SowWork { get; init; }
    /// <summary>Worker-seconds to harvest one carried load.</summary>
    public double HarvestWork { get; init; }
    public List<string> SowSeasons { get; init; } = [];
}

public sealed record TechDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Research points needed.</summary>
    public double Cost { get; init; }
    public List<string> Requires { get; init; } = [];
}

public sealed record CaravanGoods
{
    public string Resource { get; init; } = "";
    public int Amount { get; init; }
}

public sealed record TradeSettings
{
    /// <summary>Resource used as money.</summary>
    public string Currency { get; init; } = "";
    public double IntervalDays { get; init; }
    /// <summary>Seasons in which caravans travel.</summary>
    public List<string> Seasons { get; init; } = [];
    /// <summary>Game seconds a caravan stays at the trading post.</summary>
    public double StaySeconds { get; init; }
    public double WalkSpeed { get; init; }
    /// <summary>Most units the caravan buys from the settlement per visit.</summary>
    public int BuyCapacity { get; init; }
    /// <summary>Merchants sell at base price × markup.</summary>
    public double Markup { get; init; } = 1;
    /// <summary>Each unit traded moves that resource's price by this share.</summary>
    public double PriceStep { get; init; }
    /// <summary>Share of the gap to the base price recovered per day.</summary>
    public double PriceRecoveryPerDay { get; init; }
    public double MinPriceFactor { get; init; } = 0.2;
    public double MaxPriceFactor { get; init; } = 3;
    /// <summary>What each caravan brings to sell.</summary>
    public List<CaravanGoods> Goods { get; init; } = [];
}

/// <summary>A bell (ideas after С2): it tolls while an enemy is within sight of it, and whoever hears it hides.</summary>
public sealed record AlarmDef
{
    /// <summary>Enemies this close to the bell set it tolling (fog shortens it).</summary>
    public double Notice { get; init; }
    /// <summary>People this close to the bell hear it.</summary>
    public double Hearing { get; init; }
}

public sealed record DefenseDef
{
    public double Range { get; init; }
    /// <summary>Damage of one shot per garrisoned soldier.</summary>
    public double Damage { get; init; }
    public double Cooldown { get; init; }
    /// <summary>How many soldiers fit inside.</summary>
    public int Garrison { get; init; }
}

public sealed record BarracksDef
{
    public List<string> Units { get; init; } = [];
}

public sealed record HealingDef
{
    /// <summary>Game seconds a patient spends being treated.</summary>
    public double TreatTime { get; init; }
    /// <summary>Length of the healer's work cycle.</summary>
    public double WorkTime { get; init; }
}

/// <summary>Combat statistics shared by soldiers and enemies.</summary>
public interface ICombatStats
{
    double Hp { get; }
    double Attack { get; }
    double Defense { get; }
    double Range { get; }
    double Cooldown { get; }
    double Speed { get; }
}

/// <summary>A soldier type trained in barracks (military.json).</summary>
public sealed record UnitDef : ICombatStats
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Letter drawn on the soldier's disc.</summary>
    public string Label { get; init; } = "";
    public double Hp { get; init; }
    public double Attack { get; init; }
    public double Defense { get; init; }
    /// <summary>Metres; melee units have about 1.5.</summary>
    public double Range { get; init; }
    /// <summary>Seconds between attacks.</summary>
    public double Cooldown { get; init; }
    /// <summary>Multiplier of the settlers' walking speed.</summary>
    public double Speed { get; init; } = 1;
    /// <summary>Taken from storage when a settler is trained, returned when disbanded.</summary>
    public Dictionary<string, int> Equipment { get; init; } = new();
    public string? RequiresTech { get; init; }
}

public sealed record MilitarySettings
{
    public List<UnitDef> Units { get; init; } = [];
    /// <summary>Most soldiers in one squad.</summary>
    public int SquadSize { get; init; }
    /// <summary>Unit that settlers called to arms become (equipment taken from storage); empty = no levy.</summary>
    public string LevyUnit { get; init; } = "";
    /// <summary>Idle and guarding soldiers engage enemies this close.</summary>
    public double AggroRadius { get; init; }
    /// <summary>Attacks up to this far are hand to hand: fog does not shorten them, and they need a way to the target.</summary>
    public double MeleeRange { get; init; } = 3;
    /// <summary>Guarding soldiers do not chase enemies further than this from their post.</summary>
    public double GuardRadius { get; init; }
    /// <summary>Every hit does at least this much damage.</summary>
    public double MinDamage { get; init; } = 1;
    /// <summary>Hit points of a settler who is not a soldier.</summary>
    public double CivilianHp { get; init; }
    /// <summary>A civilian who is hit strikes back with this attack (with whatever is at hand).</summary>
    public double CivilianAttack { get; init; }
}

public enum EnemyBehavior
{
    /// <summary>Steals from storages, fights who comes close, runs away with the loot.</summary>
    Raider,
    /// <summary>Hunts settlers.</summary>
    Predator,
    /// <summary>Smashes buildings.</summary>
    Monster,
    /// <summary>Sneaks to the fullest store by night and away with its sack; fights nobody and scares nobody, and walls keep it out.</summary>
    Thief,
}

public sealed record EnemyDef : ICombatStats
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Color { get; init; } = "#aa0000";
    public string Label { get; init; } = "";
    public double Hp { get; init; }
    public double Attack { get; init; }
    public double Defense { get; init; }
    public double Range { get; init; }
    public double Cooldown { get; init; }
    public double Speed { get; init; } = 1;
    public EnemyBehavior Behavior { get; init; }
    /// <summary>Attacks settlers and soldiers within this distance.</summary>
    public double AggroRadius { get; init; }
    /// <summary>Units of goods one raider carries away.</summary>
    public int Loot { get; init; }
    /// <summary>The group runs when its remaining hit points fall below this share.</summary>
    public double FleeBelow { get; init; }
    /// <summary>Multiplier of the attack against buildings.</summary>
    public double BuildingDamage { get; init; } = 1;
    /// <summary>Leaves after this long on the map (a monster: among the houses, the way there is not counted); 0 = <see cref="ThreatSettings.MaxStaySeconds"/>.</summary>
    public double MaxStaySeconds { get; init; }
    /// <summary>Seconds it takes to fill the sack; 0 = <see cref="ThreatSettings.StealTime"/>.</summary>
    public double StealTime { get; init; }
    /// <summary>Soldiers notice it from this far (if it is farther than their usual aggro radius), metres.</summary>
    public double NoticedFrom { get; init; }
    /// <summary>A predator that kills someone carries the prey off and leaves.</summary>
    public bool LeavesAfterKill { get; init; }
}

public sealed record DiseaseDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public double DurationDays { get; init; }
    public double HealthLossPerDay { get; init; }
    /// <summary>Chance per day to infect each healthy settler within the radius (or sharing a home).</summary>
    public double SpreadChancePerDay { get; init; }
    public double SpreadRadius { get; init; }
    /// <summary>Work speed multiplier while sick.</summary>
    public double WorkSpeed { get; init; } = 1;
    /// <summary>Days a recovered settler cannot catch it again.</summary>
    public double ImmuneDays { get; init; }
}

/// <summary>Wounds left by enemies (realism stage С2).</summary>
public sealed record WoundSettings
{
    /// <summary>A blow that leaves no more health than this share leaves a wound too.</summary>
    public double From { get; init; } = 0.7;
    public double HealDays { get; init; } = 6;
    /// <summary>The same with a wound dressed by a healer.</summary>
    public double TreatedHealDays { get; init; } = 3;
    /// <summary>Chance per day that a wound nobody dressed festers.</summary>
    public double FesterPerDay { get; init; }
    public double FesterLossPerDay { get; init; }
    /// <summary>Days until festering passes by itself, if the settler lives.</summary>
    public double FesterDays { get; init; } = 1;
    /// <summary>Health comes back this much slower with a wound.</summary>
    public double RecoverFactor { get; init; } = 1;
    public double WalkSpeed { get; init; } = 1;
    /// <summary>Attack of a wounded soldier on duty.</summary>
    public double Attack { get; init; } = 1;
    /// <summary>A wound that left less health than this is deep: it leaves a scar or cripples.</summary>
    public double DeepBelow { get; init; }
    public double LameChance { get; init; }
    public double LameChanceTreated { get; init; }
    public double LameSpeed { get; init; } = 1;
    /// <summary>One with less health than this and a wound to dress is carried to the healer by a neighbour (0 = nobody is).</summary>
    public double CarryBelow { get; init; }
    /// <summary>Walking speed with somebody in the arms.</summary>
    public double CarrySpeed { get; init; } = 1;
    /// <summary>Neighbours come from no farther than this, and only when the healer is farther than <see cref="CarryBeyond"/>.</summary>
    public double CarryRadius { get; init; }
    public double CarryBeyond { get; init; }
}

/// <summary>Beasts and people who keep together (ideas after С2).</summary>
public sealed record CompanySettings
{
    /// <summary>People this close to each other are in company.</summary>
    public double Radius { get; init; }
    /// <summary>So many together a predator does not dare to attack (0 = it always dares).</summary>
    public int Safe { get; init; }
    /// <summary>For a predator each companion makes a person look this much farther away.</summary>
    public double Shy { get; init; }
    /// <summary>In the seasons of beasts woodcutters and gatherers wait for each other so many seconds before they set out.</summary>
    public double Wait { get; init; }
}

/// <summary>The day the village remembers its dead at the cemetery (ideas after С2).</summary>
public sealed record MemorialSettings
{
    /// <summary>Season id and its day (1 = the first); empty = there is no such day.</summary>
    public string Season { get; init; } = "";
    public int Day { get; init; } = 1;
    /// <summary>Seconds spent at the graves.</summary>
    public double Time { get; init; }
    /// <summary>Mood it gives to those who came, and for how many days.</summary>
    public double Mood { get; init; }
    public double Days { get; init; }
}

/// <summary>The dead: how long they lie, who buries them, how they are mourned (realism stage С2).</summary>
public sealed record BurialSettings
{
    /// <summary>Days after which a body nobody buried is gone.</summary>
    public double LieDays { get; init; } = 5;
    /// <summary>Free hands bury first; after so many days people leave their work for it, and the sight weighs on everybody.</summary>
    public double WorkersAfterDays { get; init; }
    /// <summary>Seconds to dig a grave.</summary>
    public double DigTime { get; init; }
    /// <summary>Mood everybody loses for each body lying about, and the most of it.</summary>
    public double UnburiedMood { get; init; }
    public double UnburiedMoodMost { get; init; }
    /// <summary>Mood a mourner loses.</summary>
    public double GriefMood { get; init; }
    /// <summary>Days of mourning for a wife or husband, and for one of the same house.</summary>
    public double GriefDays { get; init; }
    public double HouseGriefDays { get; init; }
    /// <summary>Days of mourning left once the dead one is buried.</summary>
    public double BuriedGriefDays { get; init; }
}

public sealed record FireSettings
{
    /// <summary>Intensity of a new fire (0..1).</summary>
    public double StartIntensity { get; init; }
    public double GrowthPerSecond { get; init; }
    /// <summary>Hit points lost per second at full intensity.</summary>
    public double DamagePerSecond { get; init; }
    /// <summary>Chance per second, at full intensity, to set a building within the radius alight.</summary>
    public double SpreadChancePerSecond { get; init; }
    public double SpreadRadius { get; init; }
    /// <summary>Stage R10c: in the strongest wind a fire jumps 1 + this times as often.</summary>
    public double WindChance { get; init; }
    /// <summary>Stage R10c: the spread radius grows downwind and shrinks upwind by up to this share (0..1).</summary>
    public double WindReach { get; init; }
    /// <summary>Stage R10c: buildings downwind are likelier targets, upwind less, by up to this share (0..1).</summary>
    public double WindBias { get; init; }
    /// <summary>Settlers this close come to help.</summary>
    public double AlarmRadius { get; init; }
    /// <summary>Most firefighters per fire.</summary>
    public int Firefighters { get; init; }
    /// <summary>A water source must be this close to the fire.</summary>
    public double WaterRadius { get; init; }
    public double FetchTime { get; init; }
    /// <summary>Intensity removed by one bucket.</summary>
    public double ExtinguishPerTrip { get; init; }
}

public enum ThreatKind { Raid, Disease, Fire, Hail, Migrants }

public sealed record EventDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public ThreatKind Kind { get; init; }
    public double Weight { get; init; } = 1;
    public int MinDay { get; init; }
    public double CooldownDays { get; init; }
    /// <summary>Seasons when it may happen; empty = any.</summary>
    public List<string> Seasons { get; init; } = [];
    /// <summary>Weather it needs on the day; empty = any.</summary>
    public List<string> Weather { get; init; } = [];
    public int MinPopulation { get; init; }
    /// <summary>Raid: enemy id.</summary>
    public string? Enemy { get; init; }
    /// <summary>The raiders are of the faction of brigands, if the game has one: it can be paid off or beaten.</summary>
    public bool Brigands { get; init; }
    /// <summary>Raid enemies / infected / migrants.</summary>
    public int Count { get; init; }
    /// <summary>One more enemy per this many settlers (0 = fixed size).</summary>
    public int CountPerSettlers { get; init; }
    /// <summary>Disease id.</summary>
    public string? Disease { get; init; }
    /// <summary>Hail: crop health lost.</summary>
    public double Amount { get; init; }
    public string Message { get; init; } = "";
}

public sealed record ThreatSettings
{
    /// <summary>Random events on; tests and peaceful games switch it off.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>Chance per day that some event happens.</summary>
    public double DailyChance { get; init; }
    /// <summary>Days with no event after one happened.</summary>
    public double MinDaysBetween { get; init; }
    /// <summary>Settlers hide when an enemy is this close.</summary>
    public double AlarmRadius { get; init; }
    /// <summary>Enemies leave after this long on the map.</summary>
    public double MaxStaySeconds { get; init; }
    /// <summary>Seconds a raider spends filling its sack.</summary>
    public double StealTime { get; init; }
    /// <summary>Share of the goods in a storage wrecked by enemies that settlers save to other storages (fire burns all).</summary>
    public double SalvageShare { get; init; }
    public int LogSize { get; init; } = 30;
    public List<EnemyDef> Enemies { get; init; } = [];
    public List<DiseaseDef> Diseases { get; init; } = [];
    public WoundSettings Wounds { get; init; } = new();
    public BurialSettings Burial { get; init; } = new();
    public CompanySettings Company { get; init; } = new();
    public MemorialSettings Memorial { get; init; } = new();
    public FireSettings Fire { get; init; } = new();
    public List<EventDef> Events { get; init; } = [];
}
