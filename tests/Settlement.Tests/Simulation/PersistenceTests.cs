using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;

namespace Settlement.Tests.Simulation;

public class PersistenceTests
{
    private const ulong Seed = 777;

    /// <summary>A generated map with the starting camp, some building, a wolf raid and a fever going on.</summary>
    private static GameSimulation BusyGame(double seconds = 400)
    {
        var sim = new GameSimulation(TestData.Defs, Seed);
        var start = sim.World.Map.StartPosition;
        foreach (var (def, dx, dy) in new[] { ("house", 0.0, 14.0), ("woodcutter", 16.0, 0.0), ("gatherer", -16.0, 0.0), ("farm", 0.0, -18.0) })
        {
            var p = FreeSpot(sim, def, start + new Vec2(dx, dy));
            sim.Enqueue(new PlaceBuildingCommand(def, p, 0));
        }
        sim.Enqueue(new PlaceRoadCommand(sim.World.Defs.Roads[0].Id, start + new Vec2(-6, 8), start + new Vec2(6, 8)));
        Run(sim, seconds / 2);
        sim.Enqueue(new PlaceBuildingCommand("barracks", FreeSpot(sim, "barracks", start + new Vec2(0, 30)), 0));
        sim.Enqueue(new TriggerEventCommand("wolves"));
        sim.Enqueue(new TriggerEventCommand("fever"));
        Run(sim, seconds / 2);
        sim.Enqueue(new PlaceBuildingCommand("mill", FreeSpot(sim, "mill", start + new Vec2(-20, 20)), 0));
        Run(sim, 10);
        return sim;
    }

    private static Vec2 FreeSpot(GameSimulation sim, string def, Vec2 near)
    {
        for (var r = 0; r < 60; r += 2)
        for (var a = 0; a < 16; a++)
        {
            var p = near + new Vec2(Math.Cos(a * Math.PI / 8), Math.Sin(a * Math.PI / 8)) * r;
            if (sim.World.CheckBuildingPlacement(def, p, 0) == Settlement.Simulation.World.PlacementError.None) return p;
        }
        throw new InvalidOperationException("no room for " + def);
    }

    private static void Run(GameSimulation sim, double seconds)
    {
        var ticks = (long)Math.Round(seconds * sim.Clock.TicksPerSecond);
        for (var i = 0; i < ticks; i++) sim.StepOnce();
    }

    private static string Json(GameSimulation sim) => SaveFile.ToJson(Snapshot.Capture(sim));

