using Settlement.Core.Geometry;
using Settlement.Presentation.Interface;

namespace Settlement.Tests.Presentation;

public class ThreatPointersTests
{
    private const double Size = 17;
    private static readonly ScreenArea Screen = new(0, 0, 1280, 720);
    private static readonly ScreenArea[] Bars = [new(0, 0, 1280, 98), new(0, 620, 1280, 720)];

    [Fact]
    public void ABandInSightNeedsNoArrow()
    {
        Assert.Empty(ThreatPointers.Place(Screen, Bars, [], Size));
        // One of the band is seen: that is enough.
        Assert.Empty(ThreatPointers.Place(Screen, Bars, [new(1, 1, new Vec2(600, 300)), new(1, 2, new Vec2(5000, 300))], Size));
    }

    [Theory]
    [InlineData(5000, 360)]
    [InlineData(-900, 200)]
    [InlineData(640, -3000)]
    [InlineData(700, 9000)]
    [InlineData(4000, 3000)]
    public void TheArrowStandsAtTheEdgeOffThePanelsAndPointsAtTheEnemy(double x, double y)
    {
        var enemy = new Vec2(x, y);
        var p = Assert.Single(ThreatPointers.Place(Screen, Bars, [new(1, 1, enemy), new(1, 2, enemy * 2)], Size));
        Assert.Equal((2, 1), (p.Count, p.Enemy));
        Assert.True(Screen.Grown(-Size).Grown(0.01).Contains(p.At));
        Assert.All(Bars, b => Assert.False(b.Grown(Size - 0.01).Contains(p.At)));
        var way = enemy - p.At;
        Assert.True(way.DistanceTo(p.Direction * way.Length) < 1e-6);
        // At the edge of what is free, not somewhere in the middle.
        Assert.True(p.At.X > 1200 || p.At.X < 80 || p.At.Y < 98 + 40 || p.At.Y > 620 - 40, $"{p.At}");
    }

    [Fact]
    public void AnEnemyBehindAPanelIsNotSeen()
    {
        var side = new ScreenArea(0, 98, 460, 620);
        var p = Assert.Single(ThreatPointers.Place(Screen, [.. Bars, side], [new(3, 1, new Vec2(200, 350))], Size));
        Assert.True(p.At.X >= side.X1 + Size - 0.01 && p.Direction.X < 0, $"{p}");
    }

    [Fact]
    public void ArrowsOfTwoBandsDoNotOverlap()
    {
        var two = ThreatPointers.Place(Screen, Bars, [new(1, 1, new Vec2(5000, 360)), new(2, 2, new Vec2(5000, 365))], Size);
        Assert.Equal(2, two.Count);
        Assert.True(two[0].At.DistanceTo(two[1].At) >= Size * 2 - 0.01);
    }

    [Fact]
    public void AScreenFullOfPanelsHasNoArrow() =>
        Assert.Empty(ThreatPointers.Place(Screen, [Screen], [new(1, 1, new Vec2(5000, 360))], Size));
}
