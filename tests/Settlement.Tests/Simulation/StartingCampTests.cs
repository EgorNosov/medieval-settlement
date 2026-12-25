using System.Diagnostics;
using Settlement.Balance;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Stage 6 balance: can a player grow the real starting camp (8 settlers, a storehouse, a well and
/// a few days of food) on a generated map into a living village, and through the hungry spring after the
/// first winter? The scripted player of tools/Settlement.Balance places the usual buildings in the usual
/// order when the stock allows and answers what the top bar says about food.
/// </summary>
public class StartingCampTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(777UL, false)]
    [InlineData(2024UL, false)]
    [InlineData(777UL, true)]
    public void StartingCampGrowsIntoAVillageAndOutlivesTheFirstSpring(ulong seed, bool threats)
    {
        var sim = new GameSimulation(TestData.Defs, seed);
        var w = sim.World;
        w.ThreatsEnabled = threats;
        var player = new ScriptedPlayer(sim, PlayStyle.Careful);
        var deaths = new List<string>();
        sim.Events.Subscribe<SettlerDied>(e => deaths.Add($"day {w.Day}: {e.Cause}"));
        var famineDays = 0;

        var days = w.Defs.Calendar.DaysPerYear + 14; // until the second year's first harvest is in
        var clock = Stopwatch.StartNew();
        var ticksPerDay = (int)(w.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        for (var day = 0; day < days; day++)
        {
            player.Plan();
            for (var t = 0; t < ticksPerDay; t++) sim.StepOnce();
            var food = w.StockValueFor(w.Defs.NeedSettings.FoodNeed);
            if (w.Famine) famineDays++;
            output.WriteLine($"day {w.Day,2} {w.Season.Name,-6} pop {w.SettlerCount,2} food {food,6:0} wood {w.StockTotal("wood"),4} " +
                             $"stone {w.StockTotal("stone"),3} grain {w.StockTotal("grain"),4} bread {w.StockTotal("bread"),4} firewood {w.StockTotal("firewood"),4} " +
                             $"mood {(w.SettlerCount > 0 ? w.Settlers.Average(s => s.Mood) : 0):0.00} famine {w.Famine}");
        }
        // Profiling figures for docs/STATUS.md (printed, not asserted: they depend on the machine).
        var yearMs = clock.ElapsedMilliseconds;
        clock.Restart();
        var save = SaveFile.Write(sim);
        var writeMs = clock.ElapsedMilliseconds;
        clock.Restart();
        SaveFile.Load(TestData.Defs, save);
        output.WriteLine($"{days} days: {yearMs} ms ({yearMs * 1000.0 / (ticksPerDay * days):0.0} us/tick); " +
                         $"save {save.Length / 1024.0:0.0} KB, write {writeMs} ms, load {clock.ElapsedMilliseconds} ms");
        output.WriteLine(string.Join("\n", player.Log));
        output.WriteLine(string.Join("\n", deaths));
        foreach (var e in w.EventLog) output.WriteLine($"day {e.Day}: {e.Text}");
        Assert.True(w.SettlerCount >= 20, $"population {w.SettlerCount}");
        // With threats one map tells little (1 to 18 deaths on 24 maps): CarefulPlayerTests judges the usual toll over several.
        if (!threats) Assert.True(deaths.Count <= 1, string.Join(", ", deaths));
        // Robbers empty the stores of an unguarded village: a hungry day or two happens on every fourth map, a death from hunger must not.
        if (threats) Assert.DoesNotContain(deaths, d => d.EndsWith(": food"));
        else Assert.True(famineDays == 0, $"{famineDays} famine days");
        Assert.True(w.StockValueFor(w.Defs.NeedSettings.FoodNeed) > 0, "food ran out before the new harvest");
    }
}
