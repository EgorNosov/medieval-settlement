using Settlement.Presentation.Interface;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Food balance: the outlook until next year's harvest and what follows it (farms, newcomers, room in the stores).</summary>
public class FoodOutlookTests
{
    private static readonly Vec2 FarmPos = new(70, 40);

    private static EconomyFixture Village(int settlers = 4) => new(settlers, wood: 0, stone: 0, forest: false, defs: TestData.Lossless); // spoilage and seed: StoringTests

    private static BuildingId Build(EconomyFixture f, string def, Vec2 at) => f.World.AddBuilding(def, at, 0, complete: true).Id;

    /// <summary>A farm with a number of fields beside it.</summary>
    private static List<FieldState> Farm(EconomyFixture f, int fields)
    {
        Build(f, "farm", FarmPos);
        return Enumerable.Range(0, fields).Select(i => f.World.GetState(Build(f, "field", new Vec2(58 + i % 4 * 13, 16 - i / 4 * 13 + (i >= 4 ? 45 : 0))))!.Field!).ToList();
    }

    /// <summary>The calendar day (and its season) without playing up to it.</summary>
    private static void SetDay(EconomyFixture f, int day)
    {
        f.World.Day = day;
        ClimateTests.SetClimate(f.World, f.World.Defs.Seasons[f.World.Defs.SeasonIndexOfDay(day)].Id);
    }

    [Fact]
    public void GrainCountsAsTheBreadItBecomes()
    {
        var d = TestData.Defs;
        Assert.Equal(0.5, d.FoodWorth("bread"));
        Assert.Equal(1, d.FoodWorth("flour"));
        Assert.Equal(1, d.FoodWorth("grain"));
        Assert.Equal(0, d.FoodWorth("wood"));
        Assert.True(d.IsRaw("grain") && d.IsRaw("wood") && !d.IsRaw("flour") && !d.IsRaw("berries") && !d.IsRaw("firewood"));

        var f = Village();
        f.World.AddToStorages("grain", 30, EconomyFixture.StorePos);
        f.World.AddToStorages("bread", 10, EconomyFixture.StorePos);
        Assert.Equal(35, FoodOutlookRules.Of(f.World).Stored, 6);
    }

    [Fact]
    public void WinterStockHasToLastUntilTheSpringHarvest()
    {
        var f = Village(settlers: 4);
        SetDay(f, 36); // the first day of winter
        var o = FoodOutlookRules.Of(f.World);
        // 12 days of winter, 10 of growth and 2 to bring it in.
        Assert.Equal(24, o.HarvestIn);
        Assert.Equal(0, o.SowDaysLeft);
        Assert.Null(o.SownIn);
        Assert.Equal(4 * 0.5 * 24, o.Missing, 6);
        Assert.Equal(1, o.RunsOutIn);

        f.World.AddToStorages("grain", 47, EconomyFixture.StorePos);
        o = FoodOutlookRules.Of(f.World);
        Assert.Equal(1, o.MissingGrain);
        Assert.Equal(24, o.RunsOutIn);
        f.World.AddToStorages("grain", 1, EconomyFixture.StorePos);
        Assert.Equal(0, FoodOutlookRules.Of(f.World).Missing);
        Assert.Null(FoodOutlookRules.Of(f.World).RunsOutIn);
    }

    [Fact]
    public void FieldsCountOnlyWhileTheirCropCanRipen()
    {
        var f = Village();
        var field = Farm(f, 1)[0];
        SetDay(f, 0);
        var spring = FoodOutlookRules.Of(f.World);
        // Two harvests in a year, less what the weather takes.
        var one = field.Fertility * TestData.Defs.Crop("grain").YieldPer100M2 * 1.44 * TestData.Defs.NeedSettings.Outlook.HarvestShare;
        Assert.InRange(spring.Coming, one * 1.9, one * 2.1);

        SetDay(f, 24); // autumn: too late to sow
        Assert.Equal(0, FoodOutlookRules.Of(f.World).Coming);
        // Half-grown it still ripens in autumn; just sown it does not.
        (field.Stage, field.Growing, field.Growth) = (FieldStage.Growing, "grain", 0.5);
        Assert.InRange(FoodOutlookRules.Of(f.World).Coming, one * 0.95, one * 1.05);
        field.Growth = 0;
        Assert.Equal(0, FoodOutlookRules.Of(f.World).Coming);
    }

    [Fact]
    public void FlaxFeedsNobody()
    {
        var f = Village();
        Farm(f, 1)[0].Crop = "flax";
        Assert.Equal(0, FoodOutlookRules.Of(f.World).Coming);
    }

