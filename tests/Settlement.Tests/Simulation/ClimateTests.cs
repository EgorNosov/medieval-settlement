using Settlement.Core.Geometry;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Systems;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Seasons, daily weather and their effects (stage 4).</summary>
public class ClimateTests
{
    private static int Season(string id) => TestData.Defs.Seasons.Select((s, i) => (s, i)).First(x => x.s.Id == id).i;
    private static int Weather(string id) => TestData.Defs.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i;

    /// <summary>Fixes season and weather for the rest of the current day.</summary>
    internal static void SetClimate(GameWorld w, string season, string weather = "clear")
    {
        w.Climate.Season = Season(season);
        w.Climate.Hold(new WeatherSpell(Weather(weather), 1, 0, 0)); // at full strength
        w.Climate.WeatherDay = w.Day;
    }

    [Fact]
    public void SeasonsSplitTheYearInCalendarOrder()
    {
        var d = TestData.Defs;
        Assert.Equal(d.Calendar.DaysPerYear, d.Seasons.Sum(s => s.Days));
        Assert.Equal(["spring", "summer", "autumn", "winter"], d.Seasons.Select(s => s.Id));
        Assert.Equal(0, d.SeasonIndexOfDay(0));
        Assert.Equal(1, d.SeasonIndexOfDay(d.Seasons[0].Days));
        Assert.Equal(3, d.SeasonIndexOfDay(d.Calendar.DaysPerYear - 1));
        Assert.Equal(0, d.SeasonIndexOfDay(d.Calendar.DaysPerYear)); // next year
    }

    [Fact]
    public void WeatherIsDeterministicAndOnlyFromTheSeasonsChances()
    {
        var d = TestData.Defs;
        var winter = Season("winter");
        var draws = Enumerable.Range(0, 300).Select(day => ClimateSystem.DrawWeather(d, 42, day, winter)).ToList();
        Assert.Equal(draws, Enumerable.Range(0, 300).Select(day => ClimateSystem.DrawWeather(d, 42, day, winter)));
        Assert.NotEqual(draws, Enumerable.Range(0, 300).Select(day => ClimateSystem.DrawWeather(d, 43, day, winter)));
        // Heat never happens in winter; snow does.
        Assert.DoesNotContain(Weather("heat"), draws);
        Assert.Contains(Weather("snow"), draws);
        // Roughly the configured share (30 % snow).
        var snowShare = draws.Count(x => x == Weather("snow")) / 300.0;
        Assert.InRange(snowShare, 0.18, 0.42);
    }

    [Fact]
    public void ClimateFollowsTheCalendarAndPublishesChanges()
    {
        var sim = new GameSimulation(TestData.FlatWorld(20));
        var seasons = new List<SeasonChanged>();
        var weather = new List<WeatherChanged>();
        sim.Events.Subscribe<SeasonChanged>(seasons.Add);
        sim.Events.Subscribe<WeatherChanged>(weather.Add);
        var ticksPerDay = (int)(sim.World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        var springDays = sim.World.Defs.Seasons[0].Days;

        sim.StepOnce();
        Assert.Equal("spring", sim.World.Season.Id);
        for (var i = 0; i < springDays * ticksPerDay; i++) sim.StepOnce();
        Assert.Equal("summer", sim.World.Season.Id);
        Assert.Equal([0, 1], seasons.Select(s => s.Season));
        Assert.NotEmpty(weather);
        Assert.Equal(sim.World.Day, sim.World.Climate.WeatherDay);
    }

    [Fact]
    public void WinterAndFrostMakeSettlersColderFaster()
    {
        double WarmthLost(string season, string weather)
        {
            var world = TestData.FlatWorld(20);
            var sim = new GameSimulation(world);
            var s = world.AddSettler("human", new Vec2(20, 20));
            SetClimate(world, season, weather);
            var warmth = world.Defs.NeedIndex("warmth");
            for (var i = 0; i < 300; i++) sim.StepOnce(); // 30 s, well within the day
            return 1 - s.Needs[warmth];
        }
        var spring = WarmthLost("spring", "clear");
        var winter = WarmthLost("winter", "clear");
        var winterFrost = WarmthLost("winter", "frost");
        Assert.True(spring > 0);
        Assert.Equal(2.0, winter / spring, 1);
        Assert.True(winterFrost > winter * 1.2, $"frost {winterFrost} vs winter {winter}");
    }

    [Fact]
    public void StormSlowsWalking()
    {
        double TimeToWalk(string weather)
        {
            var world = TestData.FlatWorld(60);
            var sim = new GameSimulation(world);
            var house = world.AddBuilding("house", new Vec2(100, 100), 0, complete: true).Id;
            var s = world.AddSettler("human", new Vec2(10, 10));
            SetClimate(world, "summer", weather);
            var target = world.AccessPoint(house)!.Value;
            var ticks = 0;
            while (s.Position.DistanceTo(target) > 0.5 && ticks < 3000) { sim.StepOnce(); ticks++; }
            Assert.True(ticks < 3000, "settler never got home");
            return ticks;
        }
        var clear = TimeToWalk("clear");
        var storm = TimeToWalk("storm");
        Assert.InRange(storm / clear, 1.3, 1.5); // walkSpeed 0.7
    }

    [Fact]
    public void BerriesCannotBeGatheredInWinter()
    {
        var f = new EconomyFixture(settlers: 2, wood: 0, stone: 0, forest: false);
        var berries = f.World.Defs.Resources.Select((r, i) => (r, i)).First(x => x.r.Id == "berries").i;
        for (var y = 25; y < 35; y++)
        for (var x = 40; x < 45; x++)
            f.World.Map.Deposits.Set(x, y, berries, 10);
        var gatherer = f.World.AddBuilding("gatherer", new Vec2(70, 60), 0, complete: true).Id;
        SetClimate(f.World, "winter");

        f.Run(60);
        Assert.Equal(WorkStatus.OutOfSeason, f.World.GetState(gatherer)!.Status);
        Assert.Equal(0, f.World.Stats.TotalProduced("berries"));
        Assert.True(f.World.GetState(gatherer)!.Workers.Count <= 1, "an idle season frees the workers");

        SetClimate(f.World, "spring");
        f.RunUntil(() => f.World.Stats.TotalProduced("berries") > 0, 120);
    }
}
