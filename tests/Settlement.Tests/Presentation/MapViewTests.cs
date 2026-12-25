using Settlement.Presentation.People;
using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>History of the settlement, small map, map filters, idle hands (stage R12d).</summary>
public class MapViewTests
{
    private static GameSimulation Game() => new(TestData.Defs, 7);

    [Fact]
    public void EqualEventsOfADayShareALineOfTheHistory()
    {
        var sim = Game();
        var w = sim.World;
        Assert.Empty(w.EventLog); // the founding camp is no news
        var ids = w.Buildings.Select(b => b.Id).ToList();
        var news = new HistoryReader(w);
        sim.Events.Publish(new BuildingCompleted(ids[0]));
        sim.Events.Publish(new SettlerArrived(w.Settlers.First()));
        sim.Events.Publish(new BuildingCompleted(ids[0]));
        sim.StepOnce();
        Assert.Equal(["arrived", "built:" + w.GetBuilding(ids[0])!.DefId], w.EventLog.Select(e => e.EventId));
        Assert.Equal(2, w.EventLog[1].Count);
        Assert.Equal(ids[0], w.EventLog[1].Place!.Building);
        Assert.Equal(w.EventLog, news.News());
        Assert.Empty(news.News());

        var feed = new MessageFeed(4, 10);
        foreach (var e in w.EventLog) feed.Add(e);
        Assert.Equal(2, feed.Items[1].Count);
    }

    [Fact]
    public void LightningAndItsFireAreOneLine()
    {
        var sim = Game();
        var b = sim.World.Buildings.First().Id;
        sim.Events.Publish(new LightningStruck(b));
        sim.Events.Publish(new FireStarted(b));
        sim.StepOnce();
        Assert.Empty(sim.World.EventLog);
        sim.Events.Publish(new FireStarted(b));
        sim.StepOnce();
        Assert.True(AlarmCamera.IsAlarm(sim.World, Assert.Single(sim.World.EventLog)));
    }

    [Fact]
    public void TheHistoryIsSavedWithItsPlaces()
    {
        var sim = Game();
        sim.Events.Publish(new SettlerDied(new SettlerId(99), "Іван", "fire", new Vec2(3, 4)));
        sim.StepOnce();
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World;
        var line = Assert.Single(loaded.EventLog);
        Assert.Equal(new EventPlace(new Vec2(3, 4)), line.Place);
        Assert.True(line.Bad);
        Assert.Contains("пожежа", line.Text);
        Assert.Empty(new HistoryReader(loaded).News()); // old news
    }

    [Fact]
    public void ALineOfAnOlderSaveHasNoPlace()
    {
        var line = System.Text.Json.JsonSerializer.Deserialize<LogEntry>("""{"Day":2,"EventId":"wolves","Text":"Вовки"}""", SaveFile.Json)!;
        Assert.Equal((2L, 1, false), (line.Day, line.Count, line.Bad));
        Assert.Null(line.Place);
    }

    [Fact]
    public void TheCameraTurnsToARaidBeforeAFireAndNotTooOften()
    {
        var w = Game().World;
        LogEntry fire = new(0, "fire", "") { Bad = true, Place = new EventPlace(new Vec2(1, 1)), Serial = 2 };
        LogEntry raid = new(0, "wolves", "") { Bad = true, Place = new EventPlace(new Vec2(2, 2), Raid: 1), Serial = 1 };
        LogEntry death = new(0, "died", "") { Bad = true, Place = new EventPlace(new Vec2(3, 3)), Serial = 3 };
        var camera = new AlarmCamera(20);
        Assert.Null(camera.Next(w, [death], 1));
        Assert.Equal(raid.Place, camera.Next(w, [raid, fire, death], 1));
        Assert.Null(camera.Next(w, [fire], 10));
        Assert.Equal(fire.Place, camera.Next(w, [fire], 10));
    }

    [Fact]
    public void FiltersTellOnlyWhatConcernsABuilding()
    {
        var w = Game().World;
        var store = w.Storages().First();
        var state = w.GetState(store.Building.Id)!;
        state.Wear = 0.25;
        Assert.Equal(new FilterValue(0.75, "25%"), MapFilters.Of(w, store.Building.Id, MapFilter.Wear));
        Assert.Equal(1 - (double)store.Storage.Total / store.Storage.Capacity, MapFilters.Of(w, store.Building.Id, MapFilter.Stock)!.Value.Good, 6);
        Assert.Null(MapFilters.Of(w, store.Building.Id, MapFilter.Mood));
        Assert.Null(MapFilters.Of(w, store.Building.Id, MapFilter.None));
        var one = w.Settlers.First();
        one.Mood = 0.4;
        state.Residents.Add(one.Id);
        Assert.Equal(new FilterValue(0.4, "40%"), MapFilters.Of(w, store.Building.Id, MapFilter.Mood));
    }

