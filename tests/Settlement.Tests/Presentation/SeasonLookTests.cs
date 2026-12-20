using System.Text.Json;
using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;
using Settlement.Presentation.Seasons;
using Settlement.Core.Defs;

namespace Settlement.Tests.Presentation;

/// <summary>Stage R7: how the seasons look (curves, plants, ground, ice, grade, clothes). Looks only.</summary>
public class SeasonLookTests
{
    private static string VisualsDirectory => Path.Combine(TestData.RepoRoot, "data", "visuals");
    private static readonly Lazy<VisualCatalog> Catalog = new(() => VisualCatalog.LoadFromDirectory(VisualsDirectory, TestData.Defs));
    private static readonly Lazy<FloraAtlas> Atlas = new(() => FloraSprites.Paint(Catalog.Value.Flora, new IsoProjection(), 777));
    private static readonly Lazy<PeopleLook> People = new(() =>
        PeopleLook.LoadFromFile(Path.Combine(VisualsDirectory, PeopleLook.FileName), TestData.Defs));
    private static SeasonLook Look => Catalog.Value.Seasons;
    private static FloraSeasons Flora => Catalog.Value.FloraSeasons;
    private static int Species(string id) => Catalog.Value.Flora.Find(id)!.Index;

    /// <summary>Year position of a day (48 days: spring 0, summer 12, autumn 24, winter 36).</summary>
    private static double Day(double day) => day / TestData.Defs.Calendar.DaysPerYear;

    private static SeasonCurve Curve(string json)
    {
        var errors = new List<string>();
        var c = SeasonCurve.Parse(JsonDocument.Parse(json).RootElement, TestData.Defs, "test", errors);
        Assert.Empty(errors);
        return c;
    }

    // ----- Curves -----

    [Fact]
    public void ACurveEasesBetweenItsKeysAndWrapsRoundTheYear()
    {
        Assert.Equal(0.4, Curve("0.4").At(0.77), 9);
        var c = Curve("""[ ["summer 0", 0], ["autumn 0", 1] ]""");
        Assert.Equal(0, c.At(Day(12)), 9);
        Assert.Equal(1, c.At(Day(24)), 9);
        Assert.Equal(0.5, c.At(Day(18)), 9); // smoothstep is symmetric
        Assert.True(c.At(Day(13)) < 1.0 / 12); // eased: slow at the key
        // From autumn back round through winter and spring to summer.
        Assert.Equal(0.5, c.At(Day(42)), 9);
        Assert.Equal(c.At(Day(3)), c.At(Day(3) + 2), 12);
    }

    [Theory]
    [InlineData("""[ ["summer", 1] ]""")]
    [InlineData("""[ ["midsummer 0.5", 1] ]""")]
    [InlineData("""[ ["summer 1.5", 1] ]""")]
    [InlineData("""[ ["summer 0.5", 2] ]""")]
    [InlineData("1.5")]
    [InlineData("\"x\"")]
    public void ABadCurveIsRefused(string json)
    {
        var errors = new List<string>();
        SeasonCurve.Parse(JsonDocument.Parse(json).RootElement, TestData.Defs, "test", errors);
        Assert.NotEmpty(errors);
    }

    // ----- seasons.json -----

    [Fact]
    public void AStrongGradeOverTheMapIsRefused()
    {
        // Seasons are drawn by the plants, ground and snow: a tint like the old one is not allowed back.
        var e = Assert.Throws<InvalidDataException>(() => SeasonLook.Parse("""{ "grade": { "autumn": "#f2d6aa" } }""", TestData.Defs));
        Assert.Contains("too strong", e.Message);
        Assert.All(Look.Grades, g => Assert.True(Math.Min(g.R, Math.Min(g.G, g.B)) >= SeasonLook.MinGrade));
    }

