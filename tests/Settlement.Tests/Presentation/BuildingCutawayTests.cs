using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Iso;

namespace Settlement.Tests.Presentation;

/// <summary>Opened buildings (stage R11b).</summary>
public class BuildingCutawayTests
{
    private static readonly VisualCatalog Catalog = VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs);
    private static readonly IsoProjection Iso = new();

    /// <summary>Every architecture of every building that opens, on its real footprint.</summary>
    internal static IEnumerable<(string Id, OrientedRect Footprint, ArchitectureVariant Variant, RoomLook Room)> Openable()
    {
        foreach (var def in TestData.Defs.Buildings)
        {
            if (Catalog.Interiors.Room(def.Id) is not { } room) continue;
            var look = Catalog.Building(def.Id);
            foreach (var variant in look.Variants.Concat(look.Levels.OrderBy(l => l.Key).SelectMany(l => l.Value)))
                yield return (def.Id, new OrientedRect(new Vec2(100, 80), def.Width, def.Depth, 0), variant, room);
        }
    }

    private static CutawayFaces Cut(OrientedRect footprint, ArchitectureVariant variant, RoomLook room, double open) =>
        BuildingCutaway.Build(footprint, variant, Catalog.Style, Iso, Catalog.Interiors, room, open);

    [Fact]
    public void WorkplacesAndHomesOpenWallsAndWellsDoNot()
    {
        foreach (var id in new[] { "house", "bakery", "school", "tavern", "barracks", "storehouse" }) Assert.NotNull(Catalog.Interiors.Room(id));
        foreach (var id in new[] { "well", "field", "palisade", "stone_wall", "gate", "watchtower" }) Assert.Null(Catalog.Interiors.Room(id));
        Assert.All(Openable(), o => Assert.NotNull(BuildingCutaway.MainBody(o.Variant)));
    }

    [Fact]
    public void OpenedAtAnyRotationNothingStandsInFrontOfTheFloor()
    {
        var look = Catalog.Interiors.Cutaway;
        foreach (var (id, footprint, variant, room) in Openable())
            for (var step = 0; step < 24; step++)
            {
                var turned = footprint with { Rotation = step * Math.PI / 12 };
                var main = BuildingCutaway.MainBody(variant)!;
                var cut = Cut(turned, variant, room, 1);
                Assert.Contains(cut.Back, f => f.Kind == FaceKind.Floor && f.Indoors);
                // (A shed without a front wall shows none when that is the far side.)
                if (main.Open == OpenSides.None) Assert.Contains(cut.Back, f => f.Kind == FaceKind.Wall && f.Indoors);
                // Everything drawn is turned to the viewer; no roof of the room is left.
                Assert.All(cut.Back.Concat(cut.Front), f => Assert.True(Iso.FacesViewer(f.Normal), $"{id} {variant.Name} at {step * 15}: {f.Kind}"));
                Assert.DoesNotContain(cut.Front, f => f.Fading);
                // What is drawn over the room's contents rises no higher than the sills.
                var top = variant.Parts.Max(p => p.Base) + look.Sill + 1e-6;
                Assert.All(cut.Front, f => Assert.All(f.Points, p => Assert.True(p.Z <= top, $"{id} {variant.Name} at {step * 15}: {f.Kind} up to {p.Z:0.00} m")));
                // The room lies inside the footprint and inside its walls.
                var inside = BuildingCutaway.RoomOf(turned, main, look);
                Assert.True(inside.Width > 1.5 && inside.Depth > 1.5, $"{id} {variant.Name}: {inside.Width:0.0} x {inside.Depth:0.0}");
                Assert.All(inside.Corners(), c => Assert.True(turned.Contains(c)));
            }
    }

    [Fact]
    public void OpeningGoesDownSteadilyAndFadesTheRoof()
    {
        var (_, footprint, variant, room) = Openable().First(o => o.Id == "house");
        double Top(CutawayFaces c) => c.Front.Where(f => !f.Fading).SelectMany(f => f.Points).Max(p => p.Z);
        var tops = new[] { 0, 0.25, 0.5, 0.75, 1 }.Select(t => Top(Cut(footprint, variant, room, t))).ToList();
        for (var i = 1; i < tops.Count; i++) Assert.True(tops[i] < tops[i - 1]);
        Assert.Equal(BuildingCutaway.MainBody(variant)!.WallHeight, tops[0], 6);
        Assert.Contains(Cut(footprint, variant, room, 0.5).Front, f => f is { Kind: FaceKind.Roof, Fading: true });
    }

    [Fact]
    public void TheDoorwayStaysOpenInTheSill()
    {
        var (_, footprint, variant, room) = Openable().First(o => o.Id == "house");
        var door = footprint.ToWorld(new Vec2(0, BuildingCutaway.MainBody(variant)!.Y * footprint.Depth + BuildingCutaway.MainBody(variant)!.Depth * footprint.Depth / 2));
        var sills = Cut(footprint, variant, room, 1).Front.Where(f => f.Kind == FaceKind.Wall && f.Normal.Y > 0.9).ToList();
        Assert.Equal(2, sills.Count);
        Assert.All(sills, f => Assert.False(f.Points.Min(p => p.X) < door.X && f.Points.Max(p => p.X) > door.X));
    }

    [Fact]
    public void PartsBehindTheRoomKeepTheirRoofPartsInFrontLoseIt()
    {
        var (_, footprint, variant, room) = Openable().First(o => o.Id == "farm" && o.Variant.Parts.Count(p => p.Kind == PartKind.Body) == 2);
        // The barn stands to the right of the farmhouse: nearer the viewer unturned, behind it when turned round.
        Assert.DoesNotContain(Cut(footprint, variant, room, 1).Back, f => f.Kind == FaceKind.Roof && f.Points.Max(p => p.Z) > 3);
        Assert.Contains(Cut(footprint with { Rotation = Math.PI }, variant, room, 1).Back, f => f.Kind == FaceKind.Roof && f.Points.Max(p => p.Z) > 3);
    }

    [Fact]
    public void BrokenDataIsNamed()
    {
        var ex = Assert.Throws<InvalidDataException>(() => InteriorLook.Parse(
            """{ "cutaway": { "sill": 3, "farWall": 2, "cut": "nothing" }, "buildings": { "castle": { "floor": "lava" } } }""", TestData.Defs, Catalog.Style.Materials));
        foreach (var part in new[] { "sill", "'nothing'", "'castle'", "'lava'" }) Assert.Contains(part, ex.Message);
        Assert.Null(InteriorLook.Empty.Room("house"));
    }
}
