using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>The chronicle of a year, read out of the history.</summary>
public class YearBookTests
{
    private static readonly int Days = TestData.Defs.Calendar.DaysPerYear;

    private static GameSimulation Game(params LogEntry[] lines)
    {
        var sim = new GameSimulation(TestData.Defs, 7);
        sim.World.EventLog.AddRange(lines);
        return sim;
    }

    private static LogEntry Line(long day, string id, string text = "x", int count = 1) => new(day, id, text) { Count = count };

    [Fact]
    public void AYearIsSummedUpFromItsOwnLinesOnly()
    {
        var w = Game(Line(3, "arrived", count: 2), Line(5, "built:house", count: 2), Line(9, "built:well"), Line(12, "built:house"),
            Line(20, "died"), Line(Days, "arrived", count: 9), Line(Days + 1, "built:smithy")).World;
        var page = YearBook.Of(w, 1);
        Assert.Equal("Прибуло: 2, померло: 1.", page.Summary[0]);
        Assert.Equal($"Збудовано: {w.Defs.Building("house").Name} ×3, {w.Defs.Building("well").Name}.", page.Summary[1]);
        Assert.Equal(2, page.Summary.Count);
        Assert.Equal([5, 9, 20], page.Events.Select(e => e.Day)); // the first house and well, not the next house
        Assert.False(page.Over);
        Assert.Equal([Days + 1L], YearBook.Of(w, 2).Events.Select(e => e.Day));
    }

    [Fact]
    public void TheWeightiestEventsStayInTheOrderTheyHappened()
    {
        var lines = Enumerable.Range(0, 12).Select(i => Line(i, "died", $"d{i}")).ToList();
        lines.Add(Line(20, "wolves", "attack"));
        lines.Add(Line(21, "wolves", "beaten off"));
        lines.Add(new LogEntry(30, LogEntry.Diplomacy, "gift"));
        lines.Add(new LogEntry(31, LogEntry.Diplomacy, "war") { Major = true });
        var page = YearBook.Of(Game([.. lines]).World, 1);
        Assert.Equal(YearBook.MainEvents, page.Events.Count);
        Assert.Equal(["beaten off", "war"], page.Events.TakeLast(2).Select(e => e.Text));
        Assert.Equal(page.Events.OrderBy(e => e.Day), page.Events);
    }

    [Fact]
    public void AYearIsOverWithItsLastDayAndTheBookGoesBackAsFarAsTheHistory()
    {
        var sim = Game();
        Assert.Equal(1, YearBook.YearOf(TestData.Defs, Days - 1));
        Assert.Equal(2, YearBook.YearOf(TestData.Defs, Days));
        sim.Clock.RestoreTick((long)(Days * TestData.Defs.Calendar.SecondsPerDay / sim.Clock.TickDuration) + 1);
        sim.StepOnce();
        Assert.True(YearBook.Of(sim.World, 1).Over);
        Assert.True(YearBook.Of(sim.World, 1).Whole);
        Assert.Equal(1, YearBook.First(sim.World));
        sim.World.EventLog.Clear();
        sim.World.EventLog.AddRange(Enumerable.Range(0, TestData.Defs.Threats.LogSize).Select(_ => Line(Days + 4, "arrived")));
        Assert.Equal(2, YearBook.First(sim.World));
        Assert.False(YearBook.Of(sim.World, 2).Whole);
    }

    [Fact]
    public void WarAndPeaceBelongToTheChronicleAlsoAfterLoading()
    {
        var sim = Game();
        var f = sim.World.Diplomacy.Factions[0];
        DiplomacyRules.MakePeace(sim.World, f);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim)).World;
        Assert.True(Assert.Single(YearBook.Of(loaded, 1).Events).Major);
    }
}
