using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Weather;
using Settlement.Simulation.Climate;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>How the weather looks (stage R10d): it follows the simulation's climate and nothing else.</summary>
public class WeatherLookTests
{
    private static readonly string Dir = Path.Combine(TestData.RepoRoot, "data", "visuals");
    private static readonly VisualCatalog Visuals = VisualCatalog.LoadFromDirectory(Dir, TestData.Defs);
    private static WeatherLook Look => Visuals.Weather;
    private static string Json => File.ReadAllText(Path.Combine(Dir, WeatherLook.FileName));

    private static WeatherSpell Spell(string id, double intensity = 1, double wind = 0) =>
        new(TestData.Defs.Weather.Select((w, i) => (w, i)).First(x => x.w.Id == id).i, intensity, 0, wind);

    private static WeatherScene At(WeatherSpell spell)
    {
        var c = new ClimateState();
        c.Hold(spell);
        return Look.At(c);
    }

    [Fact]
    public void WhatFallsMatchesTheWeather()
    {
        foreach (var id in new[] { "clear", "heat", "fog", "frost" })
            Assert.Equal((0, 0, 0), (At(Spell(id)).Rain, At(Spell(id)).Snow, At(Spell(id)).Lightning));
        foreach (var id in new[] { "rain", "storm", "thunder" })
            Assert.True(At(Spell(id)) is { Rain: > 0, Snow: 0 }, id);
        foreach (var id in new[] { "snow", "blizzard" })
            Assert.True(At(Spell(id)) is { Rain: 0, Snow: > 0 }, id);
        // Only a thunderstorm has lightning, as in the game's events.
        Assert.All(TestData.Defs.Weather, w => Assert.Equal(w.Id == "thunder", At(Spell(w.Id)).Lightning > 0));
        Assert.Equal(1, At(Spell("clear")).Light.Dim);
    }

    [Fact]
    public void StrengthAndAChangeUnderWayShowInTheLook()
    {
        var full = At(Spell("rain"));
        var half = At(Spell("rain", 0.5));
        Assert.Equal(full.Rain / 2, half.Rain, 9);
        Assert.Equal((1 + full.Light.Dim) / 2, half.Light.Dim, 9);
        var c = new ClimateState();
        c.Hold(Spell("clear", wind: 0.2));
        c.ChangeTo(Spell("rain", wind: 0.6), 0, 100);
        Assert.Equal(0, Look.At(c).Rain);
        c.Blend = 0.25;
        var coming = Look.At(c);
        Assert.Equal(full.Rain * 0.25, coming.Rain, 9);
        Assert.Equal(0.3, coming.Wind.Length, 9);
    }

    [Fact]
    public void CloudsSoftenTheSceneLightAndHideTheStars()
    {
        var clear = Visuals.Light.At(-1, Rgb.White, 1, At(Spell("clear")).Light);
        var storm = Visuals.Light.At(-1, Rgb.White, 1, At(Spell("thunder")).Light);
        Assert.Equal(Visuals.Light.At(-1, Rgb.White), clear);
        Assert.True(clear.Stars > 0.9);
        Assert.Equal(0, storm.Stars, 9);
        Assert.True(storm.Shadow < clear.Shadow && storm.Contrast < clear.Contrast);
        // The darkest weather at the darkest hour can still be read.
        foreach (var w in TestData.Defs.Weather)
            Assert.True(Visuals.Light.At(-1, Rgb.White, 1, At(Spell(w.Id)).Light).Ambient.Luma > 0.3, w.Id);
        Assert.True(Visuals.Light.At(-1, Rgb.White, 2, At(Spell("thunder")).Light).Ambient.Luma >= Settlement.Presentation.Light.SceneLight.MinAmbient - 1e-9);
    }

    [Fact]
    public void TheWindBlowsTheSameWayOnTheScreenAsInTheWorld()
    {
        Assert.Equal(new Vec2(1, 0).X, WeatherLook.OnScreen(new Vec2(1, -1) * Math.Sqrt(0.5)).X, 9); // screen right
        Assert.Equal(1, WeatherLook.OnScreen(new Vec2(1, 1) * Math.Sqrt(0.5)).Y, 9);                 // towards the viewer
        var iso = new Settlement.Presentation.Iso.IsoProjection();
        for (var a = 0.0; a < Math.Tau; a += 0.3)
        {
            var wind = new Vec2(Math.Cos(a), Math.Sin(a));
            var screen = WeatherLook.OnScreen(wind);
            Assert.Equal(1, screen.Length, 9);
            var moved = iso.Project(wind);
            Assert.Equal(Math.Sign(Math.Round(moved.X, 9)), Math.Sign(Math.Round(screen.X, 9)));
        }
        Assert.True(Look.Rain.Direction(new Vec2(0.5, 0)) is { X: > 0, Y: > 0 });
        Assert.Equal(0, Look.Rain.Direction(Vec2.Zero).X);
    }

