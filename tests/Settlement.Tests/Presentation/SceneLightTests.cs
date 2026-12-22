using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Light;

namespace Settlement.Tests.Presentation;

/// <summary>The light of the day (redesign stage R8): one model for every light in the scene.</summary>
public class SceneLightTests
{
    private static SceneLight Light => VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs).Light;

    [Fact]
    public void TheSunRisesToNoonAndSinksToMidnight()
    {
        const double rise = 0.25, set = 0.75;
        Assert.Equal(0, SceneLight.SunHeight(rise, rise, set), 9);
        Assert.Equal(1, SceneLight.SunHeight(0.5, rise, set), 9);
        Assert.Equal(0, SceneLight.SunHeight(set, rise, set), 9);
        Assert.Equal(-1, SceneLight.SunHeight(0.0, rise, set), 9);
        Assert.Equal(-1, SceneLight.SunHeight(1.0, rise, set), 9);
        // Short winter day: the sun is up a shorter time, the night is just as deep.
        Assert.True(SceneLight.SunHeight(0.3, 0.26, 0.74) > SceneLight.SunHeight(0.3, 0.28, 0.72));
        Assert.Equal(-1, SceneLight.SunHeight(0.0, 0.3, 0.7), 9);
    }

    [Fact]
    public void NoonIsAsPaintedAndTheNightIsBlueButReadable()
    {
        var noon = Light.At(1, Rgb.White);
        Assert.Equal(Rgb.White, noon.Ambient);
        Assert.Equal(1, noon.Shadow);
        Assert.Equal(0, noon.Glow);

        var night = Light.At(-1, Rgb.White);
        Assert.InRange(night.Ambient.Luma, 0.42, 0.48);
        Assert.True(night.Ambient.B > night.Ambient.R, "moonlight is blue");
        Assert.True(night.Glow > 0.9 && night.Stars > 0.9 && night.Moon > 0.9);
        Assert.True(night.Shadow < 0.3 && night.Contrast < 0.5);

        // Dawn and dusk are warm.
        var sunset = Light.At(0.02, Rgb.White);
        Assert.True(sunset.Ambient.R > sunset.Ambient.B + 0.1);
        Assert.True(sunset.Ambient.Luma > night.Ambient.Luma);
    }

    [Fact]
    public void TheLightChangesWithoutAJumpThroughTheDay()
    {
        LightState? last = null;
        for (var t = 0.0; t <= 1.0; t += 0.0005)
        {
            var now = Light.At(SceneLight.SunHeight(t, 0.27, 0.73), Rgb.White);
            if (last is { } l)
            {
                Assert.True(Math.Abs(now.Ambient.Luma - l.Ambient.Luma) < 0.02, $"ambient jumps at {t:0.0000}");
                Assert.True(Math.Abs(now.Glow - l.Glow) < 0.03, $"glow jumps at {t:0.0000}");
                Assert.True(Math.Abs(now.Shadow - l.Shadow) < 0.03, $"shadow jumps at {t:0.0000}");
            }
            last = now;
        }
    }

    [Fact]
    public void TheNightDarknessSettingChangesTheNightAndBarelyTheDawn()
    {
        var night = Light.At(-1, Rgb.White).Ambient;
        var darker = Light.At(-1, Rgb.White, 1.4).Ambient;
        var lighter = Light.At(-1, Rgb.White, 0.6).Ambient;
        Assert.True(darker.Luma < night.Luma - 0.1 && lighter.Luma > night.Luma + 0.1);
        // The colour stays: only the brightness moves.
        Assert.Equal(night.B / night.R, darker.B / darker.R, 6);
        // Never below the floor.
        Assert.True(Light.At(-1, Rgb.White, 2).Ambient.Luma >= SceneLight.MinAmbient - 1e-9);
        // Dawn (a little darker than day) moves in proportion, far less than night; noon not at all.
        var dawn = Light.At(0.12, Rgb.White).Ambient.Luma;
        Assert.True(Math.Abs(Light.At(0.12, Rgb.White, 1.4).Ambient.Luma - dawn) < 0.35 * Math.Abs(darker.Luma - night.Luma));
        Assert.Equal(Rgb.White, Light.At(1, Rgb.White, 1.4).Ambient);
    }

    [Fact]
    public void TheSeasonGradeAndTheWeatherMultiplyTheSameLight()
    {
        var grade = new Rgb(1, 0.95, 0.9);
        var plain = Light.At(-0.5, Rgb.White);
        var graded = Light.At(-0.5, grade);
        Assert.Equal(plain.Ambient.R * grade.R, graded.Ambient.R, 9);
        Assert.Equal(plain.Ambient.B * grade.B, graded.Ambient.B, 9);
        Assert.Equal(grade, Light.At(1, grade).Ambient);
        // Overcast (stage R10): dimmer, softer shadows; a flash lights everything up.
        var overcast = Light.At(1, Rgb.White, 1, new WeatherLight(0.8, 0.5, 0, Rgb.White));
        Assert.Equal(0.8, overcast.Ambient.G, 9);
        Assert.Equal(0.5, overcast.Shadow, 9);
        Assert.Equal(Rgb.White, Light.At(-1, Rgb.White, 1, new WeatherLight(1, 1, 1, Rgb.White)).Ambient);
    }

    [Fact]
    public void WithoutLightJsonThereIsNoNightAndBadKeysAreRefused()
    {
        Assert.Equal(Rgb.White, SceneLight.Constant.At(-1, Rgb.White).Ambient);
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse("""{ "keys": [] }"""));
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse("""{ "keys": [ { "sun": 0, "ambient": "#101010", "sky": "#ffffff" } ] }"""));
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse("""{ "keys": [ { "sun": 0.5, "ambient": "#ffffff", "sky": "#ffffff" }, { "sun": 0.2, "ambient": "#ffffff", "sky": "#ffffff" } ] }"""));
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse("""{ "keys": [ { "sun": 0, "ambient": "#ffffff", "sky": "#ffffff", "glow": 3 } ] }"""));
    }

    [Fact]
    public void LightSourcesAreWarmAndTheirPoolsFollowTheirStrength()
    {
        var light = Light;
        foreach (var kind in Enum.GetValues<LightKind>())
        {
            var look = light.Source(kind);
            Assert.True(look.Colour.R > look.Colour.B, $"{kind} is warm");
            Assert.True(look.Radius > 0 && look.Strength > 0, kind.ToString());
            Assert.InRange(look.Flicker, 0, 1);
        }
        Assert.True(light.Source(LightKind.Fire).Radius > light.Source(LightKind.Window).Radius, "a fire lights more than a window");

        var at = new Settlement.Core.Geometry.Vec2(10, 20);
        var full = light.Pool(LightKind.Fire, at, 1, 7);
        var small = light.Pool(LightKind.Fire, at, 0.25, 7);
        Assert.Equal(at, full.At);
        Assert.True(small.Radius < full.Radius && small.Light.Luma < full.Light.Luma);
        Assert.Equal(full.Phase, light.Pool(LightKind.Fire, at, 1, 7).Phase);
        Assert.NotEqual(full.Phase, light.Pool(LightKind.Fire, at, 1, 8).Phase);
        Assert.InRange(full.Phase, 0, 1);
        Assert.Equal(0, light.Pool(LightKind.Window, at, 0, 7).Light.Luma, 9);
        Assert.True(light.Smoke.Height > 0);

        // A share of people carry torches, always the same ones.
        var share = light.Source(LightKind.Torch).Share;
        var carriers = Enumerable.Range(0, 2000).Count(i => light.Carries(LightKind.Torch, (ulong)i));
        Assert.InRange(carriers / 2000.0, share - 0.05, share + 0.05);
        Assert.Equal(light.Carries(LightKind.Torch, 42), light.Carries(LightKind.Torch, 42));
        Assert.True(Enumerable.Range(0, 50).All(i => light.Carries(LightKind.Window, (ulong)i)), "every lit building has its window light");
    }

    [Fact]
    public void ASourceThatIsMissingOrBadIsRefused()
    {
        var json = File.ReadAllText(Path.Combine(TestData.RepoRoot, "data", "visuals", SceneLight.FileName));
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse(json.Replace("\"torch\"", "\"lantern\"")));
        Assert.Throws<InvalidDataException>(() => SceneLight.Parse(json.Replace("\"smoke\"", "\"fog\"")));
    }
}
