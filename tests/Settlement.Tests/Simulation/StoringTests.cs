using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Resources;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Food that goes bad, cellars, seed and tired soil (realism stage С1).</summary>
public class StoringTests
{
    private static readonly Vec2 Near = new(40, 78);

    private static EconomyFixture Village(int settlers = 0) => new(settlers, wood: 0, stone: 0, forest: false);
    private static BuildingId Build(EconomyFixture f, string def, Vec2 at) => f.World.AddBuilding(def, at, 0, complete: true).Id;
    private static FieldState Field(EconomyFixture f, BuildingId id) => f.World.GetState(id)!.Field!;
    private static double Day(EconomyFixture f) => f.World.Defs.Calendar.SecondsPerDay;

    [Fact]
    public void BreadGoesBadAndGrainKeeps()
    {
        var f = Village();
        ClimateTests.SetClimate(f.World, "spring");
        f.World.AddToStorages("bread", 100, EconomyFixture.StorePos);
        f.World.AddToStorages("grain", 100, EconomyFixture.StorePos);
        f.World.AddToStorages("iron", 100, EconomyFixture.StorePos);
        f.Run(Day(f) * 0.9);
        var rate = f.World.Defs.Resource("bread").SpoilPerDay;
        Assert.InRange(100 - f.Stock("bread"), 100 * rate * 0.6, 100 * rate * 1.2);
        Assert.InRange(f.Stock("grain"), 99, 100);
        Assert.Equal(100, f.Stock("iron"));
        Assert.Equal(100 - f.Stock("bread"), f.World.Stats.SpoiledToday["bread"]);
        Assert.False(f.World.Stats.ConsumedToday.ContainsKey("bread")); // nobody ate it
    }

    [Fact]
    public void SeasonAndCellarSlowItDown()
    {
        var w = Village().World;
        ClimateTests.SetClimate(w, "summer");
        var summer = SpoilRules.PerDay(w, "bread");
        ClimateTests.SetClimate(w, "winter");
        Assert.True(SpoilRules.PerDay(w, "bread") < summer / 2);
        Assert.True(w.Defs.Building("cellar").SpoilFactor < 0.5);
    }

    [Fact]
    public void ReservedGoodsAreSparedAndHalvesAreKept()
    {
        var pile = new Stockpile(100);
        pile.Add("bread", 10);
        Assert.Equal(0, pile.Spoil("bread", 0.06)); // 0.6 of a loaf
        Assert.Equal(1, pile.Spoil("bread", 0.06)); // 1.2 loaves
        pile.ReserveOut("bread", 9);
        Assert.Equal(0, pile.Spoil("bread", 0.5));
        Assert.Equal(9, pile.Available("bread") + 9);
        pile.TakeReserved("bread", 9);
        Assert.Equal(0, pile.Total);
        Assert.Equal(0, pile.Spoil("bread", 0.5));
        Assert.Empty(pile.Spoiling); // an empty shelf forgets
    }

    [Fact]
    public void ACellarTakesFoodOnlyAndQuickFoodFirst()
    {
        var f = Village();
        var cellar = f.World.GetState(Build(f, "cellar", Near))!.Storage!;
        f.World.AddToStorages("bread", 30, EconomyFixture.StorePos);
        f.World.AddToStorages("grain", 30, EconomyFixture.StorePos);
        f.World.AddToStorages("wood", 30, Near);
        Assert.Equal(30, cellar.Amount("bread"));
        Assert.Equal(30, cellar.Total);
        Assert.Equal(0, f.World.RoomFor(cellar, "wood"));
        Assert.True(f.World.RoomFor(cellar, "bread") > 0);
        // A full storehouse sends the grain to the cellar, but never the wood.
        f.World.AddToStorages("stone", 1000, EconomyFixture.StorePos);
        Assert.True(f.World.AddToStorages("wood", 10, Near) == 10);
        Assert.Equal(0, f.World.AddToStorages("grain", 10, Near));
        Assert.Equal(40, cellar.Total);
    }

    [Fact]
    public void WhatGoesBadFirstIsEatenFirst()
    {
        var f = Village(settlers: 1);
        f.World.AddToStorages("dried_berries", 5, EconomyFixture.StorePos);
        f.World.AddToStorages("berries", 5, EconomyFixture.StorePos);
        f.World.Settlers.First().Needs[f.World.Defs.NeedIndex("food")] = 0.3;
        f.RunUntil(() => f.World.Stats.ConsumedToday.Count > 0, 200);
        Assert.Equal("berries", f.World.Stats.ConsumedToday.First().Key);
    }