    [Fact]
    public void AFlashIsBriefAndFlashesAreFarApart()
    {
        Assert.Equal(0, LightningShape.Flash(-0.1));
        Assert.Equal(0, LightningShape.Flash(LightningShape.Duration));
        Assert.InRange(Enumerable.Range(0, 60).Max(i => LightningShape.Flash(i / 100.0)), 0.9, 1);
        var gaps = Enumerable.Range(0, 2000).Select(n => LightningShape.Gap(7, n, 7, Look.Lightning.MinGap)).ToList();
        Assert.True(gaps.Min() >= Look.Lightning.MinGap);
        Assert.InRange(gaps.Average(), 7.5, 9); // seven a minute
        Assert.True(double.IsPositiveInfinity(LightningShape.Gap(7, 0, 0, 3)));
    }

    [Fact]
    public void AStormComingInSlowlyDoesNotKeepTheLongWaitOfItsWeakBeginning()
    {
        // The strength grows from almost nothing to a full storm within 10 s, frame by frame.
        const double frame = 1 / 30.0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            double waited = 0, seconds = 0;
            while (waited < 1 && seconds < 600)
            {
                waited += LightningShape.Share(seed, 0, 7 * Math.Clamp(seconds / 10, 0.03, 1), Look.Lightning.MinGap, frame);
                seconds += frame;
            }
            Assert.InRange(seconds, Look.Lightning.MinGap, 10 + LightningShape.Gap(seed, 0, 7, Look.Lightning.MinGap));
        }
    }

    [Fact]
    public void ABoltRunsFromTheSkyToWhereItStrikesAndIsTheSameEveryTime()
    {
        for (var n = 0; n < 20; n++)
        {
            var bolt = LightningShape.Bolt(777, n, 300);
            Assert.Equal(Vec2.Zero, bolt[0][^1]);
            Assert.Equal(-300, bolt[0][0].Y, 9);
            Assert.All(bolt.Skip(1), b => Assert.Contains(b[0], bolt[0]));
            Assert.Equal(bolt.SelectMany(x => x), LightningShape.Bolt(777, n, 300).SelectMany(x => x));
        }
        Assert.NotEqual(LightningShape.Bolt(777, 0, 300)[0][3], LightningShape.Bolt(777, 1, 300)[0][3]);
    }

    [Fact]
    public void FogAndSingleCloudsBelongToTheirWeather()
    {
        Assert.All(TestData.Defs.Weather, w => Assert.True(At(Spell(w.Id)).Fog <= At(Spell("fog")).Fog, w.Id));
        Assert.True(At(Spell("fog")).Fog > 0.9);
        Assert.Equal(At(Spell("fog")).Fog / 2, At(Spell("fog", 0.5)).Fog, 9);
        Assert.Equal(0, At(Spell("clear")).Fog);
        // Shadows of single clouds need the sun: none under a closed sky.
        Assert.True(At(Spell("clear")).Patches > 0);
        foreach (var id in new[] { "rain", "storm", "thunder", "fog", "snow", "blizzard" }) Assert.Equal(0, At(Spell(id)).Patches);
        Assert.True(Look.Air.Drift.At(1) > Look.Air.Drift.At(0));
    }

    [Fact]
    public void FogGathersOverWaterAndThinsAwayFromIt()
    {
        var map = new TerrainMap(128, 128, 2);
        var river = TestData.Defs.Terrains.Select((t, i) => (t, i)).First(x => x.t.Water).i;
        for (var y = 0; y < 128; y++) for (var x = 0; x < 128; x++) map.SetTerrain(x, y, x < 20 ? river : TestData.Defs.TerrainIndexOf("grass"));
        var damp = DampMap.Bake(map, TestData.Defs);
        int At(int x) => damp[32 * DampMap.Size + x];
        Assert.Equal(DampMap.Size * DampMap.Size, damp.Length);
        Assert.Equal(255, At(2));
        Assert.Equal(0, At(40));
        Assert.InRange(At(10), 1, 254);
    }

    [Fact]
    public void BrokenWeatherLooksAreRefused()
    {
        void Bad(string from, string to, string expect)
        {
            Assert.Contains(from, Json);
            Assert.Contains(expect, Assert.Throws<InvalidDataException>(() => WeatherLook.Parse(Json.Replace(from, to), TestData.Defs)).Message);
        }
        Bad("\"heat\":", "\"hot\":", "unknown weather 'hot'");
        Bad("\"heat\":", "\"hot\":", "'heat' is missing");
        Bad("\"minGap\": 3.5", "\"minGap\": 0.1", "minGap");
        Bad("\"sway\": [0.5, 2.0]", "\"sway\": [0.5]", "sway");
        Bad("\"high\": 0.38", "\"high\": 0.9", "air high");
        Bad("\"darken\": 0.23", "\"darken\": 2", "wet darken");
        Bad("\"lightning\": 7", "\"lightnin\": 7", "lightnin");
        Assert.Equal(0, WeatherLook.Empty(TestData.Defs).At(new ClimateState()).Rain);
    }
}
