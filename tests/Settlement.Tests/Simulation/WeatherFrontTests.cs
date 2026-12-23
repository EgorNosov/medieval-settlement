using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Weather fronts (redesign R10b): persistence, gradual changes, strength, wind, fog, saves.</summary>
public class WeatherFrontTests
{
    private static DefDatabase D => TestData.Defs;
    private static int Weather(string id) => D.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i;
    private static int Season(string id) => D.Seasons.Select((s, i) => (s, i)).First(x => x.s.Id == id).i;
    private const double Dt = 0.1;
    private static long TicksPerDay => ClimateSystem.TicksPerDay(D, Dt);

    /// <summary>Only the climate of a bare world, run at the given ticks (calendar kept by hand).</summary>
    private sealed class ClimateRun(ulong seed)
    {
        public GameWorld World { get; } = new(D, TestData.FlatWorld(10).Map, seed);
        private readonly ClimateSystem _system = new();
        private readonly EventBus _bus = new();
        private bool _listening;
        public List<WeatherChanged> Changes { get; } = [];
        public ClimateState C => World.Climate;

        public void At(long tick)
        {
            if (!_listening) { _bus.Subscribe<WeatherChanged>(Changes.Add); _listening = true; }
            World.Day = tick / TicksPerDay;
            _system.Tick(new SimContext(World, _bus, tick, Dt));
            _bus.Flush();
        }

        /// <summary>Weather at the end of each day (and the morning of each), for many days.</summary>
        public List<(long Day, WeatherSpell Morning, WeatherSpell Evening)> Days(int days)
        {
            var list = new List<(long, WeatherSpell, WeatherSpell)>();
            for (long d = 0; d < days; d++)
            {
                At(d * TicksPerDay);
                var morning = C.Current;
                At((d + 1) * TicksPerDay - 1);
                list.Add((d, morning, C.Current));
            }
            return list;
        }
    }

    [Fact]
    public void FrontsAreTheSameForTheSameSeedAndDifferForAnother()
    {
        var a = new ClimateRun(777).Days(200);
        Assert.Equal(a, new ClimateRun(777).Days(200));
        Assert.NotEqual(a.Select(x => x.Evening.Weather), new ClimateRun(778).Days(200).Select(x => x.Evening.Weather));
    }

    [Fact]
    public void WeatherLastsForDaysAndEverySeasonGetsOnlyItsOwnWeather()
    {
        var years = 40;
        var run = new ClimateRun(42);
        var days = run.Days(D.Calendar.DaysPerYear * years);
        // Fronts: today is like yesterday far more often than independent days would be.
        var same = days.Zip(days.Skip(1)).Count(p => p.First.Evening.Weather == p.Second.Evening.Weather) / (double)(days.Count - 1);
        Assert.True(same > 0.45, $"same weather as yesterday on {same:P0} of days");
        var spells = 1 + days.Zip(days.Skip(1)).Count(p => p.First.Evening.Weather != p.Second.Evening.Weather);
        Assert.InRange(days.Count / (double)spells, 1.6, 4);

        foreach (var (day, morning, evening) in days)
        {
            var season = D.SeasonIndexOfDay(day);
            Assert.True(D.WeatherPossible(evening.Weather, season), $"day {day}: {D.Weather[evening.Weather].Id} in {D.Seasons[season].Id}");
            Assert.Null(D.Weather[evening.Weather].Until); // fog never lasts into the evening
        }
        // Each season's share of each weather stays near its chance in climate.json: fronts change
        // how long a weather lasts, not how common it is (only "next" weights and fog shift it a little).
        foreach (var season in D.Seasons)
        {
            var inSeason = days.Where(x => D.SeasonIndexOfDay(x.Day) == Season(season.Id)).ToList();
            var total = D.Weather.Sum(w => w.Chance.GetValueOrDefault(season.Id));
            foreach (var w in D.Weather.Where(w => w.Until is null && w.Chance.GetValueOrDefault(season.Id) > 0.1))
            {
                var share = inSeason.Count(x => x.Evening.Weather == Weather(w.Id)) / (double)inSeason.Count;
                var expected = w.Chance[season.Id] / total;
                Assert.InRange(share, expected * 0.55, expected * 1.6);
            }
        }
        // And the new weathers do come.
        foreach (var id in new[] { "fog", "thunder", "blizzard" })
            Assert.Contains(run.Changes, x => x.Weather == Weather(id));
    }

