using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

/// <summary>Scaffolding of a repair or an upgrade (stage R9e).</summary>
public class ScaffoldingTests
{
    private static readonly IsoProjection Iso = new();

    private static ArchitectureVariant Box(double wall) => new("box",
        [new PartSpec(PartKind.Body, 0, 0, 1, 1, 0, wall, 2, RoofKind.Gable, 0, 0, 0.3, OpenSides.None, true, 1.2, 1, 1)]);

    [Fact]
    public void ItStandsOutsideTheWallsTurnedToTheViewerAndReachesAboveThem()
    {
        var footprint = new OrientedRect(new Vec2(10, 10), 6, 4, 0);
        var pieces = Scaffolding.Build(footprint, Box(3), Iso);
        Assert.NotEmpty(pieces);
        var poles = pieces.Where(p => p.Piece == ScaffoldPiece.Pole).ToList();
        Assert.All(poles, p => Assert.Equal(0, p.From.Z));
        Assert.All(poles, p => Assert.True(p.To.Z > 3));
        // Every point is outside the walls, near them, and on the viewer's side.
        foreach (var p in pieces.SelectMany(p => new[] { p.From, p.To }))
        {
            var local = footprint.ToLocal(p.Ground);
            Assert.True(Math.Abs(local.X) > 3 - 1e-9 || Math.Abs(local.Y) > 2 - 1e-9);
            Assert.True(Math.Abs(local.X) <= 3 + Scaffolding.Standoff + 1e-9 && Math.Abs(local.Y) <= 2 + Scaffolding.Standoff + 1e-9);
        }
        Assert.Contains(pieces, p => p.Piece == ScaffoldPiece.Ledger);
        Assert.Contains(pieces, p => p.Piece == ScaffoldPiece.Brace);
    }

    [Fact]
    public void ItTurnsWithTheBuildingAndIsTheSameEveryTime()
    {
        var a = Scaffolding.Build(new OrientedRect(new Vec2(0, 0), 6, 4, 0.7), Box(3), Iso);
        var b = Scaffolding.Build(new OrientedRect(new Vec2(0, 0), 6, 4, 0.7), Box(3), Iso);
        Assert.Equal(a, b);
        Assert.NotEqual(a, Scaffolding.Build(new OrientedRect(new Vec2(0, 0), 6, 4, 0), Box(3), Iso));
    }

    [Fact]
    public void ABuildingWithoutABodyHasNone() =>
        Assert.Empty(Scaffolding.Build(new OrientedRect(new Vec2(0, 0), 6, 4, 0), new ArchitectureVariant("flat", []), Iso));
}
