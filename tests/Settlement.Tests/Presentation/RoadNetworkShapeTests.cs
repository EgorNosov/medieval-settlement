using Settlement.Core.Geometry;
using Settlement.Presentation.Roads;

namespace Settlement.Tests.Presentation;

public class RoadNetworkShapeTests
{
    private static readonly RoadLook Look = RoadLook.Default;
    private static RoadSegment Seg(int id, double x0, double y0, double x1, double y1) => new(id, new Vec2(x0, y0), new Vec2(x1, y1), 3);
    private static RoadNetworkShape Build(params RoadSegment[] s) => RoadNetworkShape.Build(s, Look);

    [Fact]
    public void SegmentsSharingAnEndBecomeOneSmoothPathWithARoundedCorner()
    {
        var shape = Build(Seg(1, 0, 0, 20, 0), Seg(2, 20, 0, 20, 20));
        var path = Assert.Single(shape.Paths);
        Assert.Empty(shape.Junctions);
        Assert.True(path.CapStart && path.CapEnd);
        // The sharp corner (20, 0) is replaced by a curve that passes inside it.
        Assert.DoesNotContain(path.Points, p => p.DistanceTo(new Vec2(20, 0)) < 0.5);
        Assert.Contains(path.Points, p => p.X is > 16 and < 20 && p.Y is > 0 and < 4);
        Assert.Equal(new Vec2(0, 0), path.Points[0]);
        Assert.Equal(new Vec2(20, 20), path.Points[^1]);
        // No step along the curve is longer than the straight parts' corner radius.
        for (var i = 1; i < path.Points.Count - 1; i++)
            Assert.True(path.Points[i].DistanceTo(path.Points[i + 1]) < 17);
    }

    [Fact]
    public void EndsThatAlmostMeetAreJoined()
    {
        var shape = Build(Seg(1, 0, 0, 20, 0), Seg(2, 20.6, 0.4, 40, 10));
        Assert.Single(shape.Paths);
        Assert.Equal(3, shape.Nodes.Count);
    }

    [Fact]
    public void ARoadEndingOnTheSideOfAnotherMakesATJunction()
    {
        // The second road stops 1 m short of the first one's centre line (inside its 3 m width).
        var shape = Build(Seg(1, 0, 0, 40, 0), Seg(2, 20, 30, 20, 1));
        var junction = Assert.Single(shape.Junctions);
        Assert.Equal(3, junction.Degree);
        Assert.Equal(new Vec2(20, 0), junction.Centre);
        Assert.Equal(3, shape.Paths.Count);
        Assert.Equal(3, shape.Paths.Count(p => p.CapStart ^ p.CapEnd)); // each runs from the junction to a dead end
        Assert.True(junction.Radius > 1.5);
    }

    [Fact]
    public void CrossingRoadsMeetInAFourWayJunction()
    {
        var shape = Build(Seg(1, 0, 0, 40, 0), Seg(2, 20, -20, 20, 20));
        var junction = Assert.Single(shape.Junctions);
        Assert.Equal(4, junction.Degree);
        Assert.Equal(20, junction.Centre.X, 9);
        Assert.Equal(0, junction.Centre.Y, 9);
        Assert.Equal(4, shape.Paths.Count);
    }

    [Fact]
    public void TheShapeDoesNotDependOnTheOrderSegmentsArrive()
    {
        var a = Seg(1, 0, 0, 40, 0);
        var b = Seg(2, 20, -20, 20, 20);
        var c = Seg(3, 40, 0, 50, 15);
        var one = RoadNetworkShape.Build([a, b, c], Look);
        var two = RoadNetworkShape.Build([c, a, b], Look);
        Assert.Equal(one.Nodes, two.Nodes);
        Assert.Equal(one.Paths.Select(p => p.Points.ToList()).SelectMany(p => p), two.Paths.Select(p => p.Points.ToList()).SelectMany(p => p));
    }

    [Fact]
    public void RoadsAreCobbledNearBuildingsAndDirtFarAway()
    {
        var house = new OrientedRect(new Vec2(0, 5), 8, 6, 0);
        var paving = RoadPaving.NearFootprints([house], Look);
        var shape = RoadNetworkShape.Build([Seg(1, 0, 0, 80, 0)], Look, paving);
        var path = Assert.Single(shape.Paths);
        Assert.Equal(1, path.Paved[0], 6);
        Assert.Equal(0, path.Paved[^1], 6);
        Assert.Equal(1, paving(new Vec2(4 + Look.PavedRadius - 1, 2)), 6);
        Assert.InRange(paving(new Vec2(4 + Look.PavedRadius + Look.PavedFade / 2, 2)), 0.2, 0.8);
        Assert.Equal(0, RoadPaving.NearFootprints([], Look)(new Vec2(0, 0)));
    }

    [Fact]
    public void PavingFadesGraduallyAlongALongStraightRoad()
    {
        var house = new OrientedRect(new Vec2(0, 5), 8, 6, 0);
        var shape = RoadNetworkShape.Build([Seg(1, 0, 0, 80, 0)], Look, RoadPaving.NearFootprints([house], Look));
        var path = Assert.Single(shape.Paths);
        for (var i = 1; i < path.Points.Count; i++)
        {
            Assert.True(path.Points[i - 1].DistanceTo(path.Points[i]) <= RoadNetworkShape.MaxStep + 1e-9);
            Assert.True(path.Paved[i] <= path.Paved[i - 1] + 1e-12);
        }
        Assert.True(path.Paved.Count(v => v is > 0.05 and < 0.95) >= 3, "transition is abrupt");
    }

    [Fact]
    public void TheRoadToolSnapsToNearbyEndsFirstThenToSides()
    {
        RoadSegment[] roads = [Seg(1, 0, 0, 40, 0)];
        Assert.Equal(new Vec2(40, 0), RoadSnapping.Snap(new Vec2(41.5, 1), roads, 2.5));
        Assert.Equal(new Vec2(20, 0), RoadSnapping.Snap(new Vec2(20, 2), roads, 2.5));
        Assert.Equal(new Vec2(20, 5), RoadSnapping.Snap(new Vec2(20, 5), roads, 2.5));
    }

    [Theory]
    [InlineData("""{ "dirt": "brown" }""", "#rrggbb")]
    [InlineData("""{ "junctionScale": 0.5 }""", "out of range")]
    public void BrokenRoadLookIsRejected(string json, string message)
    {
        var ex = Assert.Throws<InvalidDataException>(() => RoadLook.Parse(json));
        Assert.Contains(message, ex.Message);
    }
}