    [Fact]
    public void AChangeComesInGraduallyOverTheTransitionAndEffectsFollowIt()
    {
        var run = new ClimateRun(7);
        // Find a day with a change planned for later.
        long day = 0;
        for (; day < 400; day++)
        {
            run.At(day * TicksPerDay);
            if (run.C.Next is { } n && D.Weather[n.Weather].WalkSpeed != D.Weather[run.C.To.Weather].WalkSpeed) break;
        }
        Assert.True(day < 400);
        var start = run.C.NextStart;
        var next = run.C.Next!.Value;
        var oldWalk = run.World.WalkSpeedFactor;
        run.At(start - 1);
        Assert.Equal(oldWalk, run.World.WalkSpeedFactor, 12);
        run.At(start);
        Assert.Equal(next.Weather, run.C.Weather); // "it is starting to rain"
        Assert.Equal(0, run.C.Blend);
        Assert.Contains(run.Changes, _ => true);
        var ticks = (long)Math.Round(D.Climate.Fronts.TransitionDays * TicksPerDay);
        run.At(start + ticks / 2);
        Assert.Equal(0.5, run.C.Blend, 2);
        var newWalk = 1 + (D.Weather[next.Weather].WalkSpeed - 1) * next.Intensity;
        Assert.Equal((oldWalk + newWalk) / 2, run.World.WalkSpeedFactor, 2);
        run.At(start + ticks);
        Assert.Equal(1, run.C.Blend);
        Assert.Equal(newWalk, run.World.WalkSpeedFactor, 12);
        // Planned within the day, finished before it ends.
        Assert.InRange(start - day * TicksPerDay, (long)(D.Climate.Fronts.ChangeWindow[0] * TicksPerDay) - 1, (long)(D.Climate.Fronts.ChangeWindow[1] * TicksPerDay) + 1);
    }

    [Fact]
    public void FogFormsAtDawnAndLiftsByItsHour()
    {
        var fog = Weather("fog");
        var until = D.Weather[fog].Until!.Value;
        var foggy = 0;
        for (ulong seed = 1; seed < 40 && foggy < 3; seed++)
        {
            var run = new ClimateRun(seed);
            for (long day = 0; day < 120; day++)
            {
                run.At(day * TicksPerDay);
                if (run.C.To.Weather != fog) continue;
                foggy++;
                Assert.Equal(day * TicksPerDay + (long)Math.Round(until * TicksPerDay), run.C.NextStart);
                Assert.Null(D.Weather[run.C.Next!.Value.Weather].Until);
                run.At(day * TicksPerDay + (long)Math.Round(until * TicksPerDay) / 2);
                Assert.True(run.World.Visibility < 1);
                run.At((day + 1) * TicksPerDay - 1);
                Assert.NotEqual(fog, run.C.Weather);
                Assert.Equal(1, run.World.Visibility, 12);
                break;
            }
        }
        Assert.True(foggy >= 3, $"{foggy} foggy mornings found");
    }

    [Fact]
    public void StrengthScalesTheEffectsAndWindStaysInTheWeathersRange()
    {
        var w = TestData.FlatWorld(10);
        var rain = Weather("rain");
        w.Climate.Hold(new WeatherSpell(rain, 0.5, 0, 0.3));
        Assert.Equal(1 + (D.Weather[rain].WalkSpeed - 1) * 0.5, w.WalkSpeedFactor, 12);
        Assert.Equal(D.Weather[rain].FireDamp * 0.5, w.FireDamp, 12);
        Assert.Equal(1 + (D.Weather[rain].Growth - 1) * 0.5, w.CropGrowthFactor / w.Season.Growth, 12);
        w.Climate.Hold(new WeatherSpell(rain, 1, 0, 0.3));
        Assert.Equal(D.Weather[rain].WalkSpeed, w.WalkSpeedFactor, 12);

        var days = new ClimateRun(5).Days(D.Calendar.DaysPerYear * 4);
        var turns = new List<double>();
        foreach (var (_, morning, evening) in days)
        {
            var def = D.Weather[evening.Weather];
            Assert.InRange(evening.Intensity, def.Intensity[0] - 1e-9, def.Intensity[1] + 1e-9);
            Assert.InRange(evening.Wind, def.Wind[0] - 1e-9, def.Wind[1] + 1e-9);
        }
        // Wind turns from front to front by at most the drift plus the return to the prevailing wind.
        var f = D.Climate.Fronts;
        foreach (var (a, b) in days.Zip(days.Skip(1)))
            turns.Add(Math.Abs(Math.IEEERemainder(b.Evening.WindAngle - a.Evening.WindAngle, Math.Tau)));
        Assert.True(turns.Max() <= Math.PI * (f.WindReturn + f.WindDrift / 180) + 1e-9);
        Assert.Contains(turns, t => t > 0.05); // it does turn
    }