    [Fact]
    public void LookingAheadChangesNothing()
    {
        var f = Village();
        Farm(f, 3);
        f.World.AddToStorages("grain", 20, EconomyFixture.StorePos);
        var before = SaveFile.Write(f.Sim);
        FoodOutlookRules.Of(f.World, extraPeople: 3);
        FoodOutlookRules.HasEnoughSown(f.World);
        FoodOutlookRules.AllowsNewcomers(f.World, 2);
        Assert.Equal(before, SaveFile.Write(f.Sim));
    }

    [Fact]
    public void AFarmSowsByNeedUntilThePlayerSetsALimit()
    {
        // Few people and plenty of grain: no need to sow …
        var f = Village(settlers: 3);
        var farm = Farm(f, 1);
        f.World.AddToStorages("grain", 200, EconomyFixture.StorePos);
        f.Run(60);
        Assert.Equal(FieldStage.Fallow, farm[0].Stage);

        // … until the player says how much there should be.
        var id = f.World.Buildings.First(b => b.DefId == "farm").Id;
        f.Sim.Enqueue(new SetStockLimitCommand(id, 250));
        f.RunUntil(() => farm[0].Stage == FieldStage.Growing, 200);
        Assert.False(f.World.GetState(id)!.AutoLimit);
        f.Sim.Enqueue(new SetStockLimitCommand(id, 250, Auto: true));
        f.Run(1);
        Assert.True(f.World.GetState(id)!.AutoLimit);
    }

    [Fact]
    public void AFarmFeedsMoreThanTheOldLimitWhenManyLiveHere()
    {
        // 300 grain was "enough" for any village; for forty people it is not half a year.
        var f = Village(settlers: 40);
        Build(f, "storehouse", new Vec2(20, 60));
        var fields = Farm(f, 1);
        f.World.AddToStorages("grain", 320, EconomyFixture.StorePos);
        f.World.AddToStorages("bread", 100, EconomyFixture.StorePos);
        f.RunUntil(() => fields[0].Stage == FieldStage.Growing, 200);
    }

    [Fact]
    public void NothingIsSownThatTheWinterWouldKill()
    {
        var f = Village();
        var field = Farm(f, 1)[0];
        SetDay(f, 23); // the last day of summer
        Assert.False(FoodOutlookRules.WouldRipen(f.World, f.World.Defs.Crop("grain")));
        Assert.Contains(f.World.Season.Id, f.World.Defs.Crop("grain").SowSeasons);
        var sim = f.Sim;
        sim.Clock.RestoreTick((long)(23.2 * f.World.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond));
        f.Run(60);
        Assert.Equal(FieldStage.Fallow, field.Stage);
    }

    [Fact]
    public void NewcomersWaitUntilThereIsFoodForThemToo()
    {
        EconomyFixture Camp(int day, int grain)
        {
            var f = Village(settlers: 2);
            Build(f, "house", new Vec2(40, 80));
            Build(f, "house", new Vec2(52, 80));
            f.World.AddToStorages("bread", 20, EconomyFixture.StorePos);
            f.World.AddToStorages("grain", grain, EconomyFixture.StorePos);
            SetDay(f, day);
            return f;
        }
        // Bread for three days each was all they asked for before, even on the eve of winter.
        Assert.False(FoodOutlookRules.AllowsNewcomers(Camp(34, 10).World, 1));
        Assert.True(FoodOutlookRules.AllowsNewcomers(Camp(34, 60).World, 1));
        // In spring what a field sown now cannot bring in time counts as well.
        var hungrySpring = Camp(0, 0);
        Farm(hungrySpring, 4);
        Assert.True(FoodOutlookRules.Of(hungrySpring.World, 10).RunsOutIn < FoodOutlookRules.Of(hungrySpring.World, 10).SownIn);
        Assert.False(FoodOutlookRules.AllowsNewcomers(hungrySpring.World, 10));

        var f = Camp(34, 10);
        f.Sim.Clock.RestoreTick((long)(34 * f.World.Defs.Calendar.SecondsPerDay * f.Sim.Clock.TicksPerSecond));
        f.World.ThreatsEnabled = false;
        f.Run(f.World.Defs.Calendar.SecondsPerDay * 1.2);
        Assert.Equal(2, f.World.SettlerCount);
    }