    [Fact]
    public void WithoutSeasonsJsonNothingChangesOverTheYear()
    {
        var empty = SeasonLook.Empty(TestData.Defs);
        var seasons = new FloraSeasons(Catalog.Value.Flora, empty);
        // Species without a phenology of their own in flora.json follow the (empty) classes.
        var plain = Catalog.Value.Flora.Species.Where(sp => sp.Seasons.Leaf is null && sp.Seasons.Turn is null && sp.Seasons.Fresh is null && sp.Seasons.Bloom is null).ToList();
        Assert.Contains(plain, sp => sp.HasBare);
        for (var y = 0.0; y < 1; y += 0.05)
        {
            foreach (var sp in plain) Assert.Equal(new PlantSeason(1, 0, 0, 0), seasons.State(sp.Index, 0, y));
            Assert.Equal(new GroundState(0, 0, 0, 0), empty.Ground.At(y));
            Assert.Equal(Rgb.White, SeasonGrade.At(empty, TestData.Defs, y));
        }
    }

    // ----- Plants -----

    [Fact]
    public void ADeciduousTreeGoesThroughTheWholeYear()
    {
        var oak = Species("oak");
        var spring = Flora.State(oak, 4, Day(9));
        var summer = Flora.State(oak, 4, Day(18));
        var autumn = Flora.State(oak, 4, Day(30));
        var winter = Flora.State(oak, 4, Day(42));
        Assert.True(spring.Fresh > 0.5 && spring.Leaf > 0.8, $"{spring}");
        Assert.True(summer.Leaf > 0.99 && summer.Turn < 0.01 && summer.Fresh < 0.5, $"{summer}");
        Assert.True(autumn.Turn > 0.5, $"{autumn}");
        Assert.True(winter.Leaf < 0.01, $"{winter}");
        // An evergreen keeps its needles all year.
        for (var d = 0; d < 48; d++) Assert.Equal(1, Flora.State(Species("spruce"), 0, Day(d)).Leaf, 9);
    }

    [Fact]
    public void PlantsOfASpeciesTurnOnDifferentDaysButEachAlwaysTheSame()
    {
        var birch = Species("birch");
        var timings = Enumerable.Range(0, 400).Select(i => FloraSeasons.Timing((uint)(i * 2654435761u), Flora.Buckets)).ToList();
        Assert.Equal(timings, Enumerable.Range(0, 400).Select(i => FloraSeasons.Timing((uint)(i * 2654435761u), Flora.Buckets)).ToList());
        Assert.Equal(Flora.Buckets, timings.Select(t => t.Bucket).Distinct().Count());
        Assert.All(timings, t => Assert.InRange(t.Threshold, 0, 1));
        // While the birches turn, the early group is further on than the late one.
        var early = Flora.State(birch, 0, Day(26));
        var late = Flora.State(birch, Flora.Buckets - 1, Day(26));
        Assert.True(early.Turn > late.Turn, $"{early.Turn} vs {late.Turn}");
        Assert.True(Math.Abs(Flora.Offset(0)) <= Look.Spread + 1e-9);
    }

    [Fact]
    public void TheGpuTableHoldsTheSameStates()
    {
        var bytes = new byte[Catalog.Value.Flora.Species.Count * Flora.Buckets * 4];
        Flora.Fill(Day(30), bytes);
        var oak = Species("oak");
        var st = Flora.State(oak, 3, Day(30));
        var o = (oak * Flora.Buckets + 3) * 4;
        Assert.Equal(Math.Round(st.Leaf * 255), bytes[o]);
        Assert.Equal(Math.Round(st.Turn * 255), bytes[o + 1]);
    }

    [Fact]
    public void FlowersComeInSpringMushroomsAndLeafPilesInAutumnAndSnowHidesLowPlants()
    {
        FloraInstance Plant(string id, uint bits) => new(10, 10, (ushort)Species(id), 0, false, 1, 0, bits);
        int Showing(string id, double year, double snow) => Enumerable.Range(0, 200).Count(i => Flora.Shows(Plant(id, (uint)(i * 2654435761u)), year, snow));
        Assert.True(Showing("mushroom", Day(30), 0) > 150 && Showing("mushroom", Day(6), 0) == 0);
        Assert.True(Showing("leaf_pile", Day(32), 0) > 150 && Showing("leaf_pile", Day(18), 0) == 0);
        Assert.True(Showing("grass", Day(18), 0) == 200);
        // Deeper snow hides more of the low plants, the shortest first; trees always show.
        Assert.True(Showing("grass", Day(42), 0.5) < 200 && Showing("grass", Day(42), 1) < Showing("grass", Day(42), 0.5));
        Assert.Equal(200, Showing("oak", Day(42), 1));
    }