    [Fact]
    public void WeatherIsTheSameAtAnyGameSpeedAndStandsStillOnPause()
    {
        var steps = new GameSimulation(D, 31);
        var fast = new GameSimulation(D, 31);
        var ticks = (int)(TicksPerDay * 2.5);
        for (var i = 0; i < ticks; i++) steps.StepOnce();
        fast.Clock.SetSpeed(3);
        while (fast.Clock.CurrentTick < ticks) fast.Update(Math.Min(1.5, (ticks - fast.Clock.CurrentTick) / 30.0));
        Assert.Equal(ticks, fast.Clock.CurrentTick);
        Assert.Equal(steps.World.Climate.Current, fast.World.Climate.Current);
        Assert.Equal(steps.World.Climate.Next, fast.World.Climate.Next);

        var before = fast.World.Climate.Current;
        fast.Clock.Pause();
        fast.Update(50);
        Assert.Equal(before, fast.World.Climate.Current);
    }

    [Fact]
    public void FrontsAreSavedMidChangeAndAFormat7SaveHoldsItsWeather()
    {
        var sim = new GameSimulation(D, 9);
        // Run to the middle of a change.
        for (var i = 0; i < TicksPerDay * 30 && sim.World.Climate.Blend is <= 0.2 or >= 0.8; i++) sim.StepOnce();
        var c = sim.World.Climate;
        Assert.InRange(c.Blend, 0.2, 0.8);
        var file = SaveFile.Write(sim);
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(file).Version);
        var loaded = SaveFile.Load(D, file);
        Assert.Equal(c.From, loaded.World.Climate.From);
        Assert.Equal(c.To, loaded.World.Climate.To);
        Assert.Equal(c.Blend, loaded.World.Climate.Blend, 12);
        Assert.Equal(c.Next, loaded.World.Climate.Next);
        // The loaded game goes on exactly like the original.
        for (var i = 0; i < TicksPerDay * 2; i++) { sim.StepOnce(); loaded.StepOnce(); }
        Assert.Equal(sim.World.Climate.Current, loaded.World.Climate.Current);
        Assert.Equal(sim.World.WalkSpeedFactor, loaded.World.WalkSpeedFactor, 12);

