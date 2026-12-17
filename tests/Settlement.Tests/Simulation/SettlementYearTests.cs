using Settlement.Simulation.Commands;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Stage 3 acceptance: a village of 20–50 settlers lives a full game year without player input,
/// and running out of farms causes famine.
/// </summary>
public class SettlementYearTests(ITestOutputHelper output)
{
    internal static readonly Dictionary<string, int> StartStock = new()
    {
        ["wood"] = 150, ["stone"] = 40, ["bread"] = 60, ["grain"] = 30, ["firewood"] = 40,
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
            $" | deaths {w.Stats.TotalDeaths} famine {w.Famine} starving {w.Settlers.Count(s => s.Needs[food] <= 0)}");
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
    public void VillageLivesAYearWithoutIntervention()
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, StartStock);
        var minPopulation = int.MaxValue;
        var maxPopulation = 0;
        var famineDays = 0;
        f.RunDays(f.World.Defs.Calendar.DaysPerYear, () =>
        {
            Report(f);
            minPopulation = Math.Min(minPopulation, f.World.SettlerCount);
            maxPopulation = Math.Max(maxPopulation, f.World.SettlerCount);
            if (f.World.Famine) famineDays++;
        });

        var w = f.World;
        Assert.True(w.Day >= w.Defs.Calendar.DaysPerYear, $"only {w.Day} days passed");
        Assert.InRange(minPopulation, 20, 50);
        Assert.InRange(maxPopulation, 20, 50);
        Assert.Equal(0, w.Stats.TotalDeaths);
        Assert.Equal(0, famineDays);
        Assert.True(w.Settlers.Average(s => s.Health) > 0.9, "settlers should be healthy");
        Assert.True(w.Settlers.Average(s => s.Mood) > 0.6, $"mood {w.Settlers.Average(s => s.Mood):0.00}");
        Assert.True(w.StockValueFor("food") > 0, "food stock must not run out");
    }

    [Fact]
    public void RemovingFarmsCausesFamine()
    {
        var f = new SettlementFixture(settlers: 24, houses: 6, StartStock);
        f.RunDays(5, () => Report(f));
        Assert.False(f.World.Famine);

        foreach (var farm in f.Farms) f.Sim.Enqueue(new DemolishBuildingCommand(farm));
        // Without grain there is no bread.
        var famineSeen = false;
        f.RunDays(40, () =>
        {
            Report(f);
            famineSeen |= f.World.Famine;
        });
        Assert.True(famineSeen, "famine must start once grain stops");
        Assert.True(f.World.Stats.TotalDeaths > 0 || f.World.Settlers.Average(s => s.Health) < 0.5,
            "hunger must hurt the settlers");
    }
}
