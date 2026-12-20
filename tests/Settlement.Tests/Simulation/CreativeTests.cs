using Settlement.Core.Geometry;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Persistence;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

public class CreativeTests
{
    private static GameSimulation Creative() => new(TestData.Defs, 777, creative: true);

    private static Vec2 FreeSpot(GameSimulation sim, string def)
    {
        var start = sim.World.Map.StartPosition;
        for (var r = 10; r < 80; r += 2)
        for (var a = 0; a < 16; a++)
        {
            var p = start + new Vec2(Math.Cos(a * Math.PI / 8), Math.Sin(a * Math.PI / 8)) * r;
            if (sim.World.CheckBuildingPlacement(def, p, 0) == PlacementError.None) return p;
        }
        throw new InvalidOperationException("no room for " + def);
    }

    private static void Run(GameSimulation sim, double seconds)
    {
        for (var i = 0; i < seconds * sim.Clock.TicksPerSecond; i++) sim.StepOnce();
    }

    [Fact]
    public void CreativeGameStartsWithoutThreatsAndWithFullStorages()
    {
        var sim = Creative();
        Assert.True(sim.World.Creative.Enabled);
        Assert.False(sim.World.ThreatsEnabled);
        Run(sim, 1.1);
        foreach (var r in sim.World.Defs.Resources)
            Assert.True(sim.World.StockTotal(r.Id) >= sim.World.Defs.Creative.KeepStock, r.Id);

        var ordinary = new GameSimulation(TestData.Defs, 777);
        Assert.False(ordinary.World.Creative.Enabled);
        Assert.Equal(TestData.Defs.Threats.Enabled, ordinary.World.ThreatsEnabled);
    }

    [Fact]
    public void BuildingIsFreeAndFinishedAtOnce()
    {
        var sim = Creative();
        sim.Enqueue(new SetInfiniteResourcesCommand(false));
        sim.StepOnce();
        var wood = sim.World.StockTotal("wood");
        var completed = 0;
        sim.Events.Subscribe<BuildingCompleted>(_ => completed++);

        sim.Enqueue(new PlaceBuildingCommand("barracks", FreeSpot(sim, "barracks"), 0));
        sim.StepOnce();

        var barracks = sim.World.Buildings.Single(b => b.DefId == "barracks");
        Assert.True(sim.World.IsComplete(barracks.Id));
        Assert.Equal(1, completed);
        Assert.Equal(wood, sim.World.StockTotal("wood"));
        Assert.Equal(sim.World.Defs.Building("barracks").Hp, sim.World.GetState(barracks.Id)!.Hp);
    }

    [Fact]
    public void ResearchAllAndInstantUpgrade()
    {
        var sim = Creative();
        sim.Enqueue(new ResearchAllCommand());
        sim.StepOnce();
        Assert.All(sim.World.Defs.Techs, t => Assert.True(sim.World.Research.IsDone(t.Id)));

        var store = sim.World.Buildings.First(b => b.DefId == "storehouse");
        sim.Enqueue(new UpgradeBuildingCommand(store.Id));
        sim.StepOnce();
        Assert.Equal(2, sim.World.GetState(store.Id)!.Level);
        Assert.Null(sim.World.GetState(store.Id)!.Upgrade);
    }

    [Fact]
    public void SeasonAndWeatherCanBeFixed()
    {
        var sim = Creative();
        var winter = sim.World.Defs.Seasons.Count - 1;
        var rain = sim.World.Defs.Weather.Count - 1;
        sim.Enqueue(new SetSeasonCommand(winter));
        sim.Enqueue(new SetWeatherCommand(rain));
        Run(sim, 1);
        Assert.Equal(winter, sim.World.Climate.Season);
        Assert.Equal(rain, sim.World.Climate.Weather);

        // Stays fixed across days.
        Run(sim, sim.World.Defs.Calendar.SecondsPerDay * 2);
        Assert.Equal(winter, sim.World.Climate.Season);
        Assert.Equal(rain, sim.World.Climate.Weather);

        sim.Enqueue(new SetSeasonCommand(null));
        Run(sim, 1);
        Assert.Equal(sim.World.Defs.SeasonIndexOfDay(sim.World.Day), sim.World.Climate.Season);

        sim.Enqueue(new SetSeasonCommand(99));
        var rejected = new List<CommandRejected>();
        sim.Events.Subscribe<CommandRejected>(rejected.Add);
        sim.StepOnce();
        Assert.Single(rejected);
    }

