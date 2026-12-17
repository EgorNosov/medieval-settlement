using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Roads;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Placement rules on a flat 100 x 100 m grass world (house = 6 x 5 m).</summary>
public class PlacementTests
{
    private const double Deg = Math.PI / 180;
    private readonly GameWorld _world = TestData.FlatWorld();
    private readonly EventBus _bus = new();
    private readonly List<IDomainEvent> _events = [];

    public PlacementTests()
    {
        _bus.Subscribe<BuildingPlaced>(_events.Add);
        _bus.Subscribe<BuildingMoved>(_events.Add);
        _bus.Subscribe<BuildingRemoved>(_events.Add);
        _bus.Subscribe<RoadPlaced>(_events.Add);
        _bus.Subscribe<RoadRemoved>(_events.Add);
        _bus.Subscribe<CommandRejected>(_events.Add);
    }

    private void Run(IGameCommand cmd)
    {
        cmd.Execute(new CommandContext(_world, _bus, 0));
        _bus.Flush();
    }

    private PlacementError LastRejection => Assert.IsType<CommandRejected>(_events[^1]).Reason;

    [Fact]
    public void BuildingIsPlacedOnFreeLand()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        var placed = Assert.IsType<BuildingPlaced>(Assert.Single(_events));
        Assert.Equal("house", placed.Building.DefId);
        Assert.Equal(1, _world.BuildingCount);
        Assert.Equal(6, placed.Building.Footprint.Width);
    }

    [Fact]
    public void OverlappingBuildingIsRejected()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Run(new PlaceBuildingCommand("house", new Vec2(53, 51), 0));
        Assert.Equal(PlacementError.OverlapsBuilding, LastRejection);
        Assert.Equal(1, _world.BuildingCount);
    }

    [Fact]
    public void AdjacentBuildingsMayTouch()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Run(new PlaceBuildingCommand("house", new Vec2(56, 50), 0)); // exactly one width apart
        Assert.Equal(2, _world.BuildingCount);
    }

    [Fact]
    public void RotationIsTakenIntoAccount()
    {
        // Storehouse 10 x 7. Unrotated it would reach x = 55 and hit the house at x >= 54;
        // rotated 90° it only reaches x = 53.5.
        Run(new PlaceBuildingCommand("house", new Vec2(57, 50), 0));
        Assert.Equal(PlacementError.OverlapsBuilding, _world.CheckBuildingPlacement("storehouse", new Vec2(50, 50), 0));
        Assert.Equal(PlacementError.None, _world.CheckBuildingPlacement("storehouse", new Vec2(50, 50), 90 * Deg));
    }

    [Fact]
    public void BuildingOutsideMapIsRejected()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(1, 1), 0));
        Assert.Equal(PlacementError.OutOfBounds, LastRejection);
    }

    [Fact]
    public void BuildingOnWaterIsRejectedEvenIfOnlyPartlyCovered()
    {
        TestData.Paint(_world, "shallow_water", 26, 0, 49, 49); // x >= 52 m is water
        Assert.Equal(PlacementError.None, _world.CheckBuildingPlacement("house", new Vec2(48, 50), 0)); // reaches x = 51
        Assert.Equal(PlacementError.BlockedTerrain, _world.CheckBuildingPlacement("house", new Vec2(50, 50), 0)); // reaches x = 53
    }

    [Fact]
    public void ThinStripOfBlockedTerrainIsNotMissed()
    {
        TestData.Paint(_world, "forest", 25, 25, 25, 25); // a single 2 x 2 m cell at (50..52, 50..52)
        Assert.Equal(PlacementError.BlockedTerrain, _world.CheckBuildingPlacement("storehouse", new Vec2(50, 50), 0));
    }

    [Fact]
    public void UnknownBuildingIsRejected()
    {
        Assert.Equal(PlacementError.UnknownDefinition, _world.CheckBuildingPlacement("castle", new Vec2(50, 50), 0));
    }

    [Fact]
    public void DemolishRemovesBuilding()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        var id = _world.Buildings.Single().Id;
        Run(new DemolishBuildingCommand(id));
        Assert.Equal(0, _world.BuildingCount);
        Assert.IsType<BuildingRemoved>(_events[^1]);
        Run(new DemolishBuildingCommand(id));
        Assert.Equal(PlacementError.NotFound, LastRejection);
    }

    [Fact]
    public void FreedSpaceCanBeReused()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Run(new DemolishBuildingCommand(_world.Buildings.Single().Id));
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Assert.Equal(1, _world.BuildingCount);
    }

    [Fact]
    public void MovingIgnoresOwnFootprintButNotOthers()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Run(new PlaceBuildingCommand("house", new Vec2(70, 50), 0));
        var first = _world.Buildings.First().Id;

        Run(new MoveBuildingCommand(first, new Vec2(52, 50), 45 * Deg)); // overlaps only itself
        var moved = Assert.IsType<BuildingMoved>(_events[^1]).Building;
        Assert.Equal(new Vec2(52, 50), moved.Position);
        Assert.Equal(45 * Deg, moved.Rotation, 9);

        Run(new MoveBuildingCommand(first, new Vec2(68, 50), 0)); // onto the other house
        Assert.Equal(PlacementError.OverlapsBuilding, LastRejection);
        Assert.Equal(new Vec2(52, 50), _world.GetBuilding(first)!.Position);
    }

    [Fact]
    public void IdsAreNeverReused()
    {
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        var a = _world.Buildings.Single().Id;
        Run(new DemolishBuildingCommand(a));
        Run(new PlaceBuildingCommand("house", new Vec2(50, 50), 0));
        Assert.NotEqual(a, _world.Buildings.Single().Id);
    }

    [Fact]
    public void FindBuildingAtUsesRotatedFootprint()
    {
        Run(new PlaceBuildingCommand("storehouse", new Vec2(50, 50), 90 * Deg)); // now 7 wide, 10 tall
        Assert.NotNull(_world.FindBuildingAt(new Vec2(50, 54.5)));
        Assert.Null(_world.FindBuildingAt(new Vec2(54.5, 50)));
    }

    // ---------- Roads ----------

    [Fact]
    public void RoadIsPlacedAndCanCrossAnotherRoad()
    {
        Run(new PlaceRoadCommand("dirt_road", new Vec2(20, 50), new Vec2(80, 50)));
        Run(new PlaceRoadCommand("dirt_road", new Vec2(50, 20), new Vec2(50, 80)));
        Assert.Equal(2, _world.RoadCount);
    }

    [Fact]
    public void BuildingOnRoadIsRejectedAndRoadThroughBuildingIsRejected()
    {
        Run(new PlaceRoadCommand("dirt_road", new Vec2(20, 50), new Vec2(80, 50)));
        Assert.Equal(PlacementError.OverlapsRoad, _world.CheckBuildingPlacement("house", new Vec2(50, 51), 0));
        Assert.Equal(PlacementError.None, _world.CheckBuildingPlacement("house", new Vec2(50, 54), 0)); // road edge y = 51.5, house top y = 51.5

        Run(new PlaceBuildingCommand("house", new Vec2(50, 30), 0));
        Assert.Equal(PlacementError.OverlapsBuilding, _world.CheckRoadPlacement("dirt_road", new Vec2(50, 20), new Vec2(50, 40)));
    }

    [Fact]
    public void RoadLengthLimitsApply()
    {
        Assert.Equal(PlacementError.TooShort, _world.CheckRoadPlacement("dirt_road", new Vec2(50, 50), new Vec2(51, 50)));
        Assert.Equal(PlacementError.TooLong, _world.CheckRoadPlacement("dirt_road", new Vec2(5, 5), new Vec2(95, 95)));
    }

    [Fact]
    public void RoadOverWaterIsRejected()
    {
        TestData.Paint(_world, "shallow_water", 24, 0, 25, 49); // river x = 48..52 m
        Assert.Equal(PlacementError.BlockedTerrain, _world.CheckRoadPlacement("dirt_road", new Vec2(30, 50), new Vec2(70, 50)));
    }

    [Fact]
    public void RoadDemolition()
    {
        Run(new PlaceRoadCommand("dirt_road", new Vec2(20, 50), new Vec2(80, 50)));
        var road = _world.FindRoadAt(new Vec2(50, 50));
        Assert.NotNull(road);
        Run(new DemolishRoadCommand(road.Id));
        Assert.Equal(0, _world.RoadCount);
        Assert.IsType<RoadRemoved>(_events[^1]);
    }
}
