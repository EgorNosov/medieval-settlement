using Settlement.Core.Geometry;
using Settlement.Presentation.People;
using Settlement.Presentation.Sound;
using Settlement.Presentation.Terrain;

namespace Settlement.Tests.Presentation;

/// <summary>What is heard and what is not (stages Z1..Z4); how it sounds only an ear can tell.</summary>
public class SoundTests
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
    private static readonly SoundLook Look = SoundLook.Parse(File.ReadAllText(Path.Combine(Root(), "data", "visuals", SoundLook.FileName)), TestData.Defs);

    private static SoundFrame Frame(params SoundCue[] cues)
    {
        var f = new SoundFrame();
        f.Cues.AddRange(cues);
        return f;
    }

    private static SoundLoop? Loop(SoundScene s, string id) => s.Loops.Where(l => l.Sound == id).Select(l => (SoundLoop?)l).FirstOrDefault();

    /// <summary>Lets lasting sounds settle.</summary>
    private static SoundScene Settled(SoundFrame f)
    {
        var s = new SoundScene(Look);
        for (var i = 0; i < 100; i++) s.Advance(f, 0.1);
        return s;
    }

    [Fact]
    public void EveryRecordingIsThereAndNamedInTheSources()
    {
        var folder = Path.Combine(Root(), "data", "sounds");
        var sources = File.ReadAllText(Path.Combine(folder, "SOURCES.md"));
        var used = Look.Sounds.SelectMany(s => s.Files).ToHashSet();
        Assert.All(used, f => Assert.True(File.Exists(Path.Combine(folder, f + ".ogg")), f));
        Assert.All(used, f => Assert.Contains($"`{f}`", sources));
        Assert.Equal(used.Order(), Directory.GetFiles(folder, "*.ogg").Select(f => Path.GetFileNameWithoutExtension(f)).Order());
        Assert.True(Directory.GetFiles(folder).Sum(f => new FileInfo(f).Length) < 5_000_000);
    }

    [Fact]
    public void BlowsNameFramesTheAnimationsHave()
    {
        var people = PeopleLook.LoadFromFile(Path.Combine(Root(), "data", "visuals", PeopleLook.FileName), TestData.Defs);
        Assert.NotEmpty(Look.Blows);
        Assert.All(Look.Blows, b => Assert.InRange(b.Frame, 0, people.Animation(people.Races[0], b.Anim).FrameCount - 1));
        Assert.Equal("anvil", Look.Blow("hammer", "smithy")!.Sound);
        Assert.Equal("hammer", Look.Blow("hammer", "house")!.Sound);
        Assert.Null(Look.Blow("idle", "smithy")); // a smith without work is silent
    }

    [Fact]
    public void ABrokenFileIsRefused()
    {
        void Refused(string json, string about) => Assert.Contains(about, Assert.Throws<InvalidDataException>(() => SoundLook.Parse(json, TestData.Defs)).Message);
        Refused("""{ "sounds": { "a": { "group": "sea", "files": ["a"] } } }""", "sea");
        Refused("""{ "sounds": { "a": { "group": "nature" } } }""", "either files or a synth");
        Refused("""{ "sounds": { "a": { "group": "nature", "synth": "whale" } } }""", "whale");
        Refused("""{ "sounds": { "a": { "group": "nature", "files": ["../a"] } } }""", "bad file name");
        Refused("""{ "blows": [ { "anim": "chop", "sound": "axe" } ] }""", "axe");
        Refused("""{ "loudness": 1 }""", SoundLook.FileName);
    }

    [Theory]
    [InlineData(0, 1, 1, 3, true)]
    [InlineData(1, 1, 1, 3, false)]  // the same picture again
    [InlineData(1, 2, 1, 3, false)]
    [InlineData(2, 0, 1, 3, false)]
    [InlineData(0, 2, 1, 3, true)]   // a picture was skipped
    [InlineData(3, 2, 2, 4, true)]
    [InlineData(-1, 1, 1, 3, false)] // just began
    public void ABlowIsHeardWithItsFrame(int before, int now, int frame, int count, bool heard) =>
        Assert.Equal(heard, SoundScene.Passed(before, now, frame, count));

    [Fact]
    public void NearerIsLouderAndFarIsSilent()
    {
        double Volume(double metres, double zoom = 1)
        {
            var s = new SoundScene(Look);
            var f = Frame(new SoundCue("bell", new Vec2(metres, 0)));
            f.Zoom = zoom;
            s.Advance(f, 0.016);
            return s.Shots.Count == 0 ? 0 : s.Shots[0].Volume;
        }
        Assert.True(Volume(5) > Volume(100));
        Assert.True(Volume(100) > 0);
        Assert.Equal(0, Volume(300));
        Assert.True(Volume(5, 0.5) < Volume(5));
        Assert.Equal(0, Volume(5, 0.25));
    }

    [Fact]
    public void OnlyTheNearestFewOfAKindSoundAtOnce()
    {
        var s = new SoundScene(Look);
        s.Advance(Frame([.. Enumerable.Range(0, 20).Select(i => new SoundCue("axe", new Vec2(40 - 2 * i, 0), i))]), 0.016);
        var most = Look.Find("axe")!.Most;
        Assert.Equal(most, s.Shots.Count);
        Assert.All(s.Shots, x => Assert.True(x.At!.Value.X <= 40 - 2 * (20 - most)));
        s.Advance(Frame(new SoundCue("axe", new Vec2(0, 0), 99)), 0.016);
        Assert.Empty(s.Shots); // they still sound
        s.Advance(Frame(), 2);
        s.Advance(Frame(new SoundCue("axe", new Vec2(0, 0), 99)), 0.016);
        Assert.Single(s.Shots);
    }

    [Fact]
    public void AFasterGameHammersNoFaster()
    {
        int Blows(double between)
        {
            var s = new SoundScene(Look);
            var n = 0;
            for (var t = 0.0; t < 9; t += between)
            {
                s.Advance(Frame(new SoundCue("anvil", new Vec2(0, 0), 1)), between);
                n += s.Shots.Count;
            }
            return n;
        }
        // The smith's hammer falls every 0.75 s; three times as fast at speed 3.
        Assert.Equal(12, Blows(0.75));
        Assert.InRange(Blows(0.25), 10, 13);
    }

    [Fact]
    public void RecordingsTakeTurns()
    {
        var s = new SoundScene(Look);
        var last = -1;
        for (var i = 0; i < 30; i++)
        {
            s.Advance(Frame(new SoundCue("hammer", new Vec2(0, 0), i)), 1);
            var shot = Assert.Single(s.Shots);
            Assert.NotEqual(last, shot.Variant);
            Assert.InRange(shot.Pitch, 0.9, 1.1);
            last = shot.Variant;
        }
    }

    [Fact]
    public void APauseSilencesTheSettlementAndHushesNature()
    {
        var f = Frame();
        f.Wind = 1;
        f.Sources.Add(("mill", new Vec2(0, 0), 1));
        f.Sources.Add(("fire", new Vec2(0, 0), 1));
        f.People.AddRange(Enumerable.Repeat(new Vec2(1, 0), 20));
        var s = Settled(f);
        var wind = Loop(s, "wind")!.Value.Volume;
        Assert.All(new[] { "mill", "fire", "crowd" }, id => Assert.True(Loop(s, id)!.Value.Volume > 0.1, id));

        f.Paused = true;
        f.Cues.Add(new SoundCue("axe", new Vec2(0, 0)));
        f.Cues.Add(new SoundCue("click"));
        s.Advance(f, 0.05);
        Assert.Equal("click", Assert.Single(s.Shots).Sound);
        Assert.InRange(Loop(s, "mill")!.Value.Volume, 0.01, 0.5); // it fades, it is not cut off
        for (var i = 0; i < 100; i++) s.Advance(f, 0.1);
        Assert.All(new[] { "mill", "fire", "crowd" }, id => Assert.Null(Loop(s, id)));
        Assert.InRange(Loop(s, "wind")!.Value.Volume / wind, Look.Paused - 0.01, Look.Paused + 0.01);
    }

    [Fact]
    public void ThunderComesAfterTheFlashAndWaitsOnPause()
    {
        var s = new SoundScene(Look);
        s.Advance(Frame(new SoundCue("thunder", Delay: 1)), 0.1);
        Assert.Empty(s.Shots);
        var paused = Frame();
        paused.Paused = true;
        for (var i = 0; i < 50; i++) { s.Advance(paused, 0.1); Assert.Empty(s.Shots); }
        s.Advance(Frame(), 0.5);
        Assert.Empty(s.Shots);
        s.Advance(Frame(), 0.6);
        Assert.Equal("thunder", Assert.Single(s.Shots).Sound);
    }

    [Fact]
    public void BirdsSingByDayInSummerAndCricketsByNight()
    {
        double Of(string id, double night, double cold, double rain = 0, double woods = 1)
        {
            var f = Frame();
            (f.Night, f.Cold, f.Rain, f.Around) = (night, cold, rain, new Surroundings(0, 0, woods));
            return Loop(Settled(f), id)?.Volume ?? 0;
        }
        Assert.True(Of("birds", 0, 0) > 0.2);
        Assert.True(Of("birds", 0, 0, woods: 0) < Of("birds", 0, 0));
        Assert.Equal(0, Of("birds", 1, 0));
        Assert.Equal(0, Of("birds", 0, 1));
        Assert.Equal(0, Of("birds", 0, 0, rain: 1));
        Assert.True(Of("crickets", 1, 0) > 0.2);
        Assert.Equal(0, Of("crickets", 0, 0));
        Assert.Equal(0, Of("crickets", 1, 1));
        Assert.True(Of("rain", 0, 0, rain: 1) > Of("rain", 0, 0, rain: 0.4));
    }

    [Fact]
    public void AHigherCameraHearsMoreOfTheVillageAndNoSingleHammer()
    {
        SoundFrame At(double zoom)
        {
            var f = Frame(new SoundCue("hammer", new Vec2(0, 0)));
            f.Zoom = zoom;
            for (var i = 0; i < 12; i++) f.People.Add(new Vec2(8 * i, 0));
            return f;
        }
        Assert.True(Loop(Settled(At(0.4)), "crowd")!.Value.Volume > Loop(Settled(At(1)), "crowd")!.Value.Volume);
        var s = new SoundScene(Look);
        s.Advance(At(0.3), 0.1);
        Assert.Empty(s.Shots);
    }

    [Fact]
    public void WaterIsHeardNearbyUnlessFrozen()
    {
        var sim = new Settlement.Simulation.Engine.GameSimulation(TestData.Defs, 777);
        var map = sim.World.Map;
        var terrains = TestData.Defs.Terrains.Select(t => t.Id).ToList();
        var water = new WaterBodies(map, TestData.Defs, terrains.IndexOf("river"));
        var (cx, cy) = Enumerable.Range(0, map.Width * map.Height).Select(i => (i % map.Width, i / map.Width)).First(c => water.BodyAt(c.Item1, c.Item2) is not null);
        var at = map.CellCenter(cx, cy);
        var near = Surroundings.Of(map, water, -1, at, 0);
        Assert.True(Math.Max(near.River, near.StillWater) > 0.7);
        var ice = Surroundings.Of(map, water, -1, at, 1);
        Assert.Equal((0, 0), (ice.River, ice.StillWater));
        var wood = TestData.Defs.Resources.ToList().FindIndex(r => r.Id == "wood");
        var i = Enumerable.Range(0, map.Width * map.Height).First(i => map.Deposits.ResourceAt(i % map.Width, i / map.Width) == wood);
        Assert.True(Surroundings.Of(map, water, wood, map.CellCenter(i % map.Width, i / map.Width), 0).Woods > 0);
    }

    [Fact]
    public void MadeSoundsAreCleanAndLoopWithoutAClick()
    {
        foreach (var name in SoundSynth.Names)
        {
            var x = SoundSynth.Make(name);
            Assert.Equal(x, SoundSynth.Make(name));
            Assert.All(x, v => Assert.True(float.IsFinite(v) && Math.Abs(v) <= 0.9f));
            Assert.True(x.Max() > 0.3f, name);
            Assert.True(Math.Abs(x.Average()) < 0.02, name);
            Assert.Equal(x.Length * 2, SoundSynth.ToPcm(x).Length);
            if (!Look.Sounds.Any(s => s.Synth == name && s.Loop)) continue;
            // The step over the seam is like any other step.
            var steps = x.Zip(x.Skip(1), (a, b) => Math.Abs(b - a)).Order().ToList();
            Assert.True(Math.Abs(x[0] - x[^1]) <= steps[(int)(steps.Count * 0.999)] + 0.01, name);
        }
    }
}