        // Format 7: the day's weather only; it holds at its middle strength.
        var v7 = SnowAndIceTests.Downgrade(SaveFile.Write(sim), 7, w =>
        {
            foreach (var k in new[] { "From", "To", "Next", "ChangeStart", "ChangeTicks", "NextStart" }) w["Climate"]!.AsObject().Remove(k);
            foreach (var k in new[] { "Intensity", "Wind", "WindAngle" }) w["Creative"]!.AsObject().Remove(k);
        });
        var old = SaveFile.Load(D, v7);
        var weather = sim.World.Climate.Weather;
        Assert.Equal(weather, old.World.Climate.Weather);
        Assert.Equal(1, old.World.Climate.Blend);
        Assert.Null(old.World.Climate.Next);
        Assert.Equal((D.Weather[weather].Intensity[0] + D.Weather[weather].Intensity[1]) / 2, old.World.Climate.Intensity, 12);
        for (var i = 0; i < TicksPerDay; i++) old.StepOnce(); // and goes on
        Assert.True(old.World.Day > sim.World.Day - 1);
    }

    [Fact]
    public void CreativeWeatherStrengthAndWindComeInQuickly()
    {
        var sim = new GameSimulation(D, 777, creative: true);
        sim.StepOnce();
        var thunder = Weather("thunder");
        sim.Enqueue(new SetSeasonCommand(Season("summer")));
        sim.Enqueue(new SetWeatherCommand(thunder));
        sim.Enqueue(new SetWeatherStrengthCommand(0.9));
        sim.Enqueue(new SetWindCommand(Math.PI / 2, 0.8));
        sim.StepOnce();
        var c = sim.World.Climate;
        Assert.Equal(thunder, c.Weather);
        Assert.True(c.Blend < 1);
        var seconds = D.Climate.Fronts.CreativeTransitionSeconds;
        for (var i = 0; i < seconds / Dt + 1; i++) sim.StepOnce();
        Assert.Equal(1, c.Blend);
        Assert.Equal(0.9, c.Intensity, 12);
        Assert.Equal(0.8, c.Wind, 9);
        Assert.Equal(Math.PI / 2, c.To.WindAngle, 9);
        // Next day: still the same.
        for (var i = 0; i < TicksPerDay; i++) sim.StepOnce();
        Assert.Equal(thunder, c.Weather);
        Assert.Equal(0.9, c.Intensity, 12);
        // Saved with the game.
        var loaded = SaveFile.Load(D, SaveFile.Write(sim));
        Assert.Equal(0.9, loaded.World.Creative.Intensity);
        Assert.Equal(0.8, loaded.World.Creative.Wind);
        // Back to the weather's own: the spell keeps going and the next front draws its own.
        sim.Enqueue(new SetWeatherStrengthCommand(null));
        sim.Enqueue(new SetWindCommand(null, null));
        sim.Enqueue(new SetWeatherCommand(null));
        for (var i = 0; i < TicksPerDay * 6; i++) sim.StepOnce();
        Assert.Null(sim.World.Creative.Intensity);

        // Not in an ordinary game, and not out of range.
        var ordinary = new GameSimulation(D, 777);
        var rejected = new List<CommandRejected>();
        ordinary.Events.Subscribe<CommandRejected>(rejected.Add);
        ordinary.Enqueue(new SetWeatherStrengthCommand(0.5));
        ordinary.Enqueue(new SetWindCommand(0, 0.5));
        ordinary.StepOnce();
        Assert.Equal(2, rejected.Count);
        sim.Enqueue(new SetWeatherStrengthCommand(0));
        sim.Enqueue(new SetWindCommand(0, 1.5));
        var bad = new List<CommandRejected>();
        sim.Events.Subscribe<CommandRejected>(bad.Add);
        sim.StepOnce();
        Assert.Equal(2, bad.Count);
    }

    [Fact]
    public void LightningComesWithThunderstormsNotWithStorms()
    {
        var w = TestData.FlatWorld(20);
        w.Day = 20;
        foreach (var b in new[] { "storehouse", "house" }) w.AddBuilding(b, new Settlement.Core.Geometry.Vec2(30 + w.Buildings.Count() * 15, 30), 0, complete: true);
        var lightning = D.Threats.Events.First(e => e.Id == "lightning");
        ClimateTests.SetClimate(w, "summer", "storm");
        Assert.False(EventSystem.CanHappen(w, lightning));
        ClimateTests.SetClimate(w, "summer", "thunder");
        Assert.True(EventSystem.CanHappen(w, lightning));
    }

    [Fact]
    public void FrontDataIsValidated()
    {
        var bad = Assert.Throws<DefValidationException>(() => TestData.With(s => s with
        {
            Climate = s.Climate with
            {
                Weather = s.Climate.Weather.Select(w => w.Id switch
                {
                    "rain" => w with { Persist = 1, Intensity = [0.8, 0.2], Next = new() { ["hail"] = 1 } },
                    "fog" => w with { Until = 1.2, Visibility = 0 },
                    "clear" => w with { Wind = [0.5] },
                    _ => w,
                }).ToList(),
                Fronts = s.Climate.Fronts with { ChangeWindow = [0.5, 0.95], CreativeTransitionSeconds = 0 },
            },
        }));
        foreach (var part in new[] { "persist", "intensity", "unknown weather 'hail'", "until", "visibility", "wind must", "changeWindow", "creativeTransitionSeconds" })
            Assert.Contains(bad.Errors, e => e.Contains(part));
    }
}
