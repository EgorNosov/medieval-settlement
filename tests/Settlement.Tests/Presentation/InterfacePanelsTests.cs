using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Threats;

namespace Settlement.Tests.Presentation;

/// <summary>Trends, resource reports, the message feed and the room for panels (stage R12c).</summary>
public class InterfacePanelsTests
{
    private static List<DayRecord> Days(params int[] stock) =>
        [.. stock.Select((n, i) => new DayRecord { Day = i, Stock = new SortedDictionary<string, int> { ["wood"] = n } })];

    [Theory]
    [InlineData(1, 10, 11, 14, 15)]
    [InlineData(-1, 15, 14, 11, 10)]
    [InlineData(0, 10, 11, 11, 15)] // one day stood still
    [InlineData(0, 10, 12, 11, 15)] // one day fell
    [InlineData(1, 90, 10, 11, 14, 15)] // only the last days count
    public void AStockThatGoesOneWayForDaysHasATrend(int expected, params int[] stock) =>
        Assert.Equal(expected, StockTrend.Of(Days(stock), "wood", 3));

    [Fact]
    public void NoTrendWithoutEnoughKnownDays()
    {
        Assert.Equal(0, StockTrend.Of([], "wood", 3));
        Assert.Equal(0, StockTrend.Of(Days(1, 2, 3), "wood", 3));
        // Days from an older save know no stock.
        var old = Days(1, 2, 3, 4);
        old[1] = new DayRecord { Day = 1 };
        Assert.Equal(0, StockTrend.Of(old, "wood", 3));
    }

    [Fact]
    public void TheDaysRememberWhatLayInTheStores()
    {
        var sim = new GameSimulation(TestData.Defs, 7);
        var perDay = (int)(TestData.Defs.Calendar.SecondsPerDay * sim.Clock.TicksPerSecond);
        for (var i = 0; i <= perDay + 1; i++) sim.StepOnce();
        var day = Assert.Single(sim.World.Stats.History);
        Assert.Equal(TestData.Defs.Resources.Count, day.Stock.Count);
        Assert.Equal(sim.World.StockTotal("coins"), day.Stock["coins"]);
        Assert.True(day.Stock["wood"] > 0);
    }

    [Fact]
    public void AReportTellsWhoMakesAndUsesAResource()
    {
        var sim = new GameSimulation(TestData.Defs, 7, creative: true);
        var w = sim.World;
        sim.Enqueue(new AddResourceCommand("firewood", 30));
        sim.StepOnce();
        var firewood = ResourceReport.Of(w, "firewood");
        var maker = Assert.Single(firewood.Makers);
        Assert.Equal("woodshed", maker.Def.Id);
        Assert.Empty(maker.Standing);
        Assert.Contains(firewood.Uses, u => u is { Kind: ResourceUseKind.Need, Id: "warmth" });
        Assert.Contains(firewood.Uses, u => u.Kind == ResourceUseKind.Fuel);
        Assert.Equal(w.StockTotal("firewood"), firewood.Stores.Sum(s => s.Amount));
        Assert.Contains(ResourceReport.Of(w, "wood").Uses, u => u is { Kind: ResourceUseKind.Recipe, Id: "woodshed" });
        Assert.Contains(ResourceReport.Of(w, "wood").Uses, u => u.Kind == ResourceUseKind.Construction);
        Assert.Contains(ResourceReport.Of(w, "tools").Uses, u => u.Kind == ResourceUseKind.Tools);
        // Grain comes from the farm, though no recipe names it.
        Assert.Contains(ResourceReport.Of(w, "grain").Makers, m => m.Def.Farming is not null);
    }

    [Fact]
    public void EveryResourceButTheCurrencyHasAMaker()
    {
        var w = new GameSimulation(TestData.Defs, 7).World;
        foreach (var r in TestData.Defs.Resources.Where(r => r.Id is not "coins"))
            Assert.True(ResourceReport.Of(w, r.Id).Makers.Count > 0 || r.Price > 0, r.Id);
    }