    [Fact]
    public void RawGoodsLeaveRoomForBread()
    {
        var f = Village(settlers: 3);
        var store = f.World.GetState(f.Store)!.Storage!;
        f.World.AddToStorages("grain", store.Capacity - 20, EconomyFixture.StorePos);
        Assert.Equal(20 - 20, f.World.RoomFor(store, "grain"));
        Assert.Equal(20 - 60, f.World.RoomFor(store, "wood"));
        Assert.Equal(20, f.World.RoomFor(store, "bread"));

        // A ripe field waits; the mill still gets its flour in.
        var fields = Farm(f, 1);
        (fields[0].Stage, fields[0].Growing, fields[0].Remaining) = (FieldStage.Ripe, "grain", 40);
        f.Run(60);
        Assert.Equal(40, fields[0].Remaining);
        Assert.Equal(WorkStatus.StorageFull, f.World.GetState(f.World.Buildings.First(b => b.DefId == "farm").Id)!.Status);
        Build(f, "mill", new Vec2(24, 60));
        f.RunUntil(() => f.Stock("flour") > 0, 400);
    }

    [Fact]
    public void ThePlayerIsWarnedBeforeItIsTooLateToSowAndWhenItIs()
    {
        var f = Village(settlers: 6);
        f.World.ThreatsEnabled = false;
        f.World.AddToStorages("grain", 40, EconomyFixture.StorePos);
        Build(f, "well", new Vec2(52, 60));
        var grain = f.World.Defs.Crop("grain");
        SetDay(f, 12);
        while (FoodOutlookRules.SowDaysLeft(f.World, grain) > f.World.Defs.NeedSettings.Outlook.SowWarningDays + 1) f.World.Day++;
        f.Sim.Clock.RestoreTick((long)((f.World.Day + 0.9) * f.World.Defs.Calendar.SecondsPerDay * f.Sim.Clock.TicksPerSecond));
        f.Run(f.World.Defs.Calendar.SecondsPerDay * 0.3);
        var warning = Assert.Single(f.World.EventLog, e => e.EventId == Chronicle.FoodShort);
        Assert.StartsWith("Сіяти ще 5 дн.", warning.Text);
        Assert.True(warning.Bad);

        var g = Village(settlers: 6);
        g.World.ThreatsEnabled = false;
        SetDay(g, 23);
        g.Sim.Clock.RestoreTick((long)(23.9 * g.World.Defs.Calendar.SecondsPerDay * g.Sim.Clock.TicksPerSecond));
        g.Run(g.World.Defs.Calendar.SecondsPerDay * 0.3);
        Assert.StartsWith("До нового врожаю бракує", Assert.Single(g.World.EventLog, e => e.EventId == Chronicle.FoodShort).Text);
    }

