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
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Terrains, d.Categories, dup, d.Roads, d.WorldGen));
        Assert.Contains(ex.Errors, e => e.Contains("duplicate id"));
    }

    [Fact]
    public void UnknownCategoryAndBadValuesAreAllReported()
    {
        var d = TestData.Defs;
        var bad = new BuildingDef { Id = "bad", Name = "Bad", Category = "nope", Width = 0, Depth = 3, Color = "red" };
        var ex = Assert.Throws<DefValidationException>(() =>
            new DefDatabase(d.Terrains, d.Categories, [.. d.Buildings, bad], d.Roads, d.WorldGen));
        Assert.Contains(ex.Errors, e => e.Contains("unknown category 'nope'"));
        Assert.Contains(ex.Errors, e => e.Contains("width and depth"));
        Assert.Contains(ex.Errors, e => e.Contains("colour"));
    }

    [Fact]
    public void WorldGenReferencingUnknownTerrainIsRejected()
    {
        var d = TestData.Defs;
        var wg = ValidWorldGen with { Terrain = ValidWorldGen.Terrain with { Forest = "jungle" } };
        var ex = Assert.Throws<DefValidationException>(() => new DefDatabase(d.Terrains, d.Categories, d.Buildings, d.Roads, wg));
        Assert.Contains(ex.Errors, e => e.Contains("jungle"));
    }

    [Fact]
    public void UnorderedLevelsAreRejected()
    {
        var d = TestData.Defs;
        var wg = ValidWorldGen with { Levels = ValidWorldGen.Levels with { Water = 0.9 } };
        Assert.Throws<DefValidationException>(() => new DefDatabase(d.Terrains, d.Categories, d.Buildings, d.Roads, wg));
    }

    [Fact]
    public void MissingDirectoryGivesClearError()
    {
        var ex = Assert.Throws<DefValidationException>(() => DefDatabase.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "no-such-dir")));
        Assert.Contains(ex.Errors, e => e.Contains("file not found"));
    }
}
