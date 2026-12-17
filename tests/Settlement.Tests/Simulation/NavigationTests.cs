using Settlement.Core.Geometry;
using Settlement.Simulation.Navigation;

namespace Settlement.Tests.Simulation;

public class NavigationTests
{
    private static NavGrid Open(int size = 20) => new(size, size, 2.0);

    private static double Length(Vec2 from, List<Vec2> path)
    {
        var total = 0.0;
        var p = from;
        foreach (var q in path) { total += p.DistanceTo(q); p = q; }
        return total;
    }

    [Fact]
    public void StraightLineOnOpenGround()
    {
        var path = Pathfinder.FindPath(Open(), new Vec2(1, 1), new Vec2(31, 1));
        Assert.NotNull(path);
        Assert.Equal(new Vec2(31, 1), path[^1]);
        Assert.Equal(30, Length(new Vec2(1, 1), path), 3);
    }

    [Fact]
    public void GoesAroundAWall()
    {
        var grid = Open();
        for (var y = 0; y < 15; y++) grid.SetCost(10, y, NavGrid.Blocked);
        var path = Pathfinder.FindPath(grid, new Vec2(5, 5), new Vec2(35, 5));
        Assert.NotNull(path);
        Assert.All(path, p => Assert.True(grid.IsWalkable(p)));
        Assert.Contains(path, p => p.Y > 30); // had to pass below the wall
    }

    [Fact]
    public void EnclosedGoalIsUnreachable()
    {
        var grid = Open();
        for (var i = 8; i <= 12; i++)
        {
            grid.SetCost(i, 8, NavGrid.Blocked);
            grid.SetCost(i, 12, NavGrid.Blocked);
            grid.SetCost(8, i, NavGrid.Blocked);
            grid.SetCost(12, i, NavGrid.Blocked);
        }
        Assert.Null(Pathfinder.FindPath(grid, new Vec2(1, 1), new Vec2(21, 21)));
        Assert.NotNull(Pathfinder.FindPath(grid, new Vec2(1, 1), new Vec2(35, 35)));
    }

    [Fact]
    public void DoesNotCutCornersBetweenBlockedCells()
    {
        var grid = Open(4);
        grid.SetCost(1, 0, NavGrid.Blocked);
        grid.SetCost(0, 1, NavGrid.Blocked);
        // From cell (0,0) the only exit is diagonal between two blocked cells: not allowed.
        Assert.Null(Pathfinder.FindPath(grid, new Vec2(1, 1), new Vec2(7, 7)));
    }

    [Fact]
    public void PrefersCheaperRoadEvenIfLonger()
    {
        var grid = Open(30);
        grid.MinCost = 0.5f;
        for (var y = 0; y < 30; y++)
        for (var x = 0; x < 30; x++)
            grid.SetCost(x, y, 3f); // rough ground
        for (var x = 0; x < 30; x++) grid.SetCost(x, 25, 0.5f); // a road along row 25
        for (var y = 0; y < 30; y++) { grid.SetCost(0, y, 0.5f); grid.SetCost(29, y, 0.5f); }

        var path = Pathfinder.FindPath(grid, new Vec2(1, 1), new Vec2(59, 1));
        Assert.NotNull(path);
        Assert.Contains(path, p => p.Y > 40); // detoured via the road
    }

    [Fact]
    public void StartInsideBlockedCellStillFindsWayOut()
    {
        var grid = Open();
        grid.SetCost(5, 5, NavGrid.Blocked);
        Assert.NotNull(Pathfinder.FindPath(grid, new Vec2(11, 11), new Vec2(30, 30)));
    }
}
