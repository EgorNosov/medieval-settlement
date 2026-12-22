using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Settlement.Simulation.Climate;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Creative;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Systems;

namespace Settlement.Tests.Simulation;

/// <summary>Snow cover, ice and the position in the year (redesign stage R7).</summary>
public class SnowAndIceTests
{
    private static int Season(string id) => TestData.Defs.Seasons.Select((s, i) => (s, i)).First(x => x.s.Id == id).i;
    private static int Weather(string id) => TestData.Defs.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i;
    private static long DayOf(string season, int dayInSeason) => TestData.Defs.SeasonStartDay(Season(season)) + dayInSeason;

    private static ClimateState Replayed(ulong seed, long day)
    {
        var c = new ClimateState();
        ClimateSystem.Replay(TestData.Defs, seed, c, day, new CreativeState());
        return c;
    }

    /// <summary>Lives the calendar day by day (each day's climate applied once), skipping the hours between.</summary>
    private static void LiveToDay(GameSimulation sim, long day)
    {
        var ticksPerDay = (long)(sim.World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        while (sim.World.Day < day)
        {
            sim.Clock.RestoreTick((sim.World.Day + 1) * ticksPerDay);
            sim.StepOnce();
        }
    }

    [Fact]
    public void YearPositionFollowsTheCalendarAndAFixedSeasonStandsAtItsMiddle()
    {
        var d = TestData.Defs;
        Assert.Equal(0, d.YearPosition(0, 0), 9);
        Assert.Equal(0.5 / d.Calendar.DaysPerYear, d.YearPosition(0, 0.5), 9);
        Assert.Equal(0.25, d.YearPosition(DayOf("summer", 0), 0), 9);
        Assert.Equal(0, d.YearPosition(d.Calendar.DaysPerYear, 0), 9); // next year starts over
        Assert.Equal(d.YearPosition(5, 0.3), d.YearPosition(5 + d.Calendar.DaysPerYear * 3, 0.3), 9);
        // Creative: the middle of the season, whatever the day.
        Assert.Equal((DayOf("winter", 0) + d.Seasons[Season("winter")].Days / 2.0) / d.Calendar.DaysPerYear,
            d.YearPosition(7, 0.9, Season("winter")), 9);
    }

    [Fact]
    public void SnowGathersOverWinterAndMeltsInSpringWhileSummerKeepsNone()
    {
        var lastWinter = DayOf("winter", 11);
        double winterSnow = 0, winterIce = 0;
        for (var seed = 1UL; seed <= 30; seed++)
        {
            var end = Replayed(seed, lastWinter);
            winterSnow += end.Snow;
            winterIce += end.Ice;
            Assert.Equal(0, Replayed(seed, DayOf("summer", 0)).Snow);
            Assert.Equal(0, Replayed(seed, DayOf("summer", 0)).Ice);
            Assert.True(Replayed(seed, DayOf("winter", 0) + TestData.Defs.Calendar.DaysPerYear).IceBefore <= 0.2); // autumn: a skin of ice at most
            // Spring melts: a week into spring no more than a sliver is left.
            Assert.True(Replayed(seed, DayOf("spring", 6) + TestData.Defs.Calendar.DaysPerYear).Snow <= Math.Max(0, end.Snow - 1.4) + 1e-9);
        }
        Assert.InRange(winterSnow / 30, 0.4, 1.0);
        Assert.InRange(winterIce / 30, 0.7, 1.0);
        // Gradual: no winter starts snowed in.
        Assert.True(Replayed(777, DayOf("winter", 0)).Snow <= 0.31);
    }

    [Fact]
    public void ClimateRunsTheSnowDayByDayAndSpreadsEachDaysChangeOverIt()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        sim.Enqueue(new SetSeasonCommand(Season("winter")));
        sim.Enqueue(new SetWeatherCommand(Weather("snow")));
        sim.Enqueue(new SetWeatherStrengthCommand(1)); // the data's numbers are those at full strength
        sim.StepOnce();
        var c = sim.World.Climate;
        var perDay = TestData.Defs.Seasons[Season("winter")].Snow + TestData.Defs.Weather[Weather("snow")].Snow;
        var start = c.SnowBefore;
        Assert.Equal(start + perDay, c.Snow, 9);
        Assert.Equal(start + perDay / 2, c.SnowAt(0.5), 9);
        LiveToDay(sim, sim.World.Day + 1);
        Assert.Equal(start + perDay, c.SnowBefore, 9);
        Assert.Equal(Math.Min(1, start + 2 * perDay), c.Snow, 9);
        // A creative change on the same day starts again from the morning's cover (no double count).
        sim.Enqueue(new SetWeatherCommand(Weather("clear")));
        sim.StepOnce();
        Assert.Equal(start + perDay + TestData.Defs.Seasons[Season("winter")].Snow, c.Snow, 9);
    }

