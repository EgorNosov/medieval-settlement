using Settlement.Core.Defs;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Balance;

/// <summary>The settlement at the end of one day.</summary>
public sealed record BalanceDay(long Day, string Season, int People, int Children, int Births, int Starving, double FoodDays, int Grain, int Flour, int Bread,
    int Berries, int Firewood, int Wood, int Stone, int Fields, int FoodWorkers, int FreeSpace, FoodOutlook Outlook, int Journeymen, int Masters, int Families, double? ForestDays, int DeedNames, int Old, int Nicknames);

/// <summary>One game played by a scripted player.</summary>
public sealed record BalanceResult(string Style, ulong Seed, IReadOnlyList<BalanceDay> Days, IReadOnlyDictionary<string, int> Deaths, WarTally War, IReadOnlyList<string> Battles)
{
    public int People => Days[^1].People;
    public int MostPeople => Days.Max(d => d.People);
    /// <summary>People at the end of a day of the game (0 once the settlement is gone).</summary>
    public int PeopleOn(int day) => day <= Days.Count ? Days[day - 1].People : 0;
    public int StarvedDays => Days.Count(d => d.Starving > 0);
    public int TotalDeaths => Deaths.Values.Sum();
    public int OldAge => Deaths.GetValueOrDefault(AgeRules.Cause);
    public int Starved => Deaths.GetValueOrDefault("food");
    /// <summary>Share of the people who make food, on average.</summary>
    public double FoodWorkShare => Days.Where(d => d.People > 0).Select(d => (double)d.FoodWorkers / d.People).DefaultIfEmpty().Average();

    /// <summary>
    /// Share of the people alive this many days after hunger first took somebody to the end of their
    /// food (the first day on which at least a tenth starve); null when that never happened.
    /// </summary>
    public double? AliveAfterHunger(int days)
    {
        for (var i = 0; i < Days.Count; i++)
            if (Days[i].People > 0 && Days[i].Starving * 10 >= Days[i].People)
                return (double)(i + days < Days.Count ? Days[i + days].People : Days[^1].People) / Days[i].People;
        return null;
    }
}

public static class BalanceRun
{
    /// <summary>A new game on a generated map, played for a number of days or until nobody is left.</summary>
    public static BalanceResult Play(DefDatabase defs, ulong seed, PlayStyle style, int days, bool threats = true, Action<GameSimulation>? eachDay = null,
        string? difficulty = null)
    {
        var sim = new GameSimulation(defs, seed, difficulty: difficulty);
        var w = sim.World;
        w.ThreatsEnabled = threats;
        var player = new ScriptedPlayer(sim, style);
        var deaths = new SortedDictionary<string, int>(StringComparer.Ordinal);
        sim.Events.Subscribe<SettlerDied>(e => deaths[e.Cause] = deaths.GetValueOrDefault(e.Cause) + 1);
        var ticksPerDay = (int)(defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        var need = defs.NeedSettings.FoodNeed;
        var food = defs.NeedIndex(need);
        var log = new List<BalanceDay>();
        var war = new WarTally();
        var battles = new List<string>();
        for (var day = 0; day < days && (day == 0 || w.SettlerCount > 0); day++)
        {
            player.Plan();
            for (var t = 0; t < ticksPerDay; t++) sim.StepOnce();
            log.Add(new BalanceDay(w.Day, w.Season.Id, w.SettlerCount, w.Settlers.Count(s => FamilyRules.IsChild(w, s)), w.Stats.TotalBirths, w.Settlers.Count(s => s.Needs[food] <= 0),
                w.StockValueFor(need) / Math.Max(1, w.SettlerCount * defs.Needs[food].DecayPerDay),
                w.StockTotal("grain"), w.StockTotal("flour"), w.StockTotal("bread"), w.StockTotal("berries"), w.StockTotal("firewood"), w.StockTotal("wood"), w.StockTotal("stone"),
                w.Buildings.Count(b => b.DefId == "field"),
                w.Buildings.Where(b => b.DefId is "farm" or "mill" or "bakery" or "gatherer").Sum(b => w.GetState(b.Id)!.Workers.Count),
                w.StorageCapacityTotal - w.StorageUsedTotal, FoodOutlookRules.Of(w),
                w.Settlers.Count(s => SkillRules.Best(w, s) is { } k && SkillRules.Level(w, s, k.Id) == SkillLevel.Journeyman), w.Masters.Select(m => m.Id).Distinct().Count(), w.Clans.Count, ForestRules.Of(w)?.Days, w.Clans.Values.Count(x => x.Deed is not null),
                w.Settlers.Count(s => AgeRules.IsOld(w, s)), w.Settlers.Count(s => s.Nickname is not null)));
            WarPlayer.Count(w, war, battles);
            eachDay?.Invoke(sim);
        }
        return new BalanceResult(style.Name, seed, log, deaths, war, battles);
    }

    /// <summary>The given definitions with the starting food and wood times a factor (a poor or a rich start).</summary>
    public static DefDatabase WithStart(DefDatabase defs, double factor) => new(defs.Set with
    {
        Start = defs.Set.Start with
        {
            Resources = defs.Set.Start.Resources.ToDictionary(kv => kv.Key, kv => kv.Key is "wood" or "bread" or "berries" ? (int)(kv.Value * factor) : kv.Value),
        },
    });

    /// <summary>The given definitions with poorer (or richer) soil everywhere.</summary>
    public static DefDatabase WithSoil(DefDatabase defs, double factor) =>
        new(defs.Set with { Crops = [.. defs.Set.Crops.Select(c => c with { YieldPer100M2 = c.YieldPer100M2 * factor })] });
}
