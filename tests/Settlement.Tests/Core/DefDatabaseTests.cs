using Settlement.Core.Defs;

namespace Settlement.Tests.Core;

public class DefDatabaseTests
{
    private static readonly WorldGenSettings ValidWorldGen = TestData.Defs.WorldGen;

    [Fact]
    public void ShippedDefinitionsLoadAndValidate()
    {
        var defs = DefDatabase.LoadFromDirectory(TestData.DefsDirectory);
        Assert.Equal(9, defs.Categories.Count); // all categories from GDD §3.2
        Assert.True(defs.Buildings.Count >= 3);
        Assert.NotEmpty(defs.Roads);
        Assert.Contains(defs.Terrains, t => t.Water);
        Assert.Contains(defs.Terrains, t => t.Buildable);
    }

    [Fact]
    public void DuplicateBuildingIdIsRejected()
    {
        var d = TestData.Defs;
        var dup = d.Buildings.Concat([d.Buildings[0]]).ToList();
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { Buildings = dup }));
        Assert.Contains(ex.Errors, e => e.Contains("duplicate id"));
    }

    [Fact]
    public void UnknownCategoryAndBadValuesAreAllReported()
    {
        var d = TestData.Defs;
        var bad = new BuildingDef { Id = "bad", Name = "Bad", Category = "nope", Width = 0, Depth = 3, Color = "red" };
        var ex = Assert.Throws<DefValidationException>(() =>
            new DefDatabase(d.Set with { Buildings = [.. d.Buildings, bad] }));
        Assert.Contains(ex.Errors, e => e.Contains("unknown category 'nope'"));
        Assert.Contains(ex.Errors, e => e.Contains("width and depth"));
        Assert.Contains(ex.Errors, e => e.Contains("colour"));
    }

    [Fact]
    public void WorldGenReferencingUnknownTerrainIsRejected()
    {
        var d = TestData.Defs;
        var wg = ValidWorldGen with { Terrain = ValidWorldGen.Terrain with { Forest = "jungle" } };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { WorldGen = wg }));
        Assert.Contains(ex.Errors, e => e.Contains("jungle"));
    }

    [Fact]
    public void MarshOutsideTheLowlandOrWithAnUnknownTerrainIsRejected()
    {
        var d = TestData.Defs;
        var high = ValidWorldGen with { Marsh = ValidWorldGen.Marsh! with { MaxElevation = 0.95 } };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { WorldGen = high }));
        Assert.Contains(ex.Errors, e => e.Contains("marsh.maxElevation"));
        var unknown = ValidWorldGen with { Terrain = ValidWorldGen.Terrain with { Marsh = "bog" } };
        ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { WorldGen = unknown }));
        Assert.Contains(ex.Errors, e => e.Contains("'bog'"));
    }

    [Fact]
    public void UnorderedLevelsAreRejected()
    {
        var d = TestData.Defs;
        var wg = ValidWorldGen with { Levels = ValidWorldGen.Levels with { Water = 0.9 } };
        Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { WorldGen = wg }));
    }

    [Fact]
    public void MissingDirectoryGivesClearError()
    {
        var ex = Assert.Throws<DefValidationException>(() => DefDatabase.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "no-such-dir")));
        Assert.Contains(ex.Errors, e => e.Contains("file not found"));
    }

    [Fact]
    public void ShippedEconomyDataIsComplete()
    {
        var d = TestData.Defs;
        Assert.NotNull(d.RecipeFor("mill"));
        Assert.NotNull(d.RecipeFor("bakery"));
        Assert.NotNull(d.RecipeFor("smithy"));
        Assert.True(d.TryGetNeedIndex("food", out _));
        Assert.Equal(7, d.Needs.Count); // food, water, housing, warmth, clothing, safety, leisure (GDD)
        Assert.True(d.Calendar.SecondsPerDay > 0 && d.Calendar.DaysPerYear > 0);
    }

    [Fact]
    public void BrokenRecipesAreRejected()
    {
        var d = TestData.Defs;
        var recipes = new List<RecipeDef>(d.Recipes)
        {
            new() { Id = "r1", Building = "nowhere", Outputs = new() { ["bread"] = 1 }, WorkTime = 1 },
            new() { Id = "r2", Building = "house", Outputs = new() { ["gold"] = 1 }, WorkTime = 0 },
            new() { Id = "r3", Building = "woodcutter", Outputs = new() { ["wood"] = 1 }, WorkTime = 1 },
            new() { Id = "r4", Building = "mill", Outputs = new() { ["flour"] = 1 }, WorkTime = 1 },
        };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { Recipes = recipes }));
        Assert.Contains(ex.Errors, e => e.Contains("unknown building 'nowhere'"));
        Assert.Contains(ex.Errors, e => e.Contains("'house' has no workers"));
        Assert.Contains(ex.Errors, e => e.Contains("unknown resource 'gold'"));
        Assert.Contains(ex.Errors, e => e.Contains("workTime must be positive"));
        Assert.Contains(ex.Errors, e => e.Contains("already harvests"));
        Assert.Contains(ex.Errors, e => e.Contains("more than one recipe"));
    }

    [Fact]
    public void BrokenNeedsAreRejected()
    {
        var d = TestData.Defs;
        var bad = new NeedDef { Id = "x", Name = "X", Kind = NeedKind.Visit, DecayPerDay = -1, SeekBelow = 2, AtHome = true };
        var needs = d.NeedSettings with { Needs = [.. d.NeedSettings.Needs, bad], FoodNeed = "meat" };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { Needs = needs }));
        Assert.Contains(ex.Errors, e => e.Contains("decayPerDay"));
        Assert.Contains(ex.Errors, e => e.Contains("seekBelow"));
        Assert.Contains(ex.Errors, e => e.Contains("atHome"));
        Assert.Contains(ex.Errors, e => e.Contains("foodNeed 'meat'"));
    }

    [Fact]
    public void ShippedStage4DataIsComplete()
    {
        var d = TestData.Defs;
        Assert.Equal(4, d.Seasons.Count);
        Assert.True(d.Weather.Count >= 4);
        Assert.True(d.TryGetCrop("grain", out var grain) && grain.Resource == "grain");
        Assert.True(d.TryGetCrop("flax", out _));
        Assert.NotNull(d.Building("farm").Farming);
        Assert.True(d.Building("field").Field);
        Assert.NotNull(d.Building("school").Research);
        Assert.Equal("commerce", d.Building("trading_post").RequiresTech);
        Assert.NotEmpty(d.Building("house").Levels);
        Assert.True(d.Resource(d.Trade.Currency).Price == 0);
        Assert.All(d.Trade.Goods, g => Assert.True(d.Resource(g.Resource).Price > 0));
        Assert.Null(d.RecipeFor("farm")); // stage 3 TEMP recipe is gone
        Assert.False(d.TryGetBuilding("flax_farm", out _));
    }

    [Fact]
    public void BrokenClimateAndCropsAreRejected()
    {
        var d = TestData.Defs;
        var seasons = d.Seasons.Select((s, i) => i == 0 ? s with { Days = s.Days + 1, NeedDecay = new() { ["hunger"] = 2 } } : s).ToList();
        var weather = d.Weather.Select((w, i) => i == 0 ? w with { Chance = new() { ["monsoon"] = 1 }, WalkSpeed = 0 } : w).ToList();
        var crops = new List<CropDef>(d.Crops) { new() { Id = "rice", Resource = "rice", GrowDays = 0, SowSeasons = ["monsoon"] } };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with
        {
            Climate = new ClimateSettings { Seasons = seasons, Weather = weather },
            Crops = crops,
        }));
        Assert.Contains(ex.Errors, e => e.Contains("season days add up to"));
        Assert.Contains(ex.Errors, e => e.Contains("unknown need 'hunger'"));
        Assert.Contains(ex.Errors, e => e.Contains("unknown season 'monsoon'"));
        Assert.Contains(ex.Errors, e => e.Contains("walkSpeed"));
        Assert.Contains(ex.Errors, e => e.Contains("crop 'rice': unknown resource"));
        Assert.Contains(ex.Errors, e => e.Contains("crop 'rice': growDays"));
    }

    [Fact]
    public void BrokenTechsLevelsAndTradeAreRejected()
    {
        var d = TestData.Defs;
        var techs = new List<TechDef>(d.Techs)
        {
            new() { Id = "a", Cost = 10, Requires = ["b"] },
            new() { Id = "b", Cost = 10, Requires = ["a"] },
            new() { Id = "c", Cost = 0, Requires = ["zzz"] },
        };
        var buildings = d.Set.Buildings.Select(b => b.Id == "house"
            ? b with { RequiresTech = "magic", Levels = [new LevelDef { Cost = new() { ["gold"] = 5 }, WorkSpeed = 0 }] }
            : b).ToList();
        var trade = d.Trade with { Currency = "gold", Markup = 0.5, Goods = [new CaravanGoods { Resource = "coins", Amount = 0 }] };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Set with { Techs = techs, Buildings = buildings, Trade = trade }));
        Assert.Contains(ex.Errors, e => e.Contains("prerequisites form a loop"));
        Assert.Contains(ex.Errors, e => e.Contains("requires unknown tech 'zzz'"));
        Assert.Contains(ex.Errors, e => e.Contains("tech 'c': cost"));
        Assert.Contains(ex.Errors, e => e.Contains("requiresTech 'magic'"));
        Assert.Contains(ex.Errors, e => e.Contains("level 2: bad cost 'gold'"));
        Assert.Contains(ex.Errors, e => e.Contains("workSpeed must be positive"));
        Assert.Contains(ex.Errors, e => e.Contains("currency 'gold'"));
        Assert.Contains(ex.Errors, e => e.Contains("markup"));
        Assert.Contains(ex.Errors, e => e.Contains("goods 'coins'"));
    }
}
