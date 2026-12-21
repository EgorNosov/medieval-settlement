using Settlement.Simulation.Buildings;
using Settlement.Simulation.Threats;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Redesign stage R9b: how a village ages over the years with the data's soft wear. Builders do
/// not repair yet (stage R9c), so this measures the schedule of neglect: when buildings become worn,
/// when decay starts and when the first one falls. With repair (R9c) the same village must stay whole.
/// </summary>
public class BuildingAgeingTests(ITestOutputHelper output)
{
    [Fact]
    public void WithoutRepairAVillageWearsOnScheduleAndNothingFallsBeforeItsTime()
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, SettlementYearTests.StartStock);
        var w = f.World;
        var defs = w.Defs;
        var fastest = defs.Seasons.Max(s => s.Wear);
        var shortest = w.Buildings.Select(b => defs.WearDaysOf(defs.Building(b.DefId))).Where(d => d > 0).Min();
        var destroyed = new List<(long Day, string Def, string Cause)>();
        using var _ = f.Sim.Events.Subscribe<BuildingDestroyed>(e => destroyed.Add((w.Day, e.DefId, e.Cause)));
        long firstWorn = -1, firstDamaged = -1;
        var years = 3;
        f.RunDays(years * defs.Calendar.DaysPerYear, () =>
        {
            var counts = w.Buildings.GroupBy(b => w.ConditionOf(b.Id)).ToDictionary(g => g.Key, g => g.Count());
            if (firstWorn < 0 && counts.GetValueOrDefault(BuildingCondition.Worn) > 0) firstWorn = w.Day;
            if (firstDamaged < 0 && counts.GetValueOrDefault(BuildingCondition.Damaged) > 0) firstDamaged = w.Day;
            if (w.Day % 12 == 0)
                output.WriteLine($"day {w.Day,3} {w.Season.Id,-6}: {w.BuildingCount} buildings — " +
                    string.Join(", ", Enum.GetValues<BuildingCondition>().Select(c => $"{c} {counts.GetValueOrDefault(c)}")) +
                    $"; average wear {w.Buildings.Average(b => w.GetState(b.Id)!.Wear):0.00}; fallen {destroyed.Count(d => d.Cause == BuildingDestroyed.Decay)}");
        });
        output.WriteLine($"first worn on day {firstWorn}, first damaged on day {firstDamaged}; fallen: " +
            string.Join(", ", destroyed.Select(d => $"{d.Def} day {d.Day} ({d.Cause})")));

        // Worn no sooner than the data allows (wornAt of the fastest-wearing type at the fastest season).
        Assert.True(firstWorn >= defs.Condition.WornAt * shortest / fastest - 1, $"first worn on day {firstWorn}");
        // Nothing falls to decay before it is worn out and then decays to nothing.
        var earliestFall = shortest / fastest + 1 / defs.Condition.DecayPerDay;
        Assert.All(destroyed.Where(d => d.Cause == BuildingDestroyed.Decay), d => Assert.True(d.Day >= earliestFall - 1, $"{d.Def} fell on day {d.Day}"));
        // Within the first two years no building has fallen to decay.
        Assert.DoesNotContain(destroyed, d => d.Cause == BuildingDestroyed.Decay && d.Day <= 2 * defs.Calendar.DaysPerYear);
    }
}