    [Fact]
    public void SowingTakesSeedAndWithoutItTheFieldIsPoor()
    {
        var f = Village(settlers: 3);
        ClimateTests.SetClimate(f.World, "spring");
        Build(f, "farm", new Vec2(70, 40));
        var first = Build(f, "field", new Vec2(88, 40));
        var seed = SoilRules.SeedFor(f.World.Defs, f.World.Defs.Crop("grain"), Field(f, first).AreaM2);
        Assert.InRange(seed, 1, f.World.Defs.Population.CarryCapacity);
        f.World.AddToStorages("grain", seed, EconomyFixture.StorePos);
        f.RunUntil(() => Field(f, first).Stage == FieldStage.Growing, 300);
        Assert.Equal(0, f.Stock("grain"));
        Assert.Equal(1, Field(f, first).Sown);
        Assert.All(f.World.Settlers, s => Assert.False(s.HasCargo));

        var second = Build(f, "field", new Vec2(70, 20));
        f.RunUntil(() => Field(f, second).Stage == FieldStage.Growing, 300);
        Assert.Equal(f.World.Defs.Soil.WildSowing, Field(f, second).Sown, 6);
        Assert.Contains(f.World.EventLog, e => e.EventId == "poor_seed" && e.Bad);
        Assert.True(Field(f, second).ExpectedYield(60) < Field(f, first).ExpectedYield(60) / 2);
    }

    [Fact]
    public void TheMillLeavesTheSeedUnlessThePlayerLetsItBeEaten()
    {
        var f = Village(settlers: 2);
        ClimateTests.SetClimate(f.World, "autumn"); // nothing is sown now
        Build(f, "field", new Vec2(88, 40));
        Build(f, "mill", new Vec2(60, 60));
        var seed = SoilRules.SeedNeeded(f.World, "grain");
        f.World.AddToStorages("grain", seed + 10, EconomyFixture.StorePos);
        f.Run(200);
        Assert.Equal(seed, f.Stock("grain"));
        f.Sim.Enqueue(new SetEatSeedCommand(true));
        f.RunUntil(() => f.Stock("grain") == 0, 200);
        Assert.Contains("дозволено з'їсти", StoringText.Of(f.World, "grain"));
    }

    [Fact]
    public void AFarmingCampKeepsSeedForItsFirstFields()
    {
        var f = Village();
        f.World.AddToStorages("grain", 40, EconomyFixture.StorePos);
        Assert.Equal(0, SoilRules.SeedKept(f.World, "grain")); // nobody farms here
        Build(f, "farm", new Vec2(70, 40));
        Assert.Equal(40, SoilRules.SeedKept(f.World, "grain"));
        f.World.Stats.Produced("grain", 1);
        Assert.Equal(0, SoilRules.SeedKept(f.World, "grain"));
        Assert.Equal(0, SoilRules.SeedKept(f.World, "wood"));
    }

    [Fact]
    public void TheSameCropTiresTheSoilAndRestRestoresIt()
    {
        var d = TestData.Defs;
        var (grain, flax) = (d.Crop("grain"), d.Crop("flax"));
        var again = SoilRules.AfterHarvest(d.Soil, 1, grain, "grain");
        Assert.Equal(1 - grain.Exhausts, again, 6);
        Assert.True(SoilRules.AfterHarvest(d.Soil, 1, flax, "grain") > SoilRules.AfterHarvest(d.Soil, 1, flax, "flax"));
        var worn = 1.0;
        for (var i = 0; i < 20; i++) worn = SoilRules.AfterHarvest(d.Soil, worn, grain, "grain");
        Assert.Equal(d.Soil.Floor, worn, 6);
        Assert.True(SoilRules.AfterRest(d.Soil, worn, 10, resting: true) > SoilRules.AfterRest(d.Soil, worn, 10, resting: false));
        Assert.Equal(1, SoilRules.AfterRest(d.Soil, 0.99, 100, false));
        // One harvest a year is no strain; two of the same are.
        var year = d.Calendar.DaysPerYear;
        Assert.Equal(1, SoilRules.AfterRest(d.Soil, again, year - 14, false), 6);
    }

