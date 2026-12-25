using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;

namespace Settlement.Tests.Presentation;

/// <summary>Icons, parchment and stock warnings of the interface (stage R12b).</summary>
public class InterfaceTests
{
    internal static readonly VisualCatalog Catalog = VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs);

    private static int Covered(IconImage image)
    {
        var n = 0;
        for (var i = 3; i < image.Rgba.Length; i += 4)
            if (image.Rgba[i] > 128) n++;
        return n;
    }

    /// <summary>Mean difference of two icons over parchment, 0..1.</summary>
    private static double Difference(IconImage a, IconImage b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Rgba.Length; i += 4)
            for (var k = 0; k < 3; k++)
            {
                double Over(IconImage m) => 220 + (m.Rgba[i + k] - 220) * (m.Rgba[i + 3] / 255.0);
                sum += Math.Abs(Over(a) - Over(b));
            }
        return sum / (a.Width * a.Height * 3 * 255.0);
    }

    [Fact]
    public void EveryPictureOfTheMenuIsThere()
    {
        var menu = Catalog.Interface.Menu;
        Assert.All(menu.Seasons, s => Assert.True(s.Pictures.Count > 1));
        Assert.NotEmpty(menu.Smoke);
        foreach (var name in menu.Seasons.SelectMany(s => s.Pictures))
            Assert.True(File.Exists(Path.Combine(TestData.RepoRoot, "game", "menu", name + ".webp")), name);
    }

    [Theory]
    [InlineData(1, "winter")]
    [InlineData(4, "spring")]
    [InlineData(7, "summer")]
    [InlineData(10, "autumn")]
    [InlineData(12, "winter")]
    public void MenuFollowsTheMonth(int month, string season) =>
        Assert.All(Catalog.Interface.Menu.PicturesOf(month), p => Assert.StartsWith(season, p));

    [Fact]
    public void MenuPicturesTurnOneIntoAnotherAndGoRound()
    {
        var menu = MenuLook.None with { Hold = 10, Turn = 4 };
        Assert.Equal((0, 0.0), menu.At(0, 3));
        Assert.Equal((0, 0.0), menu.At(10, 3));
        Assert.Equal((0, 0.5), menu.At(12, 3));
        Assert.Equal((1, 0.0), menu.At(14, 3));
        Assert.Equal((2, 0.5), menu.At(40, 3));
        Assert.Equal((0, 0.0), menu.At(42, 3));
        Assert.Equal((0, 0.0), menu.At(500, 1));
    }

    [Theory]
    [InlineData("\"turn\": 0")]
    [InlineData("\"seasons\": [{ \"months\": [1, 2], \"pictures\": [\"a\"] }]")]
    [InlineData("\"shade\": 2")]
    [InlineData("\"focus\": [0.5]")]
    [InlineData("\"smoke\": [[0.5, 1.5]]")]
    public void WrongMenuIsRefused(string part) =>
        Assert.Contains("menu", Assert.Throws<InvalidDataException>(() => InterfaceLook.Parse($$"""{ "menu": { {{part}} } }""", TestData.Defs)).Message);

    [Fact]
    public void EveryResourceAndBuildingHasAnIcon()
    {
        foreach (var r in TestData.Defs.Resources)
            Assert.True(Covered(IconArt.Resource(r, Catalog, 24)) > 40, r.Id);
        foreach (var b in TestData.Defs.Buildings)
            Assert.True(Covered(IconArt.Building(b, Catalog, 48)) > 300, b.Id);
    }

    [Fact]
    public void ResourceIconsAreToldApartWhenSmall()
    {
        var icons = TestData.Defs.Resources.Select(r => (r.Id, Icon: IconArt.Resource(r, Catalog, 24))).ToList();
        for (var i = 0; i < icons.Count; i++)
            for (var j = i + 1; j < icons.Count; j++)
                Assert.True(Difference(icons[i].Icon, icons[j].Icon) > 0.03, $"{icons[i].Id} and {icons[j].Id}: {Difference(icons[i].Icon, icons[j].Icon):0.000}");
    }

    [Fact]
    public void ANewResourceHasAnIconWithoutALook()
    {
        var icon = IconArt.Resource(TestData.Defs.Resources[0] with { Id = "salt", Color = "#ff0000" }, Catalog, 24);
        Assert.True(Covered(icon) > 100);
        var (r, g, b, _) = icon.At(12, 12);
        Assert.True(r > 120 && g < 40 && b < 40);
    }

    [Fact]
    public void TheMiddlesOfThePanelsRepeatWithoutASeam()
    {
        foreach (var patch in new[] { PanelArt.Panel(Catalog.Interface.Colours), PanelArt.Sheet(Catalog.Interface.Colours) })
        {
            var (image, m) = (patch.Image, patch.Margin);
            var last = image.Width - m - 1;
            for (var y = m; y < image.Height - m; y++)
                Assert.True(Math.Abs(image.At(m, y).R - image.At(last, y).R) < 24, $"row {y}");
        }
    }

    [Fact]
    public void TextIsReadable()
    {
        var c = Catalog.Interface.Colours;
        static double Contrast(Settlement.Presentation.Colour.Rgb a, Settlement.Presentation.Colour.Rgb b)
        {
            static double L(Settlement.Presentation.Colour.Rgb x) => 0.2126 * Math.Pow(x.R, 2.2) + 0.7152 * Math.Pow(x.G, 2.2) + 0.0722 * Math.Pow(x.B, 2.2);
            var (p, q) = (L(a), L(b));
            return (Math.Max(p, q) + 0.05) / (Math.Min(p, q) + 0.05);
        }
        Assert.True(Contrast(c.Ink, c.Paper) > 7);
        Assert.True(Contrast(c.Bad, c.Paper) > 4.5);
        Assert.True(Contrast(c.Faint, c.Paper) > 4.5);
        Assert.True(Contrast(c.WoodText, c.Wood) > 4.5);
        Assert.True(Contrast(c.Ink, c.Scarce) > 4.5);
    }

    [Fact]
    public void FoodForLessThanTwoDaysIsScarce()
    {
        var sim = new GameSimulation(TestData.Defs, 7, creative: true);
        var w = sim.World;
        void Leave(string resource, int amount)
        {
            sim.Enqueue(new AddResourceCommand(resource, amount - w.StockTotal(resource)));
            sim.StepOnce();
        }
        foreach (var r in TestData.Defs.Resources.Where(r => r.Needs.ContainsKey("food"))) Leave(r.Id, 0);
        var food = Assert.Single(StockWatch.Scarce(w, Catalog.Interface));
        Assert.Equal("food", food.Need);
        Assert.Equal(0, food.DaysLeft);
        Assert.Contains("bread", food.Resources);
        Assert.Contains("berries", food.Resources);
        Assert.DoesNotContain("grain", food.Resources);
        Leave("bread", 200);
        Assert.Empty(StockWatch.Scarce(w, Catalog.Interface));
    }

    [Fact]
    public void FirewoodIsReckonedForWinterFromAutumnOn()
    {
        var sim = new GameSimulation(TestData.Defs, 7, creative: true);
        var w = sim.World;
        sim.Enqueue(new AddResourceCommand("firewood", -w.StockTotal("firewood")));
        sim.Enqueue(new AddResourceCommand("bread", 200));
        // Enough for the rule's days at autumn's rate, not at winter's.
        var rule = Catalog.Interface.Scarce.Single(r => r.Need == "warmth");
        var need = w.Defs.Needs[w.Defs.NeedIndex("warmth")];
        double Rate(int season) => w.SettlerCount * need.DecayPerDay * w.Defs.Seasons[season].NeedDecay["warmth"] * w.RaceNeedFactor(w.PlayerRace, "warmth");
        var unit = w.Defs.Resource("firewood").Needs["warmth"];
        sim.Enqueue(new AddResourceCommand("firewood", (int)((Rate(2) + Rate(3)) / 2 * rule.Days / unit)));
        void Season(int s) { sim.Enqueue(new SetSeasonCommand(s)); sim.StepOnce(); }
        Season(1);
        Assert.Empty(StockWatch.Scarce(w, Catalog.Interface));
        Season(2);
        Assert.Equal("warmth", Assert.Single(StockWatch.Scarce(w, Catalog.Interface)).Need);
        Season(3);
        Assert.Equal("warmth", Assert.Single(StockWatch.Scarce(w, Catalog.Interface)).Need);
    }

    [Theory]
    [InlineData("""{ "colours": { "ink": "brown" } }""", "ink")]
    [InlineData("""{ "colours": { "sky": "#ffffff" } }""", "sky")]
    [InlineData("""{ "scarce": [ { "need": "love", "days": 2 } ] }""", "love")]
    [InlineData("""{ "scarce": [ { "need": "food", "days": 0 } ] }""", "days")]
    [InlineData("""{ "scarce": [ { "need": "food", "days": 1, "seasons": [ "monsoon" ] } ] }""", "monsoon")]
    [InlineData("""{ "night": 0 }""", "night")]
    [InlineData("""{ "trendDays": 0 }""", "trendDays")]
    [InlineData("""{ "feed": { "lines": 0 } }""", "feed")]
    [InlineData("""{ "years": { "names": [ { "event": "wolves" } ] } }""", "year")]
    [InlineData("""{ "years": { "names": [ { "event": "wolves", "name": "x", "least": 0 } ] } }""", "least")]
    [InlineData("""{ "show": { "seconds": 0 } }""", "show")]
    public void BadInterfaceDataIsReported(string json, string expected) =>
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => InterfaceLook.Parse(json, TestData.Defs)).Message);
}