    [Fact]
    public void NearMarksBecomeOneWithACount()
    {
        var groups = MarkClusters.Of([new(0, 0), new(100, 0), new(10, 0), new(104, 0), new(20, 0)], 30);
        Assert.Equal([(new Vec2(10, 0), 3), (new Vec2(102, 0), 2)], groups);
        Assert.Empty(MarkClusters.Of([], 30));
    }

    [Fact]
    public void NearEnemiesGatherWithACountOfEachKind()
    {
        var marks = MarkClusters.OfKinds([(new(0, 0), "wolf"), (new(20, 0), "troll"), (new(10, 0), "wolf"), (new(100, 0), "wolf")], 30);
        Assert.Equal([new KindMark(new Vec2(10, 0), [("wolf", 2), ("troll", 1)]), new KindMark(new Vec2(100, 0), [("wolf", 1)])], marks);
        Assert.Equal(4, marks.Sum(m => m.Count));
        Assert.Empty(MarkClusters.OfKinds([], 30));
    }

    [Fact]
    public void TheKilledTipOverLieAndFade()
    {
        var fall = new FallSettings(1, 10, 2);
        Assert.Equal(new FallPose(0, 1, 1), fall.At(0, true));
        Assert.InRange(fall.At(0.5, true).Angle, 1, 45); // slow at first
        Assert.Equal(new FallPose(86, 1, 1), fall.At(5, true));
        Assert.Equal(new FallPose(14, 0.5, 1), fall.At(5, false)); // a beast sinks on its side
        Assert.Equal(0.5, fall.At(12, true).Alpha, 6);
        Assert.Equal(0, fall.At(fall.Total, true).Alpha, 6);
    }

    [Fact]
    public void TheSmallMapGoesBothWays()
    {
        var map = new MinimapProjection(300, 200, 250);
        foreach (var p in new Vec2[] { new(0, 0), new(300, 0), new(300, 200), new(0, 200), new(120, 33) })
        {
            var at = map.ToMap(p);
            Assert.InRange(at.X, -1e-6, map.Width + 1e-6);
            Assert.InRange(at.Y, -1e-6, map.Height + 1e-6);
            Assert.True(map.ToWorld(at).DistanceTo(p) < 1e-6);
        }
        Assert.Equal(new Vec2(0, 0), map.ToWorld(new Vec2(map.ToMap(new Vec2(0, 0)).X, -50))); // outside: the nearest ground
    }

    [Fact]
    public void IdleHandsAreShownInTurn()
    {
        var w = Game().World;
        var idle = IdleWatch.People(w);
        Assert.Equal(w.SettlerCount, idle.Count); // the first day has no jobs yet
        w.Settlers.First().Disease = "fever";
        Assert.Equal(idle.Count - 1, IdleWatch.People(w).Count);
        Assert.Equal(idle[0], IdleWatch.Next(idle, (SettlerId?)null));
        Assert.Equal(idle[1], IdleWatch.Next(idle, (SettlerId?)idle[0]));
        Assert.Equal(idle[0], IdleWatch.Next(idle, (SettlerId?)idle[^1]));
        Assert.Null(IdleWatch.Next<SettlerId>([], idle[0]));
    }

    [Fact]
    public void AWorkshopStandsUnlessThePlayerWantsItTo()
    {
        var w = Game().World;
        var spot = w.Map.StartPosition;
        BuildingId? id = null;
        for (var r = 8; r < 60 && id is null; r += 2)
            for (var k = 0; k < 16 && id is null; k++)
            {
                var at = spot + new Vec2(Math.Cos(k * Math.PI / 8), Math.Sin(k * Math.PI / 8)) * r;
                if (w.CheckBuildingPlacement("woodshed", at, 0) == PlacementError.None) id = w.AddBuilding("woodshed", at, 0, complete: true).Id;
            }
        var state = w.GetState(id!.Value)!;
        Assert.Contains(id.Value, IdleWatch.Buildings(w)); // nobody works there
        state.Workers.Add(w.Settlers.First().Id);
        Assert.DoesNotContain(id.Value, IdleWatch.Buildings(w));
        state.Status = WorkStatus.NoInputs;
        Assert.Contains(id.Value, IdleWatch.Buildings(w));
        state.Status = WorkStatus.StockLimitReached;
        Assert.DoesNotContain(id.Value, IdleWatch.Buildings(w));
        state.Status = WorkStatus.NoInputs;
        state.Paused = true;
        Assert.DoesNotContain(id.Value, IdleWatch.Buildings(w));
    }
}