    [Fact]
    public void AFieldLeftFallowIsNotSown()
    {
        var f = Village(settlers: 3);
        ClimateTests.SetClimate(f.World, "spring");
        Build(f, "farm", new Vec2(70, 40));
        var id = Build(f, "field", new Vec2(88, 40));
        Field(f, id).Soil = 0.5;
        f.Sim.Enqueue(new SetFieldRestCommand(id, true));
        f.Run(200);
        Assert.Equal(FieldStage.Fallow, Field(f, id).Stage);
        Assert.True(Field(f, id).Soil > 0.5);
        Assert.Equal(0, SoilRules.SeedNeeded(f.World, "grain"));
        f.Sim.Enqueue(new SetFieldRestCommand(id, false));
        f.RunUntil(() => Field(f, id).Stage == FieldStage.Growing, 300);
    }

    [Fact]
    public void ReapingTiresTheField()
    {
        var f = Village(settlers: 3);
        ClimateTests.SetClimate(f.World, "autumn");
        Build(f, "farm", new Vec2(70, 40));
        var id = Build(f, "field", new Vec2(88, 40));
        (Field(f, id).Stage, Field(f, id).Growing, Field(f, id).Remaining) = (FieldStage.Ripe, "grain", 5);
        f.RunUntil(() => Field(f, id).Stage == FieldStage.Fallow, 300);
        Assert.Equal("grain", Field(f, id).LastCrop);
        Assert.InRange(Field(f, id).Soil, 1 - TestData.Defs.Crop("grain").Exhausts - 1e-6, 0.99);
    }

    [Fact]
    public void TheBakeryBakesForAFewDaysOnly()
    {
        var f = Village(settlers: 30);
        var id = Build(f, "bakery", new Vec2(60, 60));
        var limit = f.World.AutoLimitOf(id, "bread")!.Value;
        Assert.InRange(limit, 60, 160); // 30 people eat 30 loaves a day
        f.World.AddToStorages("bread", limit - 1, EconomyFixture.StorePos);
        Assert.False(f.World.IsStockLimitReached(id));
        f.World.AddToStorages("bread", 1, EconomyFixture.StorePos);
        Assert.True(f.World.IsStockLimitReached(id));
        f.Sim.Enqueue(new SetStockLimitCommand(id, 300));
        f.Run(1);
        Assert.False(f.World.IsStockLimitReached(id));
    }

    [Fact]
    public void TheOutlookCountsLossesAndSeed()
    {
        var f = Village(settlers: 4);
        Build(f, "farm", new Vec2(70, 40));
        Build(f, "field", new Vec2(88, 40));
        f.World.AddToStorages("grain", 100, EconomyFixture.StorePos);
        var o = FoodOutlookRules.Of(f.World);
        Assert.True(o.Spoiled > 0 && o.NextSeed > 0);
        Assert.Contains("посів", FoodWatch.Explain(f.World, o));

        var plain = new EconomyFixture(4, wood: 0, stone: 0, forest: false, defs: TestData.Lossless);
        Build(plain, "farm", new Vec2(70, 40));
        Build(plain, "field", new Vec2(88, 40));
        plain.World.AddToStorages("grain", 100, EconomyFixture.StorePos);
        Assert.True(o.Lowest < FoodOutlookRules.Of(plain.World).Lowest);
    }

    [Fact]
    public void TheLossOfADayAndMissingSeedAreTold()
    {
        var f = Village(settlers: 1);
        f.World.ThreatsEnabled = false;
        Build(f, "field", new Vec2(88, 40));
        ClimateTests.SetClimate(f.World, "summer");
        f.World.AddToStorages("berries", 300, EconomyFixture.StorePos);
        f.Run(Day(f) * 1.05);
        Assert.Contains(f.World.EventLog, e => e.EventId == Chronicle.SpoiledFood && e.Text.Contains("ягоди") && e.Text.Contains("льох"));
        while (f.World.Season.Id != "autumn" && f.World.Day < 60) f.Run(Day(f));
        Assert.Contains(f.World.EventLog, e => e.EventId == Chronicle.SeedShort);
    }