    [Fact]
    public void SaveAndLoadGiveTheSameState()
    {
        var sim = BusyGame();
        Assert.Contains(sim.World.EventLog, e => e.EventId == "wolves");
        Assert.Contains(sim.World.EventLog, e => e.EventId == "fever");
        Assert.True(sim.World.EnemyCount > 0, "wolves should still be on the map");
        Assert.Contains(sim.World.Settlers, s => s.Plan.Count > 0 && s.Path is not null);
        Assert.Contains(sim.World.ConstructionSites(), x => x.Site.Delivered.Count > 0 || x.Site.Required.Count > 0);

        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));

        Assert.Equal(Json(sim), Json(loaded));
        Assert.Equal(sim.Clock.CurrentTick, loaded.Clock.CurrentTick);
        Assert.Equal(sim.World.SettlerCount, loaded.World.SettlerCount);
        Assert.Equal(sim.World.BuildingCount, loaded.World.BuildingCount);
        for (var y = 0; y < sim.World.Map.Height; y++)
        for (var x = 0; x < sim.World.Map.Width; x++)
            Assert.Equal(sim.World.Nav.Cost(x, y), loaded.World.Nav.Cost(x, y));
    }

    [Fact]
    public void LoadedGameContinuesExactlyLikeTheOriginal()
    {
        var original = BusyGame();
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(original));

        foreach (var sim in new[] { original, loaded })
        {
            sim.Enqueue(new TriggerEventCommand("bandits"));
            Run(sim, 600);
        }

        Assert.Equal(Json(original), Json(loaded));
    }

    [Fact]
    public void HeaderDescribesTheSaveWithoutUnpacking()
    {
        var sim = BusyGame(60);
        var header = SaveFile.ReadHeader(SaveFile.Write(sim, "2026-12-17 10:00"));
        Assert.Equal(SaveFile.FormatVersion, header.Version);
        Assert.Equal(Seed, header.Seed);
        Assert.Equal(sim.Clock.CurrentTick, header.Tick);
        Assert.Equal(sim.World.SettlerCount, header.Population);
        Assert.Equal("2026-12-17 10:00", header.SavedAt);
        Assert.Equal(64, header.Checksum.Length);
    }

    [Fact]
    public void DamagedFileIsRejected()
    {
        var file = SaveFile.Write(BusyGame(30));
        file[^20] ^= 0x5A;
        var ex = Assert.Throws<SaveException>(() => SaveFile.Load(TestData.Defs, file));
        Assert.Equal(SaveError.Corrupted, ex.Error);

        var cut = SaveFile.Write(BusyGame(30))[..^100];
        Assert.Equal(SaveError.Corrupted, Assert.Throws<SaveException>(() => SaveFile.ReadModel(cut)).Error);

        Assert.Equal(SaveError.NotASave, Assert.Throws<SaveException>(() => SaveFile.ReadModel("hello"u8.ToArray())).Error);
    }

    [Fact]
    public void NewerFormatIsRejected()
    {
        var file = SaveFile.Write(BusyGame(30));
        var text = System.Text.Encoding.UTF8.GetString(file);
        var patched = System.Text.Encoding.UTF8.GetBytes(text[..200].Replace($"\"Version\":{SaveFile.FormatVersion}", "\"Version\":99"))
            .Concat(file[System.Text.Encoding.UTF8.GetByteCount(text[..200])..]).ToArray();
        Assert.Equal(SaveError.UnsupportedVersion, Assert.Throws<SaveException>(() => SaveFile.ReadModel(patched)).Error);
    }

    [Fact]
    public void SaveFromDifferentGameDataIsRejected()
    {
        var file = SaveFile.Write(BusyGame(30));
        var otherMap = TestData.With(s => s with { WorldGen = s.WorldGen with { Width = s.WorldGen.Width - 10 } });
        Assert.Equal(SaveError.DataMismatch, Assert.Throws<SaveException>(() => SaveFile.Load(otherMap, file)).Error);
    }

    [Fact]
    public void ContinueTakesTheGameSavedLast()
    {
        static SlotInfo Slot(string name, string at, long tick = 0) => new(name, name.StartsWith("auto"), new SaveHeader { SavedAt = at, Tick = tick }, null);
        SlotInfo empty = new("slot3", false, null, null), broken = new("slot4", false, null, "broken");
        Assert.Null(SaveStore.Latest([empty, broken]));
        Assert.Equal("auto1", SaveStore.Latest([Slot("slot1", "2026-09-30 23:59", 900), empty, broken, Slot("auto1", "2026-10-01 08:05", 5), Slot("auto2", "2026-10-01 07:59", 7)])!.Slot);
        Assert.Equal("slot2", SaveStore.Latest([Slot("slot1", "2026-10-01 08:05", 5), Slot("slot2", "2026-10-01 08:05", 6)])!.Slot); // the same minute
        Assert.Equal("slot2", SaveStore.Latest([Slot("slot1", ""), Slot("slot2", "2026-10-01 08:05")])!.Slot); // files of no known time come last
    }

    [Fact]
    public void SlotsAndRotatingAutosaves()
    {
        var dir = Path.Combine(Path.GetTempPath(), "msave-test-" + Environment.ProcessId + "-" + Environment.CurrentManagedThreadId);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        try
        {
            var store = new SaveStore(dir, manualSlots: 2, autoSlots: 2);
            Assert.All(store.List(), s => Assert.True(s.IsEmpty));
            Assert.Equal(SaveError.Missing, Assert.Throws<SaveException>(() => store.Load(TestData.Defs, "slot1")).Error);

            var sim = BusyGame(20);
            store.Save(sim, "slot1", "first");
            Assert.Equal("first", store.List().Single(s => s.Slot == "slot1").Header!.SavedAt);

            var used = new List<string>();
            for (var i = 0; i < 4; i++)
            {
                Run(sim, 1);
                used.Add(store.AutoSave(sim, "auto " + i));
                File.SetLastWriteTimeUtc(store.PathOf(used[^1]), new DateTime(2026, 1, 1).AddMinutes(i));
            }
            Assert.Equal(["auto1", "auto2", "auto1", "auto2"], used);
            var autos = store.List().Where(s => s.Auto).Select(s => s.Header!.SavedAt).Order().ToList();
            Assert.Equal(["auto 2", "auto 3"], autos);

            var loaded = store.Load(TestData.Defs, "auto2");
            Assert.Equal(sim.Clock.CurrentTick, loaded.Clock.CurrentTick);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));

            File.WriteAllText(store.PathOf("slot2"), "garbage");
            Assert.NotNull(store.List().Single(s => s.Slot == "slot2").Problem);
            Assert.True(store.Delete("slot2"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
