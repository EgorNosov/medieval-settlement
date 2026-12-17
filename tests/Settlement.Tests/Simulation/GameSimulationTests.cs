using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;

namespace Settlement.Tests.Simulation;

public class GameSimulationTests
{
    private static GameSimulation NewSim() => new(TestData.Defs, seed: 42);

    [Fact]
    public void CommandIsAppliedOnNextUpdateAndEventDelivered()
    {
        var sim = NewSim();
        var placed = new List<BuildingPlaced>();
        sim.Events.Subscribe<BuildingPlaced>(placed.Add);

        sim.Enqueue(new PlaceBuildingCommand("house", sim.World.Map.StartPosition, 0));
        Assert.Equal(0, sim.World.BuildingCount); // nothing happens until Update
        sim.Update(0.016);

        Assert.Equal(1, sim.World.BuildingCount);
        Assert.Single(placed);
    }

    [Fact]
    public void CommandsWorkWhilePausedButTimeDoesNot()
    {
        var sim = NewSim();
        sim.Clock.Pause();
        sim.Enqueue(new PlaceBuildingCommand("house", sim.World.Map.StartPosition, 0));
        var ticks = sim.Update(5.0);
        Assert.Equal(0, ticks);
        Assert.Equal(0, sim.Clock.CurrentTick);
        Assert.Equal(1, sim.World.BuildingCount);
    }

    [Fact]
    public void GameTimeFollowsClockSpeed()
    {
        var sim = NewSim();
        sim.Clock.SetSpeed(3);
        sim.Update(1.0);
        Assert.Equal(3.0, sim.GameSeconds, 9);
    }

    [Fact]
    public void SameSeedAndCommandsGiveSameWorld()
    {
        GameSimulation Play()
        {
            var sim = NewSim();
            var p = sim.World.Map.StartPosition;
            sim.Enqueue(new PlaceBuildingCommand("house", p, 0));
            sim.Enqueue(new PlaceBuildingCommand("well", p with { X = p.X + 8 }, 0.3));
            sim.Enqueue(new PlaceRoadCommand("dirt_road", p with { Y = p.Y + 6 }, p with { X = p.X + 12, Y = p.Y + 6 }));
            sim.Update(0.5);
            return sim;
        }

        var a = Play();
        var b = Play();
        Assert.Equal(a.World.Buildings.Select(x => (x.Id, x.DefId, x.Position, x.Rotation)),
                     b.World.Buildings.Select(x => (x.Id, x.DefId, x.Position, x.Rotation)));
        Assert.Equal(a.World.RoadCount, b.World.RoadCount);
        Assert.Equal(2, a.World.BuildingCount);
        Assert.Equal(1, a.World.RoadCount);
    }
}
