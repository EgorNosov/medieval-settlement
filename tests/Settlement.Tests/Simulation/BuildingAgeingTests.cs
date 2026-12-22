using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;
using Xunit.Abstractions;

namespace Settlement.Tests.Simulation;

/// <summary>
/// Redesign stage R9: how a village ages over the years with the data's soft wear. Without repair
/// (every building set to "off") this measures the schedule of neglect: when buildings become worn,
/// when decay starts and when the first one falls. With repair (stage R9c) the same village must
/// stay whole, and repairs must not swallow too much of the labour or the materials.
/// </summary>
public class BuildingAgeingTests(ITestOutputHelper output)
{
    /// <summary>With storms (stage R10c) neglect costs buildings sooner, but not in the first year.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutRepairAVillageWearsOnScheduleAndNothingFallsBeforeItsTime(bool storms)
    {
        var f = new SettlementFixture(settlers: 24, houses: 8, SettlementYearTests.StartStock, defs: storms ? null : TestData.NoStorms);
        var w = f.World;
        var defs = w.Defs;
        foreach (var b in w.Buildings) w.GetState(b.Id)!.RepairPriority = RepairPriority.Off;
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
                    $"; average wear {w.Buildings.Average(b => w.GetState(b.Id)!.Wear):0.00}; fallen {destroyed.Count(d => d.Cause == BuildingDestroyed.Decay)}; " +
                    $"settlers {w.Settlers.Count()}, bread {w.StockTotal("bread")}, grain {w.StockTotal("grain")}, firewood {w.StockTotal("firewood")}");
        });
        output.WriteLine($"first worn on day {firstWorn}, first damaged on day {firstDamaged}; fallen: " +
            string.Join(", ", destroyed.Select(d => $"{d.Def} day {d.Day} ({d.Cause})")));

        // Worn no sooner than the data allows (wornAt of the fastest-wearing type at the fastest season).
        Assert.True(firstWorn >= defs.Condition.WornAt * shortest / fastest - 1, $"first worn on day {firstWorn}");
        if (storms)
        {
            Assert.DoesNotContain(destroyed, d => d.Day <= defs.Calendar.DaysPerYear);
            // Storms harm worn buildings well before decay alone would (about day 100).
            Assert.InRange(firstDamaged, firstWorn + 1, 2 * defs.Calendar.DaysPerYear);
            return;
        }
        // Nothing falls to decay before it is worn out and then decays to nothing.
        var earliestFall = shortest / fastest + 1 / defs.Condition.DecayPerDay;
        Assert.All(destroyed.Where(d => d.Cause == BuildingDestroyed.Decay), d => Assert.True(d.Day >= earliestFall - 1, $"{d.Def} fell on day {d.Day}"));
        // Within the first two years no building has fallen to decay.
        Assert.DoesNotContain(destroyed, d => d.Cause == BuildingDestroyed.Decay && d.Day <= 2 * defs.Calendar.DaysPerYear);
    }

    [Fact]
    public void WithRepairAVillageStaysWholeAndRepairsTakeLittleLabour()
    {
        // The same village plus a quarry on stone hills: stone buildings are repaired with stone.
        var f = new SettlementFixture(settlers: 24, houses: 8, SettlementYearTests.StartStock, v =>
        {
            var world = v.World;
            TestData.Paint(world, "rock", 30, 74, 49, 79);
            var stone = world.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "stone").i;
            for (var y = 74; y < 80; y++)
            for (var x = 30; x < 50; x++)
                world.Map.Deposits.Set(x, y, stone, 40);
            world.RefreshNavigation();
            v.PlaceAt("quarry", new Vec2(110, 153));
        });
        var w = f.World;
        var defs = w.Defs;
        // Farmers sow whatever the stock: with the default stock limit this test village can miss its
        // spring sowing in year 3 and starve, with or without repairs (pre-existing, docs/STATUS.md).
        foreach (var farm in f.Farms) w.GetState(farm)!.StockLimit = null;
        var destroyed = new List<(long Day, string Def, string Cause)>();
        int repairs = 0, started = 0;
        var materials = new SortedDictionary<string, int>(StringComparer.Ordinal);
        using var _ = f.Sim.Events.Subscribe<BuildingDestroyed>(e => destroyed.Add((w.Day, e.DefId, e.Cause)));
        using var __ = f.Sim.Events.Subscribe<RepairStarted>(e =>
        {
            started++;
            foreach (var (res, n) in w.GetState(e.Id)!.Repair!.Required) materials[res] = materials.GetValueOrDefault(res) + n;
        });
        using var ___ = f.Sim.Events.Subscribe<BuildingRepaired>(_ => repairs++);

        long samples = 0, onRepair = 0, onBuilding = 0;
        var worst = (Damaged: 0, Day: 0L);
        var years = 3;
        var ticksPerDay = (int)Math.Round(defs.Calendar.SecondsPerDay * f.Sim.Clock.TicksPerSecond);
        for (var i = 1; i <= years * defs.Calendar.DaysPerYear * ticksPerDay; i++)
        {
            f.Sim.StepOnce();
            if (i % 10 == 0)
            {
                foreach (var s in w.Settlers)
                {
                    samples++;
                    var site = s.Reservations.FirstOrDefault(r => r.Kind is ReservationKind.SiteDelivery or ReservationKind.SiteBuilder)?.Building;
                    if (site is not { } id || w.GetState(id) is not { } st) continue;
                    if (st.Site is null && st.Upgrade is null && st.Repair is not null) onRepair++;
                    else onBuilding++;
                }
            }
            if (i % ticksPerDay != 0) continue;
            var counts = w.Buildings.GroupBy(b => w.ConditionOf(b.Id)).ToDictionary(g => g.Key, g => g.Count());
            var damaged = counts.GetValueOrDefault(BuildingCondition.Damaged);
            if (damaged > worst.Damaged) worst = (damaged, w.Day);
            if (w.Day % 12 == 0)
                output.WriteLine($"day {w.Day,3} {w.Season.Id,-6}: {w.BuildingCount} buildings — " +
                    string.Join(", ", Enum.GetValues<BuildingCondition>().Select(c => $"{c} {counts.GetValueOrDefault(c)}")) +
                    $"; average wear {w.Buildings.Average(b => w.GetState(b.Id)!.Wear):0.00}; repairs open {w.Buildings.Count(b => w.GetState(b.Id)!.Repair is not null)} " +
                    $"(waiting for materials {w.Buildings.Count(b => w.GetState(b.Id)!.Repair is { AllDelivered: false })}), done {repairs}; " +
                    $"stock wood {w.StockTotal("wood")}, stone {w.StockTotal("stone")}; settlers {w.Settlers.Count()}");
        }
        var share = (double)onRepair / samples;
        output.WriteLine($"{started} repairs started, {repairs} finished in {years} years; materials {string.Join(", ", materials.Select(kv => $"{kv.Key} {kv.Value}"))}; " +
            $"labour on repairs {share:P1} of settler time (other building {(double)onBuilding / samples:P1}); most damaged at once {worst.Damaged} (day {worst.Day}); " +
            $"fallen: {string.Join(", ", destroyed.Select(d => $"{d.Def} day {d.Day} ({d.Cause})"))}");

        // Repaired in time: nothing decays, nothing even becomes damaged from wear.
        Assert.DoesNotContain(destroyed, d => d.Cause == BuildingDestroyed.Decay);
        Assert.Equal(0, worst.Damaged);
        Assert.True(repairs > 0);
        Assert.True(share < 0.05, $"repairs took {share:P1} of the settlers' time");
    }
}