    [Fact]
    public void AllOfItIsSaved()
    {
        var sim = new GameSimulation(TestData.Defs, 777); // a generated map: only those can be loaded
        sim.World.ThreatsEnabled = false;
        var start = sim.World.Map.StartPosition;
        var id = sim.World.AddBuilding("field", start + new Vec2(20, 24), 0, complete: true).Id;
        sim.World.AddBuilding("cellar", start + new Vec2(-20, 20), 0, complete: true);
        sim.World.AddToStorages("bread", 33, start);
        var field = sim.World.GetState(id)!.Field!;
        (field.Soil, field.LastCrop, field.Sown, field.Resting) = (0.61, "flax", 0.7, true);
        sim.Enqueue(new SetEatSeedCommand(true));
        for (var i = 0; i < 1200; i++) sim.StepOnce();
        var file = SaveFile.Write(sim);
        var back = SaveFile.Load(TestData.Defs, file);
        var same = back.World.GetState(id)!.Field!;
        Assert.Equal((field.Soil, field.LastCrop, field.Sown, field.Resting), (same.Soil, same.LastCrop, same.Sown, same.Resting));
        Assert.True(back.World.EatSeed);
        Assert.Contains(back.World.Storages(), x => x.Storage.FoodOnly);
        for (var i = 0; i < 3000; i++) { sim.StepOnce(); back.StepOnce(); }
        Assert.Equal(sim.World.StockTotal("bread"), back.World.StockTotal("bread"));

        // A field of an older save is rested and fully sown.
        var old = SaveFile.Load(TestData.Defs, SnowAndIceTests.Downgrade(file, 19, w =>
        {
            foreach (var b in w["Buildings"]!.AsArray())
                if (b!["Field"] is { } x) foreach (var key in new[] { "Soil", "LastCrop", "Sown", "Resting" }) x.AsObject().Remove(key);
        }));
        Assert.Equal((1.0, 1.0, false), (old.World.GetState(id)!.Field!.Soil, old.World.GetState(id)!.Field!.Sown, old.World.GetState(id)!.Field!.Resting));
    }

    [Fact]
    public void AHarvestNeverShutsOutTheWoodForRepairsAndFires()
    {
        var f = Village();
        var store = f.World.GetState(f.Store)!.Storage!;
        f.World.AddToStorages("grain", f.World.RoomFor(store, "grain"), EconomyFixture.StorePos);
        Assert.Equal(0, f.World.RoomFor(store, "grain"));
        Assert.Equal(32, f.World.RoomFor(store, "wood"));
        Assert.True(f.World.RoomFor(store, "stone") < 0); // only wood has a place of its own
        f.World.AddToStorages("wood", 12, EconomyFixture.StorePos);
        Assert.Equal(20, f.World.RoomFor(store, "wood"));
        Assert.Equal(0, f.World.RoomFor(store, "grain")); // the wood lies in its own place
        Assert.Equal(40, f.World.RoomFor(store, "bread"));
        Assert.True(f.World.RoomFor(f.World.GetState(Build(f, "cellar", Near))!.Storage!, "grain") > 0);
    }

    /// <summary>Stores full to the last place and somebody with a sack of grain in hand.</summary>
    private static (EconomyFixture F, Settlement.Simulation.Population.Settler Carrier) Laden()
    {
        var f = Village(settlers: 1);
        var store = f.World.GetState(f.Store)!.Storage!;
        f.World.AddToStorages("firewood", 20, EconomyFixture.StorePos);
        f.World.AddToStorages("iron", store.FreeSpace, EconomyFixture.StorePos);
        var s = f.World.Settlers.Single();
        (s.CargoResource, s.CargoAmount) = ("grain", 5);
        for (var i = 0; i < s.Needs.Length; i++) s.Needs[i] = 1;
        return (f, s);
    }

    [Fact]
    public void FullStoresDoNotKeepACarrierFromTheWell()
    {
        var (f, s) = Laden();
        Build(f, "well", Near);
        var water = f.World.Defs.NeedIndex("water");
        s.Needs[water] = 0.05;
        f.Run(Day(f) * 0.5);
        Assert.True(s.Needs[water] > 0.3, $"water {s.Needs[water]}, {s.Activity}");
        Assert.Equal(5, s.CargoAmount); // the sack went along and still waits for a place
    }

    [Fact]
    public void ACarrierPutsTheLoadDownToWarmItselfAtHome()
    {
        var (f, s) = Laden();
        s.Home = Build(f, "house", Near);
        var warmth = f.World.Defs.NeedIndex("warmth");
        s.Needs[warmth] = 0.05;
        f.Run(Day(f) * 0.5);
        Assert.True(s.Needs[warmth] > 0.3, $"warmth {s.Needs[warmth]}, {s.Activity}");
        Assert.False(s.HasCargo);
    }
}
