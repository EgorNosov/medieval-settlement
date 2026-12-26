using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Iso;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>Furniture in opened buildings (stage R11c).</summary>
public class RoomPlannerTests
{
    private static readonly VisualCatalog Catalog = VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs);
    private static readonly IsoProjection Iso = new();
    private static CutawayLook Cut => Catalog.Interiors.Cutaway;

    private sealed record Case(string Id, OrientedRect Footprint, ArchitectureVariant Variant, RoomLook Room, RoomUse Use, ulong Seed)
    {
        public IReadOnlyList<PlacedFurniture> Plan() => RoomPlanner.Plan(Footprint, Variant, Room, Cut, Iso, Use, Seed);
        public OrientedRect Inside => BuildingCutaway.RoomOf(Footprint, BuildingCutaway.MainBody(Variant)!, Cut);
        public override string ToString() => $"{Id} '{Variant.Name}' level {Use.Level} at {Footprint.Rotation * 180 / Math.PI:0}°, seed {Seed}";
    }

    /// <summary>Every architecture at its own level, full of people, at 24 rotations.</summary>
    private static IEnumerable<Case> Cases()
    {
        foreach (var def in TestData.Defs.Buildings)
        {
            if (Catalog.Interiors.Room(def.Id) is not { } room) continue;
            var look = Catalog.Building(def.Id);
            var all = look.Variants.Select(v => (1, v)).Concat(look.Levels.OrderBy(l => l.Key).SelectMany(l => l.Value.Select(v => (l.Key, v))));
            foreach (var (level, variant) in all)
                for (var step = 0; step < 24; step++)
                    yield return new Case(def.Id, new OrientedRect(new Vec2(100, 80), def.Width, def.Depth, step * Math.PI / 12), variant, room,
                        new RoomUse(level, BedsAt(def, level), GameWorld.WorkersOf(def, level)), (ulong)(step % 4 + 1));
        }
    }

    private static int BedsAt(Settlement.Core.Defs.BuildingDef def, int level) => level > 1 ? def.Levels[level - 2].Beds ?? def.Beds : def.Beds;

    [Fact]
    public void FurnitureStaysInTheRoomClearOfTheDoorTheHearthAndEachOther()
    {
        foreach (var c in Cases())
        {
            var body = BuildingCutaway.MainBody(c.Variant)!;
            var (hw, hd) = (c.Inside.Width / 2, c.Inside.Depth / 2);
            var blocks = c.Plan().Where(p => !p.Item.Flat).Select(p => (p.Item.Id, Block: RoomPlanner.BlockOf(p))).ToList();
            blocks.AddRange(RoomPlanner.Stacks(c.Footprint, c.Variant, c.Inside).Select(s => ("stack", s)));
            if (body.Door) blocks.Add(("door", new RoomBlock(-0.4, hd - 0.8, 0.4, hd, 0, 2)));
            for (var i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i].Block;
                if (blocks[i].Id != "stack") Assert.True(b.MinX >= -hw - 1e-6 && b.MaxX <= hw + 1e-6 && b.MinY >= -hd - 1e-6 && b.MaxY <= hd + 1e-6, $"{c}: {blocks[i].Id} leaves the room");
                for (var j = 0; j < i; j++) Assert.False(b.Overlaps(blocks[j].Block), $"{c}: {blocks[i].Id} runs into {blocks[j].Id}");
            }
        }
    }

    [Fact]
    public void EveryResidentHasABedAndEveryRoomItsMainPiece()
    {
        foreach (var c in Cases())
        {
            var placed = c.Plan();
            Assert.True(placed.Any(p => p.Item == c.Room.Furnishing[0].Item), $"{c}: no {c.Room.Furnishing[0].Item.Id}");
            Assert.True(placed.Count >= 3, $"{c}: only {placed.Count} pieces");
            foreach (var rule in c.Room.Furnishing.Where(r => r.Per != FurniturePer.Room && r.Item.Id is "bed" or "bed_double" or "anvil"))
                Assert.True(placed.Count(p => p.Item == rule.Item) == rule.CountFor(c.Use.Level, c.Use.Residents, c.Use.Workers), $"{c}: {placed.Count(p => p.Item == rule.Item)} of {rule.Item.Id}");
        }
    }

    [Fact]
    public void TallAndHungPiecesStandOnlyAtFarWalls()
    {
        foreach (var c in Cases())
            foreach (var p in c.Plan().Where(p => c.Room.Furnishing.Any(r => r.Item == p.Item) && c.Room.Furnishing.First(r => r.Item == p.Item).At is FurniturePlace.Wall or FurniturePlace.Near).Where(p => p.Item.Hung || p.Item.Height > RoomPlanner.LowHeight))
            {
                var back = c.Inside.ToWorld(p.ToRoom(0, -1)) - c.Inside.ToWorld(p.ToRoom(0, 0));
                Assert.False(Iso.FacesViewer(new Vec3(back.X, back.Y, 0)), $"{c}: {p.Item.Id} stands with its back to the viewer");
            }
    }

    [Fact]
    public void TheSameBuildingIsFurnishedTheSameWayAndBedsFollowResidents()
    {
        var c = Cases().First(x => x.Id == "house");
        Assert.Equal(c.Plan(), c.Plan());
        for (var n = 0; n <= 4; n++) Assert.Equal(n, (c with { Use = c.Use with { Residents = n } }).Plan().Count(p => p.Item.Id == "bed"));
    }

    [Fact]
    public void ACradleComesWithABabyAndSeldomMovesAnythingElse()
    {
        var moved = 0;
        var cases = Cases().Where(x => x.Id == "house").ToList();
        foreach (var full in cases)
        {
            var c = full with { Use = full.Use with { Residents = full.Use.Residents - 1 } }; // the baby takes the last place
            var before = c.Plan();
            var with = (c with { Use = c.Use with { Babies = 1 } }).Plan();
            Assert.DoesNotContain(before, p => p.Item.Id == "cradle");
            if (!before.SequenceEqual(with.Where(p => p.Item.Id != "cradle"))) moved++;
            Assert.Equal(before.Count(p => p.Item.Id == "bed"), with.Count(p => p.Item.Id == "bed"));
            Assert.True(with.Any(p => p.Item.Id == "cradle"), $"{c}: no room for the cradle");
        }
        Assert.True(moved <= cases.Count / 4, $"{moved} of {cases.Count} houses were rearranged");
    }

    [Fact]
    public void NearerSolidsAreDrawnOverFartherOnes()
    {
        // Rays towards the viewer from points on every solid: whatever they meet must be drawn later.
        var view = Iso.ViewDirection;
        foreach (var c in Cases().Where((_, i) => i % 5 == 0))
        {
            var room = c.Inside;
            var pieces = BuildingCutaway.Build(c.Footprint, c.Variant, Catalog.Style, Iso, Catalog.Interiors, c.Room, 1, 0, c.Plan()).Room;
            var o = room.ToLocal(room.Center + view.Ground);
            for (var i = 0; i < pieces.Count; i++)
            {
                var b = pieces[i].Block;
                Assert.All(pieces[i].Faces, f => Assert.True(f.Indoors && Iso.FacesViewer(f.Normal)));
                foreach (var (tx, ty) in new[] { (0.5, 0.5), (0.1, 0.1), (0.9, 0.1), (0.1, 0.9), (0.9, 0.9) })
                {
                    var from = (X: b.MinX + tx * (b.MaxX - b.MinX), Y: b.MinY + ty * (b.MaxY - b.MinY), Z: b.MaxZ);
                    for (var j = 0; j < i; j++)
                    {
                        if (pieces[j].Block.Overlaps(b)) continue; // solids of one piece may touch or sink into each other
                        double near = 1e-6, far = 20;
                        void Clip(double p, double d, double min, double max)
                        {
                            if (Math.Abs(d) < 1e-9) { if (p <= min + 1e-6 || p >= max - 1e-6) far = -1; return; }
                            var (a, z) = ((min - p) / d, (max - p) / d);
                            near = Math.Max(near, Math.Min(a, z));
                            far = Math.Min(far, Math.Max(a, z));
                        }
                        var q = pieces[j].Block;
                        Clip(from.X, o.X, q.MinX, q.MaxX);
                        Clip(from.Y, o.Y, q.MinY, q.MaxY);
                        Clip(from.Z, view.Z, q.MinZ, q.MaxZ);
                        Assert.False(far - near > 0.01, $"{c}: {pieces[j].Item?.Item.Id ?? "stack"} is in front of {pieces[i].Item?.Item.Id ?? "stack"} but drawn first");
                    }
                }
            }
        }
    }

    [Fact]
    public void BrokenFurnitureDataIsNamed()
    {
        var ex = Assert.Throws<InvalidDataException>(() => InteriorLook.Parse(
            """
            { "cutaway": { "cut": "cut_wall" },
              "furniture": { "big": { "size": [1, 1], "solids": [ { "size": [2, 1, 1], "material": "gold" } ] }, "empty": { "size": [1, 1] } },
              "buildings": { "house": { "floor": "floor_boards", "furniture": [ { "item": "throne" }, { "item": "big", "count": 0 } ] } } }
            """, TestData.Defs, Catalog.Style.Materials));
        foreach (var part in new[] { "'big' sticks out", "'gold'", "'empty'", "'throne'", "count" }) Assert.Contains(part, ex.Message);
    }
}
