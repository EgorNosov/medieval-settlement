using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Farming;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Fields, soils, sowing, growth, harvest and crop losses (stage 4).</summary>
public class FarmingTests
{
    private static readonly Vec2 FarmPos = new(70, 40);
    private static readonly Vec2 FieldPos = new(88, 40);

    private static EconomyFixture Village(int settlers = 3) => new(settlers, wood: 0, stone: 0, forest: false);

    private static BuildingId Build(EconomyFixture f, string defId, Vec2 at) =>
        f.World.AddBuilding(defId, at, 0, complete: true).Id;

    private static FieldState Field(EconomyFixture f, BuildingId id) => f.World.GetState(id)!.Field!;

    [Fact]
    public void FarmersSowInSpringAndBringTheRipeHarvestToStorage()
    {
        var f = Village();
        var farm = Build(f, "farm", FarmPos);
        var id = Build(f, "field", FieldPos);
        ClimateTests.SetClimate(f.World, "spring");

        f.RunUntil(() => Field(f, id).Stage == FieldStage.Growing, 200);
        Assert.Equal("grain", Field(f, id).Growing);
        Assert.Equal(WorkStatus.NoFieldWork, f.World.GetState(farm)!.Status); // nothing else to do now

        // Almost grown (growth speed is checked separately; the test village has no food for 10 days).
        Field(f, id).Growth = 0.99;
        var ripe = new List<CropRipe>();
        f.Sim.Events.Subscribe<CropRipe>(ripe.Add);
        f.RunUntil(() => ripe.Count > 0, f.World.Defs.Calendar.SecondsPerDay);
        var harvest = ripe[0].Amount;
        Assert.InRange(harvest, 1, 86); // 144 m² × 60 / 100 m² × fertility 1 × health ≤ 1
        // The next sowing takes its seed out of it (stage С1).
        try { f.RunUntil(() => f.Stock("grain") + f.World.Stats.TotalConsumed("grain") >= harvest, 600); }
        catch (Exception)
        {
            var st = f.World.GetState(farm)!;
            throw new Xunit.Sdk.XunitException($"grain {f.Stock("grain")} of {harvest}, field {Field(f, id).Stage} {Field(f, id).Remaining} claimed {Field(f, id).Claimed}, farm {st.Status} workers {st.Workers.Count}, " +
                string.Join(" ", f.World.Settlers.Select(s => $"{s.Activity}/{s.CargoAmount}/{s.Workplace}")) + $" day {f.World.Day} {f.World.Season.Id}");
        }
        Assert.Equal(harvest, f.World.Stats.TotalProduced("grain"));
        Assert.NotEqual(FieldStage.Ripe, Field(f, id).Stage); // emptied and back to fallow (or sown again)
    }

    [Fact]
    public void GrowthTakesTheCropsDaysAtSeasonSpeed()
    {
        var f = Village(settlers: 0);
        var id = Build(f, "field", FieldPos);
        var field = Field(f, id);
        field.Stage = FieldStage.Growing;
        field.Growing = "grain";
        ClimateTests.SetClimate(f.World, "summer"); // growth 1.2, clear weather 1

        f.Run(f.World.Defs.Calendar.SecondsPerDay / 2);
        // Half a day at 1.2 of a 10-day crop.
        Assert.Equal(0.5 * 1.2 / 10, field.Growth, 3);
    }

    [Fact]
    public void YieldFollowsSoilFertility()
    {
        var f = Village(settlers: 0);
        TestData.Paint(f.World, "sand", 0, 0, 20, 20); // x, y 0…42 m
        var rich = Build(f, "field", FieldPos);
        var poor = Build(f, "field", new Vec2(20, 20));
        var grass = f.World.Defs.Terrain(f.World.Defs.TerrainIndexOf("grass")).Fertility;
        var sand = f.World.Defs.Terrain(f.World.Defs.TerrainIndexOf("sand")).Fertility;
        Assert.Equal(grass, Field(f, rich).Fertility, 3);
        Assert.Equal(sand, Field(f, poor).Fertility, 3);

        var crop = f.World.Defs.Crop("grain");
        Assert.Equal(86, Field(f, rich).ExpectedYield(crop.YieldPer100M2));
        Assert.True(Field(f, poor).ExpectedYield(crop.YieldPer100M2) < 30);

        // The map's soil layer scales it further.
        var world = TestData.FlatWorld(20);
        for (var y = 0; y < 20; y++)
        for (var x = 0; x < 20; x++)
            world.Map.SetSoil(x, y, 0.5f);
        var half = world.AddBuilding("field", new Vec2(20, 20), 0, complete: true).Id;
        Assert.Equal(grass * 0.5, world.GetState(half)!.Field!.Fertility, 3);
    }

    [Fact]
    public void NothingIsSownOutsideTheCropsSeasons()
    {
        var f = Village();
        var farm = Build(f, "farm", FarmPos);
        var id = Build(f, "field", FieldPos);
        ClimateTests.SetClimate(f.World, "autumn");
        f.Run(120);
        Assert.Equal(FieldStage.Fallow, Field(f, id).Stage);
        Assert.Equal(WorkStatus.NoFieldWork, f.World.GetState(farm)!.Status);
        Assert.True(f.World.GetState(farm)!.Workers.Count <= 1);
    }