    [Fact]
    public void EqualEventsBecomeOneLine()
    {
        var feed = new MessageFeed(4, 10);
        feed.Add("sick", "Захворів Іван", new EventPlace(new Vec2(1, 1)));
        feed.Advance(6);
        feed.Add("sick", "Захворіла Олена", new EventPlace(new Vec2(2, 2)));
        var line = Assert.Single(feed.Items);
        Assert.Equal(2, line.Count);
        Assert.Equal("Захворіла Олена", line.Text);
        Assert.Equal(new Vec2(2, 2), line.Place!.At);
        feed.Advance(6);
        Assert.Single(feed.Items);
        feed.Advance(5);
        Assert.Empty(feed.Items);
    }

    [Fact]
    public void WhenThereIsNoRoomTheOldestHarmlessLineGoes()
    {
        var feed = new MessageFeed(3, 10);
        feed.Add("raid", "Напад", bad: true);
        feed.Add("a", "A");
        feed.Add("b", "B");
        feed.Add("c", "C");
        Assert.Equal(["raid", "b", "c"], feed.Items.Select(m => m.Key));
        feed.Remove(feed.Items[1].Id);
        Assert.Equal(["raid", "c"], feed.Items.Select(m => m.Key));
    }

    [Fact]
    public void AMessageFollowsWhatItIsAbout()
    {
        var w = new GameSimulation(TestData.Defs, 7).World;
        var s = w.Settlers.First();
        var gone = new Vec2(3, 4);
        Assert.Equal(s.Position, new EventPlace(gone, Settler: s.Id).Now(w));
        Assert.Equal(gone, new EventPlace(gone, Raid: 99).Now(w));
        var b = w.Buildings.First();
        Assert.Equal(b.Position, new EventPlace(gone, Building: b.Id).Now(w));
    }

    [Fact]
    public void PanelsNeverLieOnEachOther()
    {
        double?[] widths = [null, 440, 480];
        for (var width = 500; width <= 2000; width += 50)
            foreach (var side in widths)
                foreach (var pinned in widths)
                    foreach (var selection in widths)
                        foreach (var newer in new[] { true, false })
                        {
                            var shown = PanelLayout.Fit(width, side, pinned, selection, newer, 10);
                            Assert.False(shown.Side && side is null || shown.Pinned && pinned is null || shown.Selection && selection is null);
                            double?[] open = [shown.Side ? side : null, shown.Pinned ? pinned : null, shown.Selection ? selection : null];
                            Assert.True(open.Sum(x => x ?? 0) + 10 * (open.Count(x => x is not null) + 1) <= width, $"{width}: {shown}");
                            // What the player opened last is always there.
                            if (newer && side is not null) Assert.True(shown.Side);
                            if (!newer && selection is not null) Assert.True(shown.Selection);
                        }
    }

    [Theory]
    [InlineData(1.0, 1280, 720, 1.0)]
    [InlineData(1.25, 1280, 720, 1.25)]
    [InlineData(1.5, 1280, 720, 1.25)] // 853 pixels would be too few for the panels
    [InlineData(1.5, 1600, 900, 1.5)]
    [InlineData(1.0, 800, 600, 0.78125)]
    [InlineData(1.5, 0, 0, 1.5)] // minimized
    public void TheInterfaceIsNeverScaledBeyondWhatFitsTheWindow(double chosen, double width, double height, double expected) =>
        Assert.Equal(expected, PanelLayout.Scale(chosen, width, height), 6);

    [Fact]
    public void ThePinnedPanelGivesWayFirst()
    {
        Assert.Equal(new PanelsShown(true, true, true), PanelLayout.Fit(1600, 460, 440, 440, true, 10));
        Assert.Equal(new PanelsShown(true, false, true), PanelLayout.Fit(1280, 460, 440, 440, true, 10));
        Assert.Equal(new PanelsShown(false, false, true), PanelLayout.Fit(850, 460, 440, 440, false, 10));
        Assert.Equal(new PanelsShown(true, false, false), PanelLayout.Fit(850, 460, 440, 440, true, 10));
    }
}
