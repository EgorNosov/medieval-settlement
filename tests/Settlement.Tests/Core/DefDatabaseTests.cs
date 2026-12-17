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
}
