using Settlement.Presentation.Buildings;

namespace Settlement.Tests.Presentation;

public class VisualCatalogTests
{
    private static string VisualsDirectory => Path.Combine(TestData.RepoRoot, "data", "visuals");

    [Fact]
    public void EveryBuildingTypeHasALook()
    {
        var catalog = VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs);
        foreach (var def in TestData.Defs.Buildings)
        {
            var look = catalog.Building(def.Id);
            Assert.True(look.WallHeight >= 0 && look.RoofHeight >= 0, def.Id);
        }
        Assert.False(catalog.Building("field").HasMass);
        Assert.True(catalog.Building("watchtower").TotalHeight > catalog.Building("house").TotalHeight);
    }

    [Fact]
    public void TerrainAndRoadLooksLoadFromTheirFiles()
    {
        var catalog = VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs);
        Assert.Equal(6, catalog.Terrain.TexelsPerCell);
        Assert.Equal(2.5, catalog.Roads.SnapRadius);
        // Without the optional files the built-in looks are used.
        var bare = VisualCatalog.Parse("{}", TestData.Defs);
        Assert.Equal(Settlement.Presentation.Roads.RoadLook.Default, bare.Roads);
        Assert.Equal(TestData.Defs.Terrains.Count, bare.Terrain.Materials.Count);
    }

    [Fact]
    public void DefaultsFillMissingValues()
    {
        var catalog = VisualCatalog.Parse("""{ "defaults": { "wallHeight": 4, "roof": "hip" }, "buildings": { "house": { "roofHeight": 1 } } }""", TestData.Defs);
        Assert.Equal(new BuildingLook(4, 1, RoofKind.Hip, "#d9c9a3", null), catalog.Building("house"));
        Assert.Equal(4, catalog.Building("well").WallHeight);
    }

    [Theory]
    [InlineData("""{ "buildings": { "castle": {} } }""", "unknown building 'castle'")]
    [InlineData("""{ "buildings": { "house": { "wallHeight": -1 } } }""", "negative height")]
    [InlineData("""{ "buildings": { "house": { "wallColor": "brown" } } }""", "#rrggbb")]
    public void BrokenDataIsRejected(string json, string message)
    {
        var ex = Assert.Throws<InvalidDataException>(() => VisualCatalog.Parse(json, TestData.Defs));
        Assert.Contains(message, ex.Message);
    }
}
