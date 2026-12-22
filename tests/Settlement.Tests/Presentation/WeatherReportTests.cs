using Settlement.Presentation.Weather;
using Settlement.Simulation.Climate;
using Settlement.Simulation.World;
using Settlement.Tests.Simulation;

namespace Settlement.Tests.Presentation;

/// <summary>The weather in words (stage R10f) says what the simulation does now.</summary>
public class WeatherReportTests
{
    private static WeatherSpell Spell(string id, double intensity = 1, double wind = 0) =>
        new(TestData.Defs.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i, intensity, 0, wind);

    private static GameWorld World(string season, WeatherSpell spell, double wet = 0)
    {
        var w = TestData.FlatWorld(10);
        ClimateTests.SetClimate(w, season);
        w.Climate.Hold(spell);
        w.Climate.Wet = wet;
        w.Climate.Snow = w.Climate.Ice = 0;
        return w;
    }

    [Fact]
    public void ACalmClearDayChangesNothing()
    {
        var w = World("spring", Spell("clear"));
        Assert.Equal("Ясно", WeatherReport.Short(w));
        Assert.Empty(WeatherReport.Effects(w));
        Assert.Contains("Вітер: штиль (0 %)", WeatherReport.Now(w));
        Assert.Contains("Земля: суха (0 %)", WeatherReport.Now(w));
    }

    [Fact]
    public void EffectsAreThoseOfTheStrengthNow()
    {
        var walk = (1 - TestData.Defs.Weather[Spell("rain").Weather].WalkSpeed) * 100;
        Assert.Contains($"Швидкість ходьби: −{walk:0} %", WeatherReport.Effects(World("spring", Spell("rain"))));
        var half = World("spring", Spell("rain", 0.5));
        Assert.Contains($"Швидкість ходьби: −{walk / 2:0} %", WeatherReport.Effects(half));
        Assert.Equal("Дощ 50 %", WeatherReport.Short(half));
        // A change under way names both.
        half.Climate.ChangeTo(Spell("storm", 1, 0.9), 0, 100);
        Assert.Equal("Дощ → Буря", WeatherReport.Short(half));
        Assert.Contains("Погода змінюється: Дощ → Буря (0 %)", WeatherReport.Now(half));
        half.Climate.Hold(Spell("storm", 1, 0.9));
        Assert.Contains(WeatherReport.Effects(half), x => x.StartsWith("Шкода будівлям: до −5 %"));
        Assert.Contains("Вітер: буревій (90 %)", WeatherReport.Now(half));
        Assert.Contains("Пожежі: згасають самі", WeatherReport.Effects(half));
    }

    [Fact]
    public void WetGroundShowsAfterTheRainAndCropsOnlyWhenTheyGrow()
    {
        var w = World("summer", Spell("clear"), wet: 1);
        var bonus = (TestData.Defs.Climate.Wet.CropGrowth - 1) * 100;
        Assert.Contains($"Ріст посівів: +{bonus:0} %", WeatherReport.Effects(w));
        Assert.Contains(WeatherReport.Effects(w), x => x.StartsWith("Пожежі розгоряються: −"));
        Assert.Contains(WeatherReport.Effects(w), x => x.StartsWith("Пожежі перекидаються: −"));
        Assert.Contains("Земля: мокра, стоять калюжі (100 %)", WeatherReport.Now(w));
        Assert.DoesNotContain(WeatherReport.Effects(World("winter", Spell("clear"), wet: 1)), x => x.StartsWith("Ріст"));
        w.Climate.Snow = 0.7;
        Assert.Contains("Земля: під снігом", WeatherReport.Now(w));
        // Every weather can be told, in every season.
        foreach (var x in TestData.Defs.Weather)
            foreach (var season in TestData.Defs.Seasons)
                Assert.All(WeatherReport.Effects(World(season.Id, Spell(x.Id, 1, 0.5))), line => Assert.False(string.IsNullOrWhiteSpace(line)));
    }
}
