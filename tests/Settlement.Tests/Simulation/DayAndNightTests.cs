using System.Text.Json.Nodes;
using Settlement.Core.Defs;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;

namespace Settlement.Tests.Simulation;

/// <summary>Time of day, daylight, the creative time of day and home hearths (redesign stage R8).</summary>
public class DayAndNightTests
{
    private static DefDatabase D => TestData.Defs;
    private static int Season(string id) => D.Seasons.Select((s, i) => (s, i)).First(x => x.s.Id == id).i;
    private static double MiddleOf(string season) =>
        (D.SeasonStartDay(Season(season)) + D.Seasons[Season(season)].Days / 2.0) / D.Calendar.DaysPerYear;

    /// <summary>A creative game with two houses built at once and the season fixed at winter.</summary>
    private static GameSimulation Village()
    {
        var sim = new GameSimulation(D, 777, creative: true);
        sim.Enqueue(new SetSeasonCommand(Season("winter")));
        for (var k = 0; k < 2; k++)
        {
            sim.Enqueue(new PlaceBuildingCommand("house", FreeSpot(sim, "house"), 0));
            sim.StepOnce();
        }
        return sim;
    }

    private static Settlement.Core.Geometry.Vec2 FreeSpot(GameSimulation sim, string def)
    {
        var start = sim.World.Map.StartPosition;
        for (var r = 10; r < 80; r += 2)
        for (var a = 0; a < 16; a++)
        {
            var p = start + new Settlement.Core.Geometry.Vec2(Math.Cos(a * Math.PI / 8), Math.Sin(a * Math.PI / 8)) * r;
            if (sim.World.CheckBuildingPlacement(def, p, 0) == Settlement.Simulation.World.PlacementError.None) return p;
        }
        throw new InvalidOperationException("no room for " + def);
    }

    [Fact]
    public void TheDayStartsAtTheCalendarsHourAndTurnsOnceADay()
    {
        var day = D.Calendar.SecondsPerDay;
        Assert.Equal(D.Calendar.DayStart, D.DayPosition(0, 0), 9);
        Assert.Equal((D.Calendar.DayStart + 0.25) % 1, D.DayPosition(day / 4, 0), 9);
        Assert.Equal(D.DayPosition(123, 0), D.DayPosition(123 + day * 7, 0), 9);
        // Midnight comes once a day and the position never leaves 0..1.
        var wraps = 0;
        var last = D.DayPosition(0, 0);
        for (var t = 1.0; t <= day * 3; t += 1)
        {
            var p = D.DayPosition(t, 0);
            Assert.InRange(p, 0, 1);
            if (p < last) wraps++;
            last = p;
        }
        Assert.Equal(3, wraps);
    }

    [Fact]
    public void DaysAreLongInSummerShortInWinterAndChangeWithoutAJump()
    {
        foreach (var s in D.Seasons)
            Assert.Equal(s.Daylight, D.Daylight(MiddleOf(s.Id)), 9);
        Assert.True(D.Daylight(MiddleOf("summer")) > D.Daylight(MiddleOf("spring")));
        Assert.True(D.Daylight(MiddleOf("winter")) < D.Daylight(MiddleOf("autumn")));
        // Small steps through the year (and over its end) change the daylight a little at a time.
        var step = 1.0 / (D.Calendar.DaysPerYear * 50);
        for (var y = 0.0; y < 1.0; y += step)
            Assert.True(Math.Abs(D.Daylight(y + step) - D.Daylight(y)) < 0.002, $"jump at {y:0.0000}");
        Assert.Equal(D.Daylight(0.999999), D.Daylight(0), 4);
        // Sunrise and sunset sit around noon.
        var (rise, set) = D.SunTimes(MiddleOf("summer"));
        Assert.Equal(0.5, (rise + set) / 2, 9);
        Assert.Equal(D.Seasons[Season("summer")].Daylight, set - rise, 9);
    }