    [Fact]
    public void WinterDestroysCropsLeftInTheField()
    {
        var f = Village(settlers: 0); // nobody to reap
        var id = Build(f, "field", FieldPos);
        var field = Field(f, id);
        field.Stage = FieldStage.Ripe;
        field.Growing = "grain";
        field.Remaining = 40;
        field.Health = 0.5;
        var lost = new List<CropLost>();
        f.Sim.Events.Subscribe<CropLost>(lost.Add);
        ClimateTests.SetClimate(f.World, "winter");

        // Winter takes all crop health in a day (cropDamage 1); SetClimate holds for day 0 only.
        f.Run(f.World.Defs.Calendar.SecondsPerDay * 0.4);
        Assert.Equal(FieldStage.Ripe, field.Stage);
        Assert.InRange(field.Health, 0.05, 0.15);
        f.Run(f.World.Defs.Calendar.SecondsPerDay * 0.2);
        Assert.Equal(FieldStage.Fallow, field.Stage);
        Assert.Equal(0, field.Remaining);
        Assert.Single(lost);
    }

    [Fact]
    public void FrostLowersCropHealthAndTheYield()
    {
        var f = Village(settlers: 0);
        var id = Build(f, "field", FieldPos);
        var field = Field(f, id);
        field.Stage = FieldStage.Growing;
        field.Growing = "grain";
        ClimateTests.SetClimate(f.World, "spring", "frost");
        f.Run(f.World.Defs.Calendar.SecondsPerDay / 2);
        Assert.Equal(1 - 0.1 / 2, field.Health, 2);
        Assert.True(field.ExpectedYield(40) < 58);
    }

    [Fact]
    public void StockLimitStopsNewSowingButNotReaping()
    {
        var f = Village();
        var farm = Build(f, "farm", FarmPos);
        var fallow = Build(f, "field", FieldPos);
        var ripe = Build(f, "field", new Vec2(70, 22));
        Field(f, ripe).Stage = FieldStage.Ripe;
        Field(f, ripe).Growing = "grain";
        Field(f, ripe).Remaining = 12;
        ClimateTests.SetClimate(f.World, "spring");
        f.Sim.Enqueue(new SetStockLimitCommand(farm, 0));

        f.RunUntil(() => f.Stock("grain") == 12, 400);
        Assert.Equal(FieldStage.Fallow, Field(f, fallow).Stage);
    }

    [Fact]
    public void PlayerChoosesTheCropOfAField()
    {
        var f = Village();
        Build(f, "farm", FarmPos);
        var id = Build(f, "field", FieldPos);
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        ClimateTests.SetClimate(f.World, "spring");

        f.Sim.Enqueue(new SetFieldCropCommand(id, "flax"));
        f.Sim.Enqueue(new SetFieldCropCommand(id, "rice"));
        f.Sim.Enqueue(new SetFieldCropCommand(f.Store, "flax"));
        f.RunUntil(() => Field(f, id).Stage == FieldStage.Growing, 200);
        Assert.Equal("flax", Field(f, id).Growing);
        Assert.Equal(2, rejected.Count);
        Assert.All(rejected, r => Assert.Equal(PlacementError.NotAvailable, r.Reason));
    }

    [Fact]
    public void FieldsDoNotBlockWalkingAndFarmsOnlyTendFieldsInRange()
    {
        var f = Village();
        var farm = Build(f, "farm", FarmPos);
        var near = Build(f, "field", FieldPos);
        var far = Build(f, "field", new Vec2(20, 110)); // ~85 m away, radius 40
        Assert.True(f.World.Nav.IsWalkable(FieldPos));
        Assert.Equal(FieldPos, f.World.AccessPoint(near));
        ClimateTests.SetClimate(f.World, "spring");

        f.RunUntil(() => Field(f, near).Stage == FieldStage.Growing, 200);
        f.Run(60);
        Assert.Equal(FieldStage.Fallow, Field(f, far).Stage);
        Assert.NotNull(f.World.GetState(farm));
    }

    [Fact]
    public void DemolishingAFieldBeingWorkedReleasesTheFarmer()
    {
        var f = Village(settlers: 1);
        Build(f, "farm", FarmPos);
        var id = Build(f, "field", FieldPos);
        ClimateTests.SetClimate(f.World, "spring");
        f.RunUntil(() => f.World.Settlers.Any(s => s.Activity == Settlement.Simulation.Population.SettlerActivity.Sowing), 200);
        f.Sim.Enqueue(new DemolishBuildingCommand(id));
        f.Run(5);
        Assert.Null(f.World.GetBuilding(id));
        Assert.All(f.World.Settlers, s => Assert.DoesNotContain(s.Reservations, r => r.Kind == Settlement.Simulation.Population.ReservationKind.FieldWork));
    }
}
