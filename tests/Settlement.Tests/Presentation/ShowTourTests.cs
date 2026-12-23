using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;

namespace Settlement.Tests.Presentation;

/// <summary>What the camera chooses to look at when it walks by itself.</summary>
public class ShowTourTests
{
    private static readonly ShowRules Rules = new(9, 4, 1.6, 0.8, 2.6, 2.4, 1.7);

    private static GameSimulation Game() => new(TestData.Defs, 7);
    private static LogEntry Line(string id, bool bad = false, bool major = false, int? raid = null) =>
        new(1, id, id) { Bad = bad, Major = major, Place = new EventPlace(new Vec2(50, 60), Raid: raid) };

    [Fact]
    public void TheShowBeginsWithTheWholeSettlementAndStaysItsTime()
    {
        var tour = new ShowTour(Game().World, Rules);
        Assert.True(tour.Advance([], 0));
        Assert.Equal(ShowKind.Overview, tour.Stop!.Kind);
        Assert.False(tour.Advance([], 8.9));
        Assert.True(tour.Advance([], 0.2));
    }

    [Fact]
    public void PeopleAtWorkAreShownInTurnWithoutComingBack()
    {
        var sim = Game();
        var busy = sim.World.Settlers.Take(3).ToList();
        foreach (var s in busy) s.Activity = SettlerActivity.Harvesting;
        var tour = new ShowTour(sim.World, Rules);
        var seen = new List<SettlerId>();
        for (var i = 0; i < 40 && seen.Count < 3; i++)
            if (tour.Advance([], 10) && tour.Stop!.Kind == ShowKind.Person) seen.Add(tour.Stop.Place.Settler!.Value);
        Assert.Equal(busy.Select(s => s.Id.Value), seen.Select(s => s.Value).Order());
    }

    [Fact]
    public void WhenNobodyWorksThePeopleAreShownAllTheSame()
    {
        var sim = Game();
        foreach (var s in sim.World.Settlers) s.Activity = SettlerActivity.Idle;
        var tour = new ShowTour(sim.World, Rules);
        tour.Advance([], 0);
        Assert.True(tour.Advance([], 10));
        Assert.Equal(ShowKind.Person, tour.Stop!.Kind);
    }

    [Fact]
    public void AWorkshopWithSomebodyAtWorkIsShownFromInside()
    {
        var sim = Game();
        var store = sim.World.Buildings.First(b => sim.World.GetState(b.Id)!.IsComplete);
        var worker = sim.World.Settlers.First();
        worker.Activity = SettlerActivity.Producing;
        sim.World.GetState(store.Id)!.Workers.Add(worker.Id);
        var tour = new ShowTour(sim.World, Rules);
        tour.Advance([], 0);
        Assert.True(tour.Advance([], 10));
        Assert.Equal((ShowKind.Building, store.Id), (tour.Stop!.Kind, tour.Stop.Open));
    }

    [Fact]
    public void NewsInterruptButNotAtOnceAndTroubleComesFirst()
    {
        var tour = new ShowTour(Game().World, Rules);
        tour.Advance([], 0);
        var raid = Line("wolves", bad: true, raid: 1);
        Assert.False(tour.Advance([Line("arrived"), raid, Line("built:house")], 1));
        Assert.True(tour.Advance([], 3.1));
        Assert.Same(raid, tour.Stop!.News);
        // Lesser news wait until the raid has been looked at for its whole time.
        var built = Line("built:well");
        Assert.False(tour.Advance([built], 5));
        Assert.True(tour.Advance([], 4.1));
        Assert.Same(built, tour.Stop.News);
        // Lines without a place are no reason to go anywhere.
        Assert.False(tour.Advance([new LogEntry(1, "famine", "x") { Bad = true }], 5));
    }

    [Fact]
    public void SomebodyWhoIsGoneIsLeftAtOnce()
    {
        var sim = Game();
        foreach (var s in sim.World.Settlers) s.Activity = SettlerActivity.Harvesting;
        var tour = new ShowTour(sim.World, Rules);
        while (tour.Stop?.Kind != ShowKind.Person) tour.Advance([], 10);
        var before = tour.Stop;
        Assert.False(tour.Advance([], 0.1));
        for (var i = 0; i < 8 && sim.World.GetSettler(before.Place.Settler!.Value) is not null; i++)
        {
            sim.World.Creative.Enabled = true;
            sim.Enqueue(new ChangePopulationCommand(-1));
            sim.StepOnce();
        }
        Assert.Null(sim.World.GetSettler(before.Place.Settler!.Value));
        Assert.True(tour.Advance([], 0.1));
    }

    [Fact]
    public void TheShowChangesNothingInTheGame()
    {
        var (watched, alone) = (Game(), Game());
        var tour = new ShowTour(watched.World, Rules);
        for (var i = 0; i < 600; i++)
        {
            watched.StepOnce();
            alone.StepOnce();
            tour.Advance([], 1);
        }
        Assert.Equal(SaveFile.Write(alone), SaveFile.Write(watched));
    }
}