    [Fact]
    public void ACreativeTimeOfDayStandsStillAtItsPhaseOfTheSeason()
    {
        var y = MiddleOf("winter");
        var (rise, set) = D.SunTimes(y);
        var dawn = D.PhaseAt(DayPhase.Dawn, y);
        var dusk = D.PhaseAt(DayPhase.Dusk, y);
        Assert.InRange(dawn, rise, rise + 0.05);
        Assert.InRange(dusk, set - 0.05, set);
        Assert.InRange(D.PhaseAt(DayPhase.Day, y), rise + 0.05, set - 0.05);
        var night = D.PhaseAt(DayPhase.Night, y);
        Assert.True(night < rise || night > set);
        Assert.Equal(dusk, D.DayPosition(10, y, DayPhase.Dusk));
        Assert.Equal(dusk, D.DayPosition(9999, y, DayPhase.Dusk));

        var sim = new GameSimulation(D, 777, creative: true);
        sim.Enqueue(new SetTimeOfDayCommand(DayPhase.Night));
        sim.StepOnce();
        Assert.Equal(DayPhase.Night, sim.World.Creative.TimeOfDay);
        Assert.Equal(sim.World.DayPosition(0), sim.World.DayPosition(77));
        sim.Enqueue(new SetTimeOfDayCommand(null));
        sim.StepOnce();
        Assert.NotEqual(sim.World.DayPosition(0), sim.World.DayPosition(77));

        // An ordinary game refuses the creative tool.
        var normal = new GameSimulation(D, 777);
        normal.Enqueue(new SetTimeOfDayCommand(DayPhase.Night));
        normal.StepOnce();
        Assert.Null(normal.World.Creative.TimeOfDay);
    }

    [Fact]
    public void FuelUsedAtHomeKeepsItsHearthBurningAndNothingElseDependsOnIt()
    {
        // Two games from one seed (a creative village with houses, in winter); in one the hearths
        // are put out after every tick: if anything in the game read them, the two would part.
        var lit = Village();
        var cold = Village();
        var ticks = (int)(D.Calendar.SecondsPerDay * lit.Clock.TicksPerSecond * 3);
        var everLit = new HashSet<int>();
        for (var i = 0; i < ticks; i++)
        {
            lit.StepOnce();
            cold.StepOnce();
            foreach (var b in lit.World.Buildings)
                if (lit.World.HearthBurns(b.Id, lit.Clock.CurrentTick))
                    everLit.Add(b.Id.Value);
            foreach (var b in cold.World.Buildings)
                cold.World.GetState(b.Id)!.HearthUntil = 0;
        }
        Assert.NotEmpty(everLit);
        // Only homes burn fuel, and only for the resource's burn time.
        var burn = (long)Math.Ceiling(D.Resources.First(r => r.Id == "firewood").BurnDays * D.Calendar.SecondsPerDay * lit.Clock.TicksPerSecond);
        foreach (var id in everLit)
        {
            var state = lit.World.GetState(new(id))!;
            Assert.NotEmpty(state.Residents);
            Assert.InRange(state.HearthUntil, 1, lit.Clock.CurrentTick + burn);
        }
        static string WithoutHearths(GameSimulation sim)
        {
            var model = JsonNode.Parse(SaveFile.ToJson(Snapshot.Capture(sim)))!.AsObject();
            foreach (var b in model["World"]!["Buildings"]!.AsArray()) b!.AsObject().Remove("HearthUntil");
            return model.ToJsonString();
        }
        Assert.Equal(WithoutHearths(lit), WithoutHearths(cold));
    }

    [Fact]
    public void TheTimeOfDayAndHearthsAreSavedAndAFormat5SaveLoads()
    {
        var sim = new GameSimulation(D, 777, creative: true);
        sim.Enqueue(new SetTimeOfDayCommand(DayPhase.Dusk));
        sim.StepOnce();
        var house = sim.World.Buildings.First();
        sim.World.GetState(house.Id)!.HearthUntil = 4321;

        var file = SaveFile.Write(sim);
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(file).Version);
        var loaded = SaveFile.Load(D, file);
        Assert.Equal(DayPhase.Dusk, loaded.World.Creative.TimeOfDay);
        Assert.Equal(4321, loaded.World.GetState(house.Id)!.HearthUntil);
        var again = SaveFile.Load(D, SaveFile.Write(loaded));
        Assert.Equal(DayPhase.Dusk, again.World.Creative.TimeOfDay);
        Assert.Equal(4321, again.World.GetState(house.Id)!.HearthUntil);

        // Format 5 had neither: the clock is followed and the hearths are cold.
        var v5 = SnowAndIceTests.Downgrade(file, 5, w =>
        {
            w["Creative"]!.AsObject().Remove("TimeOfDay");
            foreach (var b in w["Buildings"]!.AsArray()) b!.AsObject().Remove("HearthUntil");
        });
        var migrated = SaveFile.Load(D, v5);
        Assert.Null(migrated.World.Creative.TimeOfDay);
        Assert.All(migrated.World.Buildings, b => Assert.Equal(0, migrated.World.GetState(b.Id)!.HearthUntil));
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(SaveFile.Write(migrated)).Version);
    }
}
