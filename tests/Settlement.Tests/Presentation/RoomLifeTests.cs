using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Interiors;
using Settlement.Presentation.Iso;
using Settlement.Presentation.People;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Tests.Presentation;

/// <summary>People, goods and fire in opened rooms (stage R11d).</summary>
public class RoomLifeTests
{
    private static readonly VisualCatalog Catalog = VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs);
    private static readonly IsoProjection Iso = new();
    private static InteriorLook Look => Catalog.Interiors;

    private sealed record Room(string Id, OrientedRect Footprint, ArchitectureVariant Variant, int Residents, int Workers, IReadOnlyList<PlacedFurniture> Furniture, string Name)
    {
        public OrientedRect Inside => BuildingCutaway.RoomOf(Footprint, BuildingCutaway.MainBody(Variant)!, Look.Cutaway);
        public IReadOnlyList<RoomPlace> Places => RoomPeople.Places(Inside, Furniture, RoomPlanner.Stacks(Footprint, Variant, Inside));
        public override string ToString() => Name;
    }

    private static readonly Lazy<List<Room>> AllRooms = new(() =>
    {
        var list = new List<Room>();
        foreach (var def in TestData.Defs.Buildings)
        {
            if (Look.Room(def.Id) is not { } room) continue;
            var look = Catalog.Building(def.Id);
            foreach (var (level, variant) in look.Variants.Select(v => (1, v)).Concat(look.Levels.OrderBy(l => l.Key).SelectMany(l => l.Value.Select(v => (l.Key, v)))))
                for (var step = 0; step < 24; step++)
                {
                    var footprint = new OrientedRect(new Vec2(100, 80), def.Width, def.Depth, step * Math.PI / 12);
                    var use = new RoomUse(level, level > 1 ? def.Levels[level - 2].Beds ?? def.Beds : def.Beds, GameWorld.WorkersOf(def, level));
                    list.Add(new Room(def.Id, footprint, variant, use.Residents, use.Workers,
                        RoomPlanner.Plan(footprint, variant, room, Look.Cutaway, Iso, use, (ulong)(step % 4 + 1)), $"{def.Id} '{variant.Name}' level {level} at {step * 15}°"));
                }
        }
        return list;
    });

    private static RoomGuest Guest(long id, RoomTask task, int index, bool asleep = false) => new(id, task, index, asleep, 1.74, Rgb.White, Rgb.White);

    [Fact]
    public void EveryoneLivingInAHouseSleepsInABedOfTheirOwn()
    {
        foreach (var r in AllRooms.Value.Where(r => r.Id == "house"))
        {
            var figures = RoomPeople.Seat(r.Places, Enumerable.Range(0, r.Residents).Select(i => Guest(10 + i, RoomTask.Rest, i, asleep: true)));
            Assert.True(figures.Count == r.Residents && figures.All(f => f.Place.Use == RoomUseKind.Sleep), $"{r}: {figures.Count(f => f.Place.Use == RoomUseKind.Sleep)} beds for {r.Residents}");
            Assert.Equal(figures.Count, figures.Select(f => f.Place).Distinct().Count());
        }
    }

    [Fact]
    public void WorkersStandAtTheirToolsAndNobodyInTheFurniture()
    {
        foreach (var r in AllRooms.Value.Where(r => r.Workers > 0))
        {
            var works = Look.Room(r.Id)!.Furnishing.Any(f => f.Item.Spots.Any(s => s.Use == RoomUseKind.Work));
            var figures = RoomPeople.Seat(r.Places, Enumerable.Range(0, r.Workers).Select(i => Guest(i, RoomTask.Work, i)));
            Assert.True(figures.Count == r.Workers, $"{r}: {figures.Count} of {r.Workers} workers have a place");
            if (works) Assert.True(figures[0].Place.Use == RoomUseKind.Work, $"{r}: nobody at the tools");
            var solid = r.Furniture.Where(p => !p.Item.Flat).Select(RoomPlanner.BlockOf).ToList();
            foreach (var f in figures.Where(f => !f.Place.Seat))
                Assert.True(solid.All(b => !b.Overlaps(f.Place.Block)), $"{r}: a worker stands in the furniture");
        }
    }

    [Fact]
    public void ACrowdFindsRoomAndKeepsApart()
    {
        foreach (var r in AllRooms.Value)
        {
            var guests = Enumerable.Range(0, 4).Select(i => Guest(i, i % 2 == 0 ? RoomTask.Stand : RoomTask.Sit, -1)).ToList();
            var figures = RoomPeople.Seat(r.Places, guests);
            Assert.True(figures.Count == guests.Count, $"{r}: room for {figures.Count} of {guests.Count}");
            for (var i = 0; i < figures.Count; i++)
                for (var j = 0; j < i; j++)
                    Assert.True(Math.Max(Math.Abs(figures[i].Place.X - figures[j].Place.X), Math.Abs(figures[i].Place.Y - figures[j].Place.Y)) >= 0.2 - 1e-9, $"{r}: two people in one place");
        }
    }

    [Fact]
    public void PlacesDoNotDependOnTheOrderOfPeopleAndSomeoneLeavingMovesNobody()
    {
        var r = AllRooms.Value.First(r => r.Id == "house");
        var all = Enumerable.Range(0, r.Residents).Select(i => Guest(30 - i, RoomTask.Rest, i, asleep: true)).ToList();
        var places = RoomPeople.Seat(r.Places, all).ToDictionary(f => f.Guest.Id, f => f.Place);
        Assert.Equal(places, RoomPeople.Seat(r.Places, Enumerable.Reverse(all)).ToDictionary(f => f.Guest.Id, f => f.Place));
        // The empty bed stays that of the one who works by night.
        foreach (var f in RoomPeople.Seat(r.Places, all.Skip(1))) Assert.Equal(places[f.Guest.Id], f.Place);
    }

    [Fact]
    public void SharesShowEverySmallHeapAndNeverOverflow()
    {
        Assert.Equal([0], RoomStock.Shares([0], 300, 60));
        Assert.Equal([1], RoomStock.Shares([1], 300, 60));
        Assert.Equal([60], RoomStock.Shares([300], 300, 60));
        Assert.Equal([30, 1], RoomStock.Shares([150, 2], 300, 60));
        // A small buffer: one slot a unit.
        Assert.Equal([3], RoomStock.Shares([3], 4, 10));
        // Full, with crumbs of others: the heap gives way, the crumbs stay.
        Assert.Equal([8, 1, 1], RoomStock.Shares([98, 1, 1], 100, 10));
        Assert.Equal(3, RoomStock.Shares([5, 5, 5, 5], 20, 3).Sum());
        Assert.Equal([0, 0], RoomStock.Shares([5, 5], 20, 0));
    }

    private static StockLook Stock(int capacity, params (string, int)[] goods) => new(goods, capacity);
    private static int Shown(IReadOnlyList<StoredGoods> goods, FurnitureLook look) => goods.Count(g => g.Look.Item == look);

    [Fact]
    public void ABakeryWithoutFlourHasBareShelves()
    {
        foreach (var r in AllRooms.Value.Where(r => r.Id == "bakery"))
        {
            Assert.Empty(RoomStock.Fill(r.Furniture, RoomStocks.Empty with { Input = Stock(10), Output = Stock(10) }, Look));
            var goods = RoomStock.Fill(r.Furniture, RoomStocks.Empty with { Input = Stock(10, ("flour", 5)), Output = Stock(10, ("bread", 10)) }, Look);
            Assert.True(Shown(goods, Look.Goods("flour")!) == 2, $"{r}: {Shown(goods, Look.Goods("flour")!)} sacks");
            Assert.True(Shown(goods, Look.Goods("bread")!) == 6, $"{r}: {Shown(goods, Look.Goods("bread")!)} heaps of bread");
        }
    }

    [Fact]
    public void HorsesAndWeaponsAreShownOneByOneAndOnlyOnce()
    {
        var stable = AllRooms.Value.First(r => r.Id == "stable");
        var stalls = stable.Furniture.Count(p => p.Item.Id == "stall");
        Assert.Equal(3, stalls);
        int Horses(int inStock, int before = 0, int raised = 0) =>
            RoomStock.Fill(stable.Furniture, RoomStocks.Empty with { Village = Stock(300, ("horses", inStock)), Output = Stock(5, ("horses", raised)), Before = before }, Look).Count;
        Assert.Equal(0, Horses(0));
        Assert.Equal(2, Horses(2));
        Assert.Equal(3, Horses(9));
        Assert.Equal(1, Horses(4, before: 1));
        Assert.Equal(0, Horses(3, before: 1));
        Assert.Equal(1, Horses(3, before: 1, raised: 1));

        var barracks = AllRooms.Value.First(r => r.Id == "barracks");
        var racks = RoomStock.Fill(barracks.Furniture, RoomStocks.Empty with { Village = Stock(300, ("weapons", 3), ("armor", 1)) }, Look);
        Assert.Equal(4, racks.Count);
    }

    [Fact]
    public void StocksAreReadFromTheSimulation()
    {
        var sim = new GameSimulation(TestData.Defs, 777, creative: true);
        for (var i = 0; i < 2 * sim.Clock.TicksPerSecond; i++) sim.StepOnce();
        var w = sim.World;
        var store = w.Buildings.First(b => w.GetState(b.Id)!.Storage is not null);
        var stocks = RoomStock.Read(w, store.Id);
        Assert.Equal(w.GetState(store.Id)!.Storage!.Contents.Select(c => (c.Key, c.Value)).Order(), stocks.Storage.Goods.Order());
        Assert.Equal(w.GetState(store.Id)!.Storage!.Capacity, stocks.Storage.Capacity);
        Assert.All(w.Defs.Resources, r => Assert.Equal(w.StockTotal(r.Id), stocks.Village.Of(r.Id)));
        Assert.Equal((0, 0), (stocks.Input.Capacity, stocks.Before));

        for (var n = 0; n < 2; n++)
        {
            var at = Enumerable.Range(0, 400).Select(i => w.Map.StartPosition + new Vec2(Math.Cos(i), Math.Sin(i)) * (10 + i * 0.2)).First(p => w.CheckBuildingPlacement("house", p, 0) == PlacementError.None);
            sim.Enqueue(new PlaceBuildingCommand("house", at, 0));
            sim.StepOnce();
        }
        Assert.Equal([0, 1], w.Buildings.Where(b => b.DefId == "house").Select(b => RoomStock.Read(w, b.Id).Before));
        Assert.Equal(RoomStocks.Empty, RoomStock.Read(w, new Settlement.Simulation.Buildings.BuildingId(9999)));
    }

    [Fact]
    public void EveryPieceForGoodsFindsRoomAndGoodsStayOnIt()
    {
        foreach (var r in AllRooms.Value)
        {
            foreach (var source in Look.Room(r.Id)!.Furnishing.Where(f => f.MinLevel == 1 && f.Item.Goods is GoodsSource.Input or GoodsSource.Output or GoodsSource.Storage).Select(f => f.Item.Goods).Distinct())
                Assert.True(r.Furniture.Any(p => p.Item.Goods == source), $"{r}: nothing shows its {source}");
        }
        foreach (var item in AllRooms.Value.SelectMany(r => r.Furniture).Select(p => p.Item).Where(i => i.Slots.Count > 0).DistinctBy(i => i.Id))
        {
            var looks = item.Holds.Count > 0 ? item.Holds.Values.ToList() : TestData.Defs.Resources.Select(x => Look.Goods(x.Id)).OfType<FurnitureLook>().ToList();
            foreach (var g in looks)
                foreach (var solid in g.Solids)
                    foreach (var s in item.Slots)
                        Assert.True(Math.Abs(s.X + solid.X) + solid.Width / 2 <= item.Width / 2 + 0.03 && Math.Abs(s.Y + solid.Y) + solid.Depth / 2 <= item.Depth / 2 + 0.03, $"{g.Id} hangs over {item.Id}");
        }
    }

    [Fact]
    public void AllResourcesButHorsesHaveALookOnAShelf() =>
        Assert.Equal(["horses"], TestData.Defs.Resources.Where(r => Look.Goods(r.Id) is null).Select(r => r.Id));

    [Fact]
    public void PosesOfPlacesExist()
    {
        var people = PeopleLook.LoadFromFile(Path.Combine(TestData.RepoRoot, "data", "visuals", PeopleLook.FileName), TestData.Defs);
        foreach (var pose in AllRooms.Value.SelectMany(r => r.Furniture).SelectMany(p => p.Item.Spots).Select(s => s.Pose).OfType<string>().Distinct())
            Assert.True(people.AnimationIndex(pose) >= 0, $"unknown pose {pose}");
        Assert.All(people.Work.Where(w => w.Inside), w => Assert.True(people.AnimationIndex(w.Seated) >= 0));
    }

    [Fact]
    public void PeopleGoodsAndFireAreInTheDrawingOrder()
    {
        foreach (var r in AllRooms.Value.Where((_, i) => i % 7 == 0))
        {
            var room = Look.Room(r.Id)!;
            var guests = new[] { Guest(1, RoomTask.Rest, 0, asleep: true), Guest(2, RoomTask.Work, 0), Guest(3, RoomTask.Stand, 0) };
            var figures = RoomPeople.Seat(r.Places, guests);
            var stocks = RoomStocks.Empty with { Storage = Stock(300, ("wood", 100)), Input = Stock(10, ("grain", 5)), Output = Stock(10, ("flour", 5)) };
            var goods = RoomStock.Fill(r.Furniture, stocks, Look);
            List<RoomPiece> Pieces(RoomLife life) => BuildingCutaway.Build(r.Footprint, r.Variant, Catalog.Style, Iso, Look, room, 1, 0, r.Furniture, life).Room;
            var pieces = Pieces(new RoomLife(goods, figures, true));
            Assert.Equal(figures.Where(f => f.Place.Use != RoomUseKind.Sleep).Select(f => f.Guest.Id), pieces.Where(p => p.Person is not null).Select(p => p.Person!.Value).Order());
            var flames = pieces.Count(p => p.Faces.Any(f => f.Material == Look.Cutaway.FlameMaterial));
            Assert.Equal(r.Furniture.Count(p => p.Item.Flame is not null), flames);
            Assert.Equal(Pieces(RoomLife.None).Count + goods.Sum(g => g.Look.Item.Solids.Count) + 3 * figures.Count(f => f.Place.Use == RoomUseKind.Sleep)
                + figures.Count(f => f.Place.Use != RoomUseKind.Sleep) + flames, pieces.Count);
        }
    }

    [Fact]
    public void BrokenRoomLifeDataIsNamed()
    {
        var ex = Assert.Throws<InvalidDataException>(() => InteriorLook.Parse(
            """
            { "cutaway": { "cut": "cut_wall" },
              "furniture": {
                "bed": { "size": [1, 2], "solids": [ { "size": [1, 1, 1], "material": "wood" } ], "spots": [ { "use": "sleep", "at": [0, 0, 0] }, { "use": "sit", "at": [0] } ], "slots": [ [1] ] },
                "rack": { "size": [1, 1], "solids": [ { "size": [1, 1, 1], "material": "wood" } ], "holds": { "gold": { "size": [1, 1], "solids": [ { "size": [1, 1, 1], "material": "wood" } ] } } } },
              "goods": { "mana": { "size": [1, 1] } },
              "buildings": { "house": { "floor": "floor_boards", "furniture": [ { "item": "bed", "goods": "input" } ] } } }
            """, TestData.Defs, Catalog.Style.Materials));
        foreach (var part in new[] { "needs a cover", "a spot of 'bed'", "a slot of 'bed'", "'gold'", "no slots", "'mana'", "bed shows goods" }) Assert.Contains(part, ex.Message);
    }
}