    [Fact]
    public void TheLastWoodForTheWoodcutterIsNotSpentUnnoticed()
    {
        var f = new EconomyFixture(settlers: 2, wood: 30, stone: 0, forest: false);
        f.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 85), 0));
        f.Sim.StepOnce();
        var line = Assert.Single(f.World.EventLog, e => e.EventId.StartsWith(Chronicle.LastOf));
        Assert.Contains("лишається 10", line.Text);

        var g = new EconomyFixture(settlers: 2, wood: 60, stone: 0, forest: false);
        g.Sim.Enqueue(new PlaceBuildingCommand("house", new Vec2(40, 85), 0));
        g.Sim.StepOnce();
        Assert.DoesNotContain(g.World.EventLog, e => e.EventId.StartsWith(Chronicle.LastOf));
    }

    [Fact]
    public void GoodsThatFindNoRoomAreReported()
    {
        var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, forest: false);
        var house = Build(f, "house", new Vec2(40, 85));
        f.World.AddToStorages("bread", f.World.GetState(f.Store)!.Storage!.Capacity, EconomyFixture.StorePos);
        f.Sim.Enqueue(new DemolishBuildingCommand(house));
        f.Sim.StepOnce();
        Assert.Contains(f.World.EventLog, e => e.EventId == "lost_goods:wood" && e.Text.Contains("10"));
    }

    [Fact]
    public void AutomaticLimitIsSavedAndOldFarmsGetIt()
    {
        var sim = new GameSimulation(TestData.Defs, 777); // a generated map: only those can be loaded
        var start = sim.World.Map.StartPosition;
        sim.World.AddBuilding("farm", start + new Vec2(0, 22), 0, complete: true);
        var other = sim.World.GetState(sim.World.AddBuilding("farm", start + new Vec2(24, 22), 0, complete: true).Id)!;
        other.StockLimit = 120;
        other.AutoLimit = false;
        var back = SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World;
        Assert.Equal([true, false], back.Buildings.Where(b => b.DefId == "farm").Select(b => back.GetState(b.Id)!.AutoLimit));

        // A v8 file knows nothing of it: the untouched 300 becomes automatic, a chosen number stays.
        var old = SaveFile.Load(TestData.Defs, SnowAndIceTests.Downgrade(SaveFile.Write(sim), 8, w =>
        {
            foreach (var b in w["Buildings"]!.AsArray()) b!.AsObject().Remove("AutoLimit");
        })).World;
        Assert.Equal([true, false], old.Buildings.Where(b => b.DefId == "farm").Select(b => old.GetState(b.Id)!.AutoLimit));
    }

    [Fact]
    public void ALoadedStorehouseGrowsToTodaysRulesButNeverShrinks()
    {
        // The larger storehouses of a creative game with endless goods stay as they were saved.
        var creative = new GameSimulation(TestData.Defs, 777, creative: true);
        creative.Enqueue(new SetInfiniteResourcesCommand(true));
        for (var i = 0; i < 40; i++) creative.StepOnce();
        var capacity = creative.World.StorageCapacityTotal;
        Assert.True(capacity > 400, $"{capacity}");
        Assert.Equal(capacity, SaveFile.Load(TestData.Defs, SaveFile.Write(creative)).World.StorageCapacityTotal);

        // One saved when storehouses held 300 holds 400 now.
        var sim = new GameSimulation(TestData.Defs, 777);
        var old = SnowAndIceTests.Downgrade(SaveFile.Write(sim), 8, w =>
        {
            foreach (var b in w["Buildings"]!.AsArray())
                if (b!["Storage"] is { } storage) storage["Capacity"] = 300;
        });
        Assert.Equal(sim.World.StorageCapacityTotal, SaveFile.Load(TestData.Defs, old).World.StorageCapacityTotal);
    }

    [Fact]
    public void TheTopBarSaysWhatIsMissingAndWhatHelps()
    {
        var f = new EconomyFixture(settlers: 4, defs: TestData.Lossless);
        var o = FoodOutlookRules.Of(f.World);
        Assert.True(o.Missing > 0);
        Assert.Contains($"бракує {o.MissingGrain} зерна", FoodWatch.Short(f.World, o));
        Assert.Contains($"Бракує {o.MissingGrain} зерна", FoodWatch.Explain(f.World, o));

        f.World.AddToStorages("bread", f.World.GetState(f.Store)!.Storage!.FreeSpace, EconomyFixture.StorePos);
        o = FoodOutlookRules.Of(f.World);
        Assert.Equal(0, o.Missing);
        Assert.Equal("до врожаю вистачить", FoodWatch.Short(f.World, o));
        Assert.Contains("Цього вистачить", FoodWatch.Explain(f.World, o));
        Assert.False(FoodWatch.IsPressing(o));
    }

    [Fact]
    public void AHarvestThatWillNotFitIsForetoldUntilAStorehouseIsPlanned()
    {
        var f = new EconomyFixture(settlers: 1, wood: 0, stone: 0, forest: false);
        f.World.ThreatsEnabled = false;
        var store = f.World.GetState(f.Store)!.Storage!;
        var field = Farm(f, 1)[0];
        (field.Stage, field.Growing, field.Growth, field.Health) = (FieldStage.Growing, "grain", 0.95, 1);
        SetDay(f, 14);
        Assert.Equal(0, FoodOutlookRules.HarvestWithoutRoom(f.World)); // an empty storehouse holds it

        f.World.AddToStorages("bread", store.FreeSpace - 30, EconomyFixture.StorePos);
        var units = FoodOutlookRules.HarvestWithoutRoom(f.World);
        Assert.InRange(units, 1, field.ExpectedYield(f.World.YieldPer100M2(f.World.Defs.Crop("grain"))));
        Assert.Contains($"{units} од.", FoodWatch.NoRoom(f.World));

        // Told in the morning, and only once in some days.
        f.Sim.Clock.RestoreTick((long)(14.95 * f.World.Defs.Calendar.SecondsPerDay * f.Sim.Clock.TicksPerSecond));
        f.Run(f.World.Defs.Calendar.SecondsPerDay * 0.1);
        Assert.True(Assert.Single(f.World.EventLog, e => e.EventId == Chronicle.NoRoom).Bad);

        f.World.AddBuilding("storehouse", new Vec2(24, 60), 0, complete: false);
        Assert.Equal(0, FoodOutlookRules.HarvestWithoutRoom(f.World));
        Assert.Equal("", FoodWatch.NoRoom(f.World));
    }
}
