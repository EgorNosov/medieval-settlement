using Settlement.Core.Geometry;
using Settlement.Presentation.People;

namespace Settlement.Tests.Presentation;

public class WeddingDecorTests
{
    private static readonly Vec2 Place = new(50, 50);

    [Fact]
    public void AFeastHasMoreThanAQuietWedding()
    {
        Assert.Equal([WeddingPiece.Arch, WeddingPiece.Table], WeddingDecor.Plan(Place, false, _ => true).Select(p => p.Piece));
        var feast = WeddingDecor.Plan(Place, true, _ => true);
        Assert.Equal(4, feast.Count);
        Assert.Contains(feast, p => p.Piece == WeddingPiece.Bonfire);
        foreach (var a in feast)
        {
            Assert.InRange(a.At.DistanceTo(Place), 1.3, 6.1); // the couple keeps its place
            Assert.All(feast.Where(b => b != a), b => Assert.True(a.At.DistanceTo(b.At) > 1.8));
        }
    }

    [Fact]
    public void ASpotInPlainSightIsPreferredButNotRequired()
    {
        bool Seen(Vec2 p) => p.Y < 50; // trees on one side
        Assert.All(WeddingDecor.Plan(Place, false, _ => true, Seen), p => Assert.True(Seen(p.At)));
        Assert.Equal(2, WeddingDecor.Plan(Place, false, _ => true, _ => false).Count);
    }

    [Fact]
    public void NothingStandsInAWall()
    {
        bool Free(Vec2 p) => p.X > 50; // a house on one side
        Assert.All(WeddingDecor.Plan(Place, true, Free), p => Assert.True(Free(p.At)));
        Assert.Empty(WeddingDecor.Plan(Place, true, _ => false));
    }
}
