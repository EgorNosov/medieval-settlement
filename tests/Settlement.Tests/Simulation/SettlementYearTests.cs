using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.World;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
// Stage 3–4 acceptance: a village of 20–50 settlers lives two game years (two winters) without
/// player input, growing its food on fields; losing the fields in summer brings famine in winter.
/// </summary>
public class SettlementYearTests(ITestOutputHelper output)
{
    internal static readonly Dictionary<string, int> StartStock = new()
    {
        ["wood"] = 150, ["stone"] = 40, ["bread"] = 60, ["grain"] = 260, ["firewood"] = 40,
        ["clothes"] = 25, ["flax"] = 10, ["tools"] = 30,
    };

    private void Report(SettlementFixture f)
    {
        var w = f.World;
        var food = w.Defs.NeedIndex("food");
        var avg = (int i) => w.SettlerCount == 0 ? 0 : w.Settlers.Average(s => s.Needs[i]);
        output.WriteLine(
            $"day {w.Day,3}: pop {w.SettlerCount,2} mood {w.Settlers.DefaultIfEmpty().Average(s => s?.Mood ?? 0):0.00} " +
            $"health {w.Settlers.DefaultIfEmpty().Average(s => s?.Health ?? 0):0.00} " +
            string.Join(" ", w.Defs.Needs.Select((n, i) => $"{n.Id[..3]}={avg(i):0.00}")) +
            $" | food {w.StockValueFor("food"):0} " +
            string.Join(" ", w.Defs.Resources.Select(r => $"{r.Id}={w.StockTotal(r.Id)}")) +
            $" | deaths {w.Stats.TotalDeaths} famine {w.Famine} starving {w.Settlers.Count(s => s.Needs[food] <= 0)}" +
            $" | {w.Season.Id} {w.Weather.Id} fields " + string.Join(" ", f.Fields.Select(id => w.GetState(id)?.Field is { } fs
                ? $"{fs.Stage.ToString()[0]}{fs.Growth:0.0}/{fs.Remaining}" : "-")));
        foreach (var b in w.Buildings)
        {
            var st = w.GetState(b.Id)!;
            if (w.Defs.Building(b.DefId).Workers == 0) continue;
            output.WriteLine($"      {b.DefId,-10} workers {st.Workers.Count} {st.Status,-12} in[{string.Join(",", st.Input?.Contents.Select(kv => $"{kv.Key}:{kv.Value}") ?? [])}] " +
                             $"out[{string.Join(",", st.Output?.Contents.Select(kv => $"{kv.Key}:{kv.Value}") ?? [])}] " +
                             string.Join(" ", st.Workers.Select(id => w.GetSettler(id)!.Activity)));
        }
        output.WriteLine("      free: " + string.Join(" ", w.Settlers.Where(s => s.Workplace is null).Select(s => s.Activity)));
    }