    [Fact]
    public void ACreativeSnowCoverHoldsOnlyWhereSnowCanLie()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        var c = sim.World.Climate;
        sim.Enqueue(new SetSeasonCommand(Season("summer")));
        sim.Enqueue(new SetSnowCommand(0.7));
        sim.StepOnce();
        Assert.Equal(0.7, sim.World.Creative.Snow);
        Assert.False(TestData.Defs.SnowCanLie(Season("summer")));
        Assert.Equal(0, c.Snow); // no snow on a summer meadow
        sim.Enqueue(new SetSeasonCommand(Season("winter")));
        sim.StepOnce();
        Assert.Equal(0.7, c.Snow);
        Assert.Equal(0.7, c.SnowAt(0.3)); // fixed: no change over the day
        Assert.True(TestData.Defs.SnowCanLie(Season("spring")));
        // Back to the climate: it goes on from the cover that was shown.
        sim.Enqueue(new SetWeatherCommand(Weather("clear")));
        sim.Enqueue(new SetSnowCommand(null));
        sim.StepOnce();
        Assert.Equal(0.7 + TestData.Defs.Seasons[Season("winter")].Snow, c.Snow, 9);
        // Out of range, and not in an ordinary game.
        var rejected = new List<CommandRejected>();
        sim.Events.Subscribe<CommandRejected>(rejected.Add);
        sim.Enqueue(new SetSnowCommand(1.5));
        sim.StepOnce();
        var ordinary = new GameSimulation(TestData.Defs, 777);
        ordinary.Events.Subscribe<CommandRejected>(rejected.Add);
        ordinary.Enqueue(new SetSnowCommand(0.5));
        ordinary.StepOnce();
        Assert.Equal(2, rejected.Count);
        Assert.Null(ordinary.World.Creative.Snow);
    }

    [Fact]
    public void AFixedWeatherThatCannotHappenInTheSeasonWaitsForASeasonItFits()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        var heat = Weather("heat");
        Assert.False(TestData.Defs.WeatherPossible(heat, Season("winter")));
        sim.Enqueue(new SetSeasonCommand(Season("winter")));
        sim.Enqueue(new SetWeatherCommand(heat));
        sim.StepOnce();
        Assert.Equal(heat, sim.World.Creative.Weather); // the choice is kept…
        Assert.NotEqual(heat, sim.World.Climate.Weather); // …but no heat wave in winter
        Assert.True(TestData.Defs.WeatherPossible(sim.World.Climate.Weather, Season("winter")));
        sim.Enqueue(new SetSeasonCommand(Season("summer")));
        sim.StepOnce();
        Assert.Equal(heat, sim.World.Climate.Weather);
        // Every day of every season: the weather is one the season allows.
        for (var s = 0; s < TestData.Defs.Seasons.Count; s++)
        for (var w = 0; w < TestData.Defs.Weather.Count; w++)
        for (var day = 0; day < 20; day++)
            Assert.True(TestData.Defs.WeatherPossible(
                ClimateSystem.WeatherOf(TestData.Defs, 5, day, s, new CreativeState { Weather = w }), s));
    }

    [Fact]
    public void SnowAndIceDoNotChangeTheGame()
    {
        // Same seed, one game with deep snow and thick ice forced in: everything else stays the same.
        var plain = new GameSimulation(TestData.Defs, 777);
        var snowy = new GameSimulation(TestData.Defs, 777);
        var ticks = (int)(TestData.Defs.Calendar.SecondsPerDay * plain.Clock.TicksPerSecond * 1.5);
        for (var i = 0; i < ticks; i++)
        {
            var c = snowy.World.Climate;
            c.SnowBefore = c.Snow = 1;
            c.IceBefore = c.Ice = 1;
            plain.StepOnce();
            snowy.StepOnce();
        }
        static string WithoutClimate(GameSimulation sim)
        {
            var model = JsonNode.Parse(SaveFile.ToJson(Snapshot.Capture(sim)))!.AsObject();
            model["World"]!.AsObject().Remove("Climate");
            return model.ToJsonString();
        }
        Assert.Equal(WithoutClimate(plain), WithoutClimate(snowy));
        Assert.NotEqual(plain.World.Climate.Snow, snowy.World.Climate.Snow);
    }

    [Fact]
    public void SnowAndIceAreSavedAndAFormat4SaveGetsTheSnowItWouldHaveHad()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        LiveToDay(sim, DayOf("winter", 9));
        var c = sim.World.Climate;
        Assert.True(c.Snow > 0 || c.Ice > 0, $"snow {c.Snow}, ice {c.Ice}");

        // The current format: saved and loaded as is, and again after a second save.
        var file = SaveFile.Write(sim);
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(file).Version);
        var loaded = SaveFile.Load(TestData.Defs, file);
        AssertSameClimate(c, loaded.World.Climate);
        var again = SaveFile.Load(TestData.Defs, SaveFile.Write(loaded));
        AssertSameClimate(c, again.World.Climate);

        // Format 4: no snow or ice in the file; the replay gives what the game itself had.
        var v4 = Downgrade(file, 4, w =>
        {
            foreach (var k in new[] { "CoverDay", "SnowBefore", "Snow", "IceBefore", "Ice" }) w["Climate"]!.AsObject().Remove(k);
            w["Creative"]!.AsObject().Remove("Snow");
            w["Creative"]!.AsObject().Remove("TimeOfDay");
            foreach (var b in w["Buildings"]!.AsArray()) b!.AsObject().Remove("HearthUntil");
        });
        Assert.Equal(4, SaveFile.ReadHeader(v4).Version);
        var migrated = SaveFile.Load(TestData.Defs, v4);
        AssertSameClimate(c, migrated.World.Climate);
        // …and it saves in the current format and loads back the same.
        var resaved = SaveFile.Write(migrated);
        Assert.Equal(SaveFile.FormatVersion, SaveFile.ReadHeader(resaved).Version);
        AssertSameClimate(c, SaveFile.Load(TestData.Defs, resaved).World.Climate);
        // The migrated game goes on exactly like the original.
        LiveToDay(sim, sim.World.Day + 3);
        LiveToDay(migrated, migrated.World.Day + 3);
        AssertSameClimate(c, migrated.World.Climate);
    }

    [Fact]
    public void ACreativeSnowCoverIsSaved()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        sim.Enqueue(new SetSeasonCommand(Season("winter")));
        sim.Enqueue(new SetSnowCommand(0.35));
        sim.StepOnce();
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.Equal(0.35, loaded.World.Creative.Snow);
        AssertSameClimate(sim.World.Climate, loaded.World.Climate);
    }

    private static void AssertSameClimate(ClimateState a, ClimateState b)
    {
        Assert.Equal(a.Season, b.Season);
        Assert.Equal(a.Weather, b.Weather);
        Assert.Equal(a.CoverDay, b.CoverDay);
        Assert.Equal(a.SnowBefore, b.SnowBefore, 12);
        Assert.Equal(a.Snow, b.Snow, 12);
        Assert.Equal(a.IceBefore, b.IceBefore, 12);
        Assert.Equal(a.Ice, b.Ice, 12);
    }

    /// <summary>Rewrites a save as an older format would have it.</summary>
    internal static byte[] Downgrade(byte[] file, int version, Action<JsonObject> changeWorld)
    {
        var header = SaveFile.ReadHeader(file);
        var model = JsonNode.Parse(SaveFile.ToJson(SaveFile.ReadModel(file)))!.AsObject();
        changeWorld(model["World"]!.AsObject());
        using var gz = new MemoryStream();
        using (var z = new GZipStream(gz, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(model.ToJsonString()));
        var body = gz.ToArray();
        var old = header with { Version = version, Checksum = Convert.ToHexStringLower(SHA256.HashData(body)) };
        using var ms = new MemoryStream();
        ms.Write("MSAVE\n"u8);
        ms.Write(JsonSerializer.SerializeToUtf8Bytes(old, SaveFile.Json));
        ms.WriteByte((byte)'\n');
        ms.Write(body);
        return ms.ToArray();
    }
}