    [Fact]
    public void NewSettlersCanBeOfAnyRace()
    {
        var sim = Creative();
        sim.Enqueue(new ChangePopulationCommand(3, "forestfolk"));
        sim.Enqueue(new ChangePopulationCommand(2, "no_such_race"));
        sim.StepOnce();
        Assert.Equal(3, sim.World.Settlers.Count(s => s.RaceId == "forestfolk"));
        Assert.DoesNotContain(sim.World.Settlers, s => s.RaceId == "no_such_race");
    }

    [Fact]
    public void PopulationAndResourcesCanBeChanged()
    {
        var sim = Creative();
        sim.Enqueue(new SetInfiniteResourcesCommand(false));
        var before = sim.World.SettlerCount;
        sim.Enqueue(new ChangePopulationCommand(5));
        sim.StepOnce();
        Assert.Equal(before + 5, sim.World.SettlerCount);

        Run(sim, 20); // some take jobs and homes
        var removed = new List<SettlerRemoved>();
        sim.Events.Subscribe<SettlerRemoved>(removed.Add);
        sim.Enqueue(new ChangePopulationCommand(-3));
        sim.StepOnce();
        Assert.Equal(before + 2, sim.World.SettlerCount);
        Assert.Equal(3, removed.Count);
        foreach (var b in sim.World.Buildings)
        {
            var st = sim.World.GetState(b.Id)!;
            Assert.All(st.Workers.Concat(st.Residents), id => Assert.NotNull(sim.World.GetSettler(id)));
        }

        var iron = sim.World.StockTotal("iron");
        sim.Enqueue(new AddResourceCommand("iron", 25));
        sim.StepOnce();
        Assert.Equal(iron + 25, sim.World.StockTotal("iron"));
        sim.Enqueue(new AddResourceCommand("iron", -10));
        sim.StepOnce();
        Assert.Equal(iron + 15, sim.World.StockTotal("iron"));
    }

    [Fact]
    public void ThreatsCanBeTurnedOnInCreativeMode()
    {
        var sim = Creative();
        sim.Enqueue(new SetThreatsCommand(true));
        sim.StepOnce();
        Assert.True(sim.World.ThreatsEnabled);
    }

    [Fact]
    public void OrdinaryGameRejectsCreativeTools()
    {
        var sim = new GameSimulation(TestData.Defs, 777);
        var rejected = new List<CommandRejected>();
        sim.Events.Subscribe<CommandRejected>(rejected.Add);
        IGameCommand[] tools =
        [
            new SetInfiniteResourcesCommand(true), new SetSeasonCommand(1), new SetWeatherCommand(1), new SetThreatsCommand(false),
            new AddResourceCommand("wood", 10), new ChangePopulationCommand(3), new ResearchAllCommand(), new FinishAllConstructionCommand(),
        ];
        foreach (var t in tools) sim.Enqueue(t);
        var settlers = sim.World.SettlerCount;
        var wood = sim.World.StockTotal("wood");
        sim.StepOnce();
        Assert.Equal(tools.Length, rejected.Count);
        Assert.All(rejected, r => Assert.Equal(PlacementError.NotAvailable, r.Reason));
        Assert.Equal(settlers, sim.World.SettlerCount);
        Assert.Equal(wood, sim.World.StockTotal("wood"));

        // An ordinary game keeps building with materials and builders.
        sim.Enqueue(new PlaceBuildingCommand("house", FreeSpot(sim, "house"), 0));
        sim.StepOnce();
        Assert.False(sim.World.IsComplete(sim.World.Buildings.Last().Id));
    }

    [Fact]
    public void CreativeSettingsSurviveSaving()
    {
        var sim = Creative();
        sim.Enqueue(new SetWeatherCommand(1));
        sim.Enqueue(new SetInfiniteResourcesCommand(false));
        Run(sim, 2);
        var loaded = SaveFile.Load(TestData.Defs, SaveFile.Write(sim));
        Assert.True(loaded.World.Creative.Enabled);
        Assert.False(loaded.World.Creative.InfiniteResources);
        Assert.Equal(1, loaded.World.Creative.Weather);
        Assert.True(SaveFile.ReadHeader(SaveFile.Write(sim)).Creative);
    }

    [Fact]
    public void CreativeDataIsValidated()
    {
        var ex = Assert.Throws<Settlement.Core.Defs.DefValidationException>(() =>
            TestData.With(s => s with { Creative = s.Creative with { KeepStock = 0, NotInfinite = ["gold_dust"] } }));
        Assert.Contains(ex.Errors, e => e.Contains("keepStock"));
        Assert.Contains(ex.Errors, e => e.Contains("gold_dust"));
    }
}