    [Fact]
    public void VillageLivesTwoYearsWithoutIntervention()
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, StartStock);
        var minPopulation = int.MaxValue;
        var maxPopulation = 0;
        var famineDays = 0;
        var moods = new List<double>();
        var years = 2;
        f.RunDays(years * f.World.Defs.Calendar.DaysPerYear, () =>
        {
            Report(f);
            minPopulation = Math.Min(minPopulation, f.World.SettlerCount);
            maxPopulation = Math.Max(maxPopulation, f.World.SettlerCount);
            if (f.World.Famine) famineDays++;
            if (f.World.SettlerCount > 0) moods.Add(f.World.Settlers.Average(s => s.Mood));
        });

        var w = f.World;
        Assert.True(w.Day >= years * w.Defs.Calendar.DaysPerYear, $"only {w.Day} days passed");
        Assert.InRange(minPopulation, 20, 50);
        Assert.InRange(maxPopulation, 20, 50);
        Assert.Equal(0, w.Stats.TotalDeaths);
        Assert.Equal(0, famineDays);
        Assert.True(w.Settlers.Average(s => s.Health) > 0.9, "settlers should be healthy");
        // Winter is meant to hurt (cold, firewood trips), but not to break the village.
        Assert.True(moods.Average() > 0.6, $"average mood {moods.Average():0.00}");
        Assert.True(moods.Min() > 0.45, $"lowest mood {moods.Min():0.00}");
        Assert.True(w.StockValueFor("food") > 0, "food stock must not run out");
    }

    /// <summary>
    /// Stage 5 balance: the same village with random threats on (raids, fever, fire, hail) and no
    /// army. The only player action is rebuilding what enemies or fire destroyed. Threats must
    /// hurt, but the village must not fall. One year is one throw of the dice (anything from one death
    /// to seventeen), so the limits are for the usual one of many.
    /// </summary>
    [Fact]
    public void VillageSurvivesAYearOfThreatsWhenThePlayerRebuilds()
    {
        var years = new (int Raids, List<string> Deaths, int Destroyed, int People, double Food)[14];
        Parallel.For(0, years.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => years[i] = YearOfThreats((ulong)i + 1));
        for (var i = 0; i < years.Length; i++)
            output.WriteLine($"seed {i + 1}: {years[i].Raids} raids, {years[i].Destroyed} destroyed, {years[i].People} people, {years[i].Deaths.Count} deaths: {string.Join(", ", years[i].Deaths)}");

        Assert.All(years, y => Assert.True(y.Raids >= 3, $"threats should come: {y.Raids} raids"));
        Assert.All(years, y => Assert.True(y.Deaths.Count > 0 || y.Destroyed > 0, "threats should hurt"));
        Assert.All(years, y => Assert.True(y.People >= 15, $"population {y.People}"));
        Assert.All(years, y => Assert.True(y.Food > 0, "food stock must not run out"));
        Assert.True(Middle(y => y.Deaths.Count) <= 8, $"usual deaths {Middle(y => y.Deaths.Count)}");
        Assert.True(Middle(y => y.People) >= 20, $"usual population {Middle(y => y.People)}");

        double Middle(Func<(int Raids, List<string> Deaths, int Destroyed, int People, double Food), int> of)
        {
            var sorted = years.Select(of).Order().ToList();
            return (sorted[(sorted.Count - 1) / 2] + sorted[sorted.Count / 2]) / 2.0;
        }
    }

    private static (int Raids, List<string> Deaths, int Destroyed, int People, double Food) YearOfThreats(ulong seed)
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, StartStock, seed: seed);
        var w = f.World;
        w.ThreatsEnabled = true;
        var places = w.Buildings.ToDictionary(b => b.Id, b => (b.Position, b.Rotation));
        var deaths = new List<string>();
        var destroyed = 0;
        f.Sim.Events.Subscribe<BuildingPlaced>(e => places[e.Building.Id] = (e.Building.Position, e.Building.Rotation));
        f.Sim.Events.Subscribe<SettlerDied>(e => deaths.Add($"day {w.Day}: {e.Cause}"));
        f.Sim.Events.Subscribe<BuildingDestroyed>(e =>
        {
            destroyed++;
            if (places.TryGetValue(e.Id, out var at)) f.Sim.Enqueue(new PlaceBuildingCommand(e.DefId, at.Position, at.Rotation));
        });
        f.RunDays(w.Defs.Calendar.DaysPerYear, () => { });
        return (w.EventLog.Count(e => w.Defs.Threats.Events.Any(d => d.Id == e.EventId && d.Kind == ThreatKind.Raid)), deaths, destroyed, w.SettlerCount, w.StockValueFor("food"));
    }

    [Fact]
    public void RemovingFieldsInSummerCausesFamineBeforeTheNextHarvest()
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, StartStock);
        var days = f.World.Defs.Seasons.Select(s => s.Days).ToList();
        var summerMiddle = days[0] + days[1] / 2;
        f.RunDays(summerMiddle, () => Report(f));
        Assert.Equal("summer", f.World.Season.Id);
        Assert.False(f.World.Famine);

        foreach (var field in f.Fields) f.Sim.Enqueue(new DemolishBuildingCommand(field));
        // No more grain: the stock carries the village a while, but not until next year's harvest,
        // and the food outlook says so at once.
        f.RunDays(1);
        var outlook = FoodOutlookRules.Of(f.World);
        Assert.True(outlook.Missing > 0, "the outlook must warn");
        var foretold = f.World.Day + outlook.RunsOutIn!.Value;
        var famineDay = -1L;
        f.RunDays(f.World.Defs.Calendar.DaysPerYear + 12 - summerMiddle - 1, () =>
        {
            Report(f);
            if (f.World.Famine && famineDay < 0) famineDay = f.World.Day;
        });
        Assert.True(famineDay >= 0, "famine must start once the fields are gone");
        output.WriteLine($"famine on day {famineDay}, foretold for day {foretold}");
        Assert.InRange(famineDay, foretold - 6, foretold + 6);
        // Give hunger a few days to tell (when famine starts depends on the weather of the year).
        var hurtBy = famineDay + 4;
        if (f.World.Day < hurtBy) f.RunDays((int)(hurtBy - f.World.Day), () => Report(f));
        Assert.True(f.World.Stats.TotalDeaths > 0 || f.World.Settlers.Average(s => s.Health) < 0.5,
            "hunger must hurt the settlers");
    }
}
