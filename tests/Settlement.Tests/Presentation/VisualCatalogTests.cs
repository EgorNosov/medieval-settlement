using Settlement.Presentation.Buildings;

namespace Settlement.Tests.Presentation;

public class VisualCatalogTests
{
    private static string VisualsDirectory => Path.Combine(TestData.RepoRoot, "data", "visuals");
    private static readonly Lazy<VisualCatalog> Catalog = new(() => VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs));

    [Fact]
    public void EveryBuildingTypeHasALookWithItsOwnArchitecture()
    {
        var catalog = Catalog.Value;
        foreach (var def in TestData.Defs.Buildings)
        {
            var look = catalog.Building(def.Id);
            Assert.NotEmpty(look.Variants);
            if (def.Field || def.Graves > 0) continue; // plots without walls
            Assert.True(look.HasMass, def.Id);
            Assert.All(look.Variants, v => Assert.Contains(v.Parts, p => p.Kind is PartKind.Body or PartKind.Canopy));
        }
        Assert.False(catalog.Building("field").HasMass);
        Assert.True(catalog.Building("watchtower").TotalHeight > catalog.Building("house").TotalHeight);
        // The windmill is recognisable by its sails, the woodshed by its open front.
        Assert.All(catalog.Building("mill").Variants, v => Assert.Contains(v.Parts, p => p.Kind == PartKind.Sails));
        Assert.All(catalog.Building("woodshed").Variants, v => Assert.Contains(v.Parts, p => p.Open == OpenSides.Front));
    }

    [Fact]
    public void BuildingsWithUpgradesLookDifferentAtHigherLevels()
    {
        var catalog = Catalog.Value;
        foreach (var def in TestData.Defs.Buildings.Where(d => d.Levels.Count > 0))
        {
            var look = catalog.Building(def.Id);
            Assert.True(look.Levels.ContainsKey(2), def.Id);
            Assert.NotEqual(look.VariantsAt(1), look.VariantsAt(2));
            Assert.Same(look.VariantsAt(2), look.VariantsAt(5));
        }
    }

    [Fact]
    public void MaterialsDecorAndComboPropsResolve()
    {
        var catalog = Catalog.Value;
        Assert.Equal(MaterialPattern.Door, catalog.Style.Material(catalog.Style.DoorMaterial).Pattern);
        Assert.Equal(MaterialPattern.Window, catalog.Style.Material(catalog.Style.WindowMaterial).Pattern);
        for (var i = 0; i < catalog.Style.Materials.Count; i++) Assert.Equal(i, catalog.Style.Materials[i].Index);
        Assert.All(TestData.Defs.Buildings.Where(d => !d.Field && !d.Wall && !d.Gate), d => Assert.NotEmpty(catalog.Building(d.Id).Decor));
        Assert.All(TestData.Defs.Buildings.SelectMany(d => catalog.Building(d.Id).Decor), r => Assert.True(catalog.Flora.Species[r.Prop].Prop));
        Assert.Equal("log_cart", catalog.Flora.Species[catalog.ComboProp("timber_yard")!.Value].Id);
        Assert.All(catalog.ComboProps.Values, p => Assert.True(catalog.Flora.Species[p].Prop));
        // Every combination of the game has a visible sign.
        Assert.All(TestData.Defs.Combos, c => Assert.NotNull(catalog.ComboProp(c.Id)));
    }

    [Fact]
    public void TerrainAndRoadLooksLoadFromTheirFiles()
    {
        var catalog = Catalog.Value;
        Assert.Equal(6, catalog.Terrain.TexelsPerCell);
        Assert.Equal(2.5, catalog.Roads.SnapRadius);
        // Without the optional files the built-in looks are used.
        var bare = VisualCatalog.Parse("{}", TestData.Defs);
        Assert.Equal(Settlement.Presentation.Roads.RoadLook.Default, bare.Roads);
        Assert.Equal(TestData.Defs.Terrains.Count, bare.Terrain.Materials.Count);
        Assert.True(bare.Building("house").HasMass);
        Assert.Empty(bare.ComboProps);
    }

    [Fact]
    public void DefaultsFillMissingValues()
    {
        var catalog = VisualCatalog.Parse("""
            { "defaults": { "wallHeight": 4, "shape": "hip" },
              "buildings": { "house": { "variants": [ { "parts": [ { "roofHeight": 1 }, { "kind": "chimney", "box": [0.3, 0, 0.1, 0.1] } ] } ] } } }
            """, TestData.Defs);
        var parts = catalog.Building("house").Variants[0].Parts;
        Assert.Equal((4.0, 1.0, RoofKind.Hip, true), (parts[0].WallHeight, parts[0].RoofHeight, parts[0].Roof, parts[0].Door));
        // A chimney has a flat top, no door and no overhang by default.
        Assert.Equal((RoofKind.Flat, false, 0.0), (parts[1].Roof, parts[1].Door, parts[1].Overhang));
        Assert.Equal(4, catalog.Building("well").Variants[0].Parts[0].WallHeight);
    }

    [Theory]
    [InlineData("""{ "buildings": { "castle": {} } }""", "unknown building 'castle'")]
    [InlineData("""{ "buildings": { "house": { "variants": [ { "parts": [ { "wallHeight": -1 } ] } ] } } }""", "negative")]
    [InlineData("""{ "materials": { "mud": { "color": "brown" } } }""", "#rrggbb")]
    [InlineData("""{ "buildings": { "house": { "variants": [ { "parts": [ { "wall": "gold" } ] } ] } } }""", "unknown material 'gold'")]
    [InlineData("""{ "buildings": { "house": { "variants": [ { "parts": [ { "box": [0.4, 0, 0.5, 1] } ] } ] } } }""", "inside the footprint")]
    [InlineData("""{ "buildings": { "house": { "decor": [ { "prop": "dragon" } ] } } }""", "unknown prop 'dragon'")]
    [InlineData("""{ "buildings": { "house": { "levels": { "1": [] } } } }""", "level '1'")]
    [InlineData("""{ "combos": { "castle_road": "barrel" } }""", "unknown combination")]
    [InlineData("""{ "combos": { "timber_yard": "dragon" } }""", "unknown prop 'dragon'")]
    public void BrokenDataIsRejected(string json, string message)
    {
        var flora = File.ReadAllText(Path.Combine(VisualsDirectory, "flora.json"));
        var ex = Assert.Throws<InvalidDataException>(() => VisualCatalog.Parse(json, TestData.Defs, floraJson: flora));
        Assert.Contains(message, ex.Message);
    }
}