    [Fact]
    public void EveryDeciduousTreeAndBushHasALeaflessDrawingOfTheSameSize()
    {
        var atlas = Atlas.Value;
        var look = Catalog.Value.Flora;
        foreach (var sprite in atlas.Sprites)
        {
            var sp = look.Species[sprite.Species];
            Assert.True(sp.HasBare == sprite.HasBare, $"{sp.Id}: {sp.HasBare} vs {sprite.HasBare}");
            if (!sprite.HasBare) continue;
            Assert.Equal((sprite.Body.Width, sprite.Body.Height), (sprite.Bare.Width, sprite.Bare.Height));
        }
        Assert.True(look.Find("oak")!.HasBare && look.Find("bush")!.HasBare && look.Find("wild_apple")!.HasBare);
        Assert.False(look.Find("spruce")!.HasBare || look.Find("boulder")!.HasBare || look.Find("grass")!.HasBare);
    }

    [Fact]
    public void ABareTreeHidesLessOfWhatIsBehindIt()
    {
        var atlas = Atlas.Value;
        var iso = new IsoProjection();
        var oak = new FloraInstance(50, 50, (ushort)Species("oak"), 0, false, 1, 0, 1);
        var box = FigureCover.PlantBox(atlas, oak, iso);
        int Covered(double leaf)
        {
            var n = 0;
            for (var y = box.MinY; y < box.MaxY; y += 1)
            for (var x = box.MinX; x < box.MaxX; x += 1)
                if (FigureCover.PlantAlphaAt(atlas, oak, iso, new Vec2(x, y), leaf) > 0.5) n++;
            return n;
        }
        var full = Covered(1);
        var half = Covered(0.5);
        var bare = Covered(0);
        Assert.True(full > half && half > bare && bare > 0, $"full {full}, half {half}, bare {bare}");
        Assert.True(bare < full * 0.6, $"bare {bare} of {full}");
    }

    [Fact]
    public void TheCanopyMapMarksDeciduousCrownsApartFromEvergreens()
    {
        var look = Catalog.Value.Flora;
        var oak = new FloraInstance(10, 10, (ushort)Species("oak"), 0, false, 1, 0, 1);
        var spruce = new FloraInstance(30, 10, (ushort)Species("spruce"), 0, false, 1, 0, 1);
        var grass = new FloraInstance(10, 30, (ushort)Species("grass"), 0, false, 1, 0, 1);
        var rg = CanopyBake.Bake([oak, spruce, grass], look, 0, 0, 40, 40, 1);
        byte R(int x, int y) => rg[(y * 40 + x) * 2];
        byte G(int x, int y) => rg[(y * 40 + x) * 2 + 1];
        Assert.True(R(10, 10) > 100 && G(10, 10) > 100, $"oak {R(10, 10)} {G(10, 10)}");
        Assert.True(R(30, 10) == 0 && G(30, 10) > 50, $"spruce {R(30, 10)} {G(30, 10)}");
        Assert.True(R(10, 30) == 0 && G(10, 30) == 0, $"grass {R(10, 30)} {G(10, 30)}");
        Assert.Equal(rg, CanopyBake.Bake([oak, spruce, grass], look, 0, 0, 40, 40, 1));
    }

    // ----- Ground, ice, grade -----

    [Fact]
    public void TheGroundDriesInAutumnTakesLeavesAndThawsWetInSpring()
    {
        var g = Look.Ground;
        Assert.True(g.At(Day(18)).Turn < 0.01 && g.At(Day(18)).Litter < 0.01);
        Assert.True(g.At(Day(34)).Turn > 0.3 && g.At(Day(34)).Litter > 0.8, $"{g.At(Day(34))}");
        Assert.True(g.At(Day(1)).Wet > 0.8 && g.At(Day(18)).Wet < 0.01, $"{g.At(Day(1))} {g.At(Day(18))}");
        Assert.True(g.At(Day(8)).Fresh > 0.6, $"{g.At(Day(8))}");
        Assert.True(g.At(Day(34)).Turn <= g.TurnShare + 1e-9, "the lawn never turns all the way to straw");
    }

    [Fact]
    public void ShallowAndStillWaterFreezesFirst()
    {
        var ice = Look.Ice;
        Assert.Equal(0, ice.Frozen(0, 0, 0), 9);
        Assert.Equal(1, ice.Frozen(0.3, 0, 0), 9);           // shallows
        Assert.Equal(0, ice.Frozen(0.3, 1, 0), 9);           // a deep lake not yet
        Assert.Equal(1, ice.Frozen(1, 1, 0), 9);             // ... but in hard frost
        Assert.Equal(0, ice.Frozen(1, 0.3, 1), 9);           // the middle of a river stays open
        for (var x = 0.0; x <= 1; x += 0.1)
            Assert.True(ice.Frozen(x + 0.05, 0.5, 0.2) >= ice.Frozen(x, 0.5, 0.2));
    }

    [Fact]
    public void TheGradeEasesInWithoutAJump()
    {
        var defs = TestData.Defs;
        Rgb At(double day) => SeasonGrade.At(Look, defs, Day(day));
        for (var s = 0; s < defs.Seasons.Count; s++)
        {
            var start = defs.SeasonStartDay(s);
            var justBefore = At(start - 1e-6 + (start == 0 ? defs.Calendar.DaysPerYear : 0));
            var justAfter = At(start + 1e-6);
            Assert.True(Math.Abs(justBefore.R - justAfter.R) + Math.Abs(justBefore.B - justAfter.B) < 1e-3, $"season {s}");
            Assert.Equal(Look.Grades[s], At(start + defs.Seasons[s].Days * 0.5));
        }
    }

    [Fact]
    public void LeafyShadowsThinOutInWinter()
    {
        Assert.Equal(1, Look.LeafyShadow(Day(18)), 6);
        Assert.Equal(Look.BareShadow, Look.LeafyShadow(Day(42)), 6);
    }

    // ----- People -----

    [Fact]
    public void WinterClothesComeGraduallyAndAlwaysToTheSamePeople()
    {
        var look = People.Value;
        int Dressed(double cold) => Enumerable.Range(1, 300).Count(k => PersonLooks.WearsWinter(look, 777, k, cold));
        Assert.Equal(0, Dressed(0));
        Assert.True(Dressed(0.5) > 0 && Dressed(0.5) < Dressed(1), $"{Dressed(0.5)} / {Dressed(1)}");
        Assert.InRange(Dressed(1), 300 * 0.65, 300 * 0.95);
        for (var k = 1; k < 100; k++)
        {
            Assert.Equal(PersonLooks.WearsWinter(look, 777, k, 0.6), PersonLooks.WearsWinter(look, 777, k, 0.6));
            // Once dressed, colder never undresses.
            if (PersonLooks.WearsWinter(look, 777, k, 0.5)) Assert.True(PersonLooks.WearsWinter(look, 777, k, 0.9));
        }
    }

    [Fact]
    public void TheWinterCloakTakesThePlaceOfWhatIsWornOverTheClothesAndOnTheHead()
    {
        var look = People.Value;
        foreach (var race in TestData.Defs.Races)
        for (var k = 1; k < 40; k++)
        {
            var person = PersonLooks.For(look, race.Id, Appearance.Masculine, 777, k);
            var winter = PersonLooks.InWinter(look, person);
            Assert.Single(winter.Parts, p => p.Slot == PersonSlot.Over);
            Assert.Contains("winter_cloak", winter.Worn(PersonSlot.Over)!.Id);
            Assert.DoesNotContain(winter.Parts, p => p.Slot is PersonSlot.Headwear or PersonSlot.Ornament);
            Assert.Equal(winter.Parts.Select(p => p.Slot).OrderBy(s => s), winter.Parts.Select(p => p.Slot));
            Assert.Equal(person.Tints, winter.Tints);
            Assert.Equal(person.Parts.Where(p => p.Slot is PersonSlot.Body or PersonSlot.Legs), winter.Parts.Where(p => p.Slot is PersonSlot.Body or PersonSlot.Legs));
        }
    }
}
