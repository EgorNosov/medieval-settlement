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

    private static RoomFloor FloorOf(Room r) => RoomFloor.Of(r.Inside, r.Furniture, RoomPlanner.Stacks(r.Footprint, r.Variant, r.Inside));

    [Fact]
    public void PeopleWalkRoundTheFurnitureAndComeBack()
    {
        var rule = Look.Cutaway.Walk;
        Assert.True(rule.Every > 0);
        var (walks, asked) = (0, 0);
        foreach (var r in AllRooms.Value.Where(r => r.Workers > 0 || r.Residents > 0))
        {
            var places = r.Places;
            var figures = RoomPeople.Seat(places, [.. Enumerable.Range(0, r.Workers).Select(i => Guest(i, RoomTask.Work, i)),
                .. Enumerable.Range(0, r.Residents).Select(i => Guest(100 + i, RoomTask.Rest, i))]);
            var floor = FloorOf(r);
            // The way is looked over every few centimetres: a corner may be grazed by a few millimetres.
            List<RoomBlock> solid = [.. r.Furniture.Where(p => !p.Item.Flat).Select(RoomPlanner.BlockOf), .. RoomPlanner.Stacks(r.Footprint, r.Variant, r.Inside)];
            for (var turn = 0; turn < 3; turn++)
            {
                asked++;
                if (RoomWalk.Plan(floor, places, figures, rule, 7, turn) is not { } w) continue;
                walks++;
                var own = figures.Single(f => f.Guest.Id == w.Id).Place;
                Assert.Equal(own, w.From);
                Assert.Equal(own, w.At(w.Seconds).Place);
                Assert.Equal(w.To, w.At(w.Length / rule.Speed + rule.Stay / 2).Place);
                var others = figures.Where(f => f.Guest.Id != w.Id).Select(f => f.Place.Block).ToList();
                var last = new Vec2(own.X, own.Y);
                for (var t = 0.0; t < w.Seconds; t += 0.05)
                {
                    var (p, moving, _) = w.At(t);
                    var at = new Vec2(p.X, p.Y);
                    Assert.True(at.DistanceTo(last) <= rule.Speed * 0.05 + 1e-6, $"{r}: a jump at {t:0.00} s");
                    last = at;
                    // Rising from a bench they are still over it; from there on nothing is in the way.
                    if (!moving || (own.Seat && at.DistanceTo(new Vec2(own.X, own.Y)) < 1)) continue;
                    Assert.True(solid.All(o => !o.Overlaps(p.Block, -0.03)), $"{r}: walks through the furniture");
                    Assert.True(others.All(o => !o.Overlaps(p.Block, -0.03)), $"{r}: walks through somebody at {t:0.00}/{w.Seconds:0.00} s: {p}, from {own}, others {string.Join("; ", others)}");
                }
            }
        }
        Assert.True(walks > asked / 2, $"only {walks} walks of {asked}");
    }

    [Fact]
    public void SleepersAndTheSickStayInBedAndTheSameTurnGivesTheSameWalk()
    {
        var r = AllRooms.Value.First(r => r.Id == "house");
        var asleep = RoomPeople.Seat(r.Places, Enumerable.Range(0, r.Residents).Select(i => Guest(i, i == 0 ? RoomTask.Lie : RoomTask.Rest, i, asleep: true)));
        for (var turn = 0; turn < 20; turn++) Assert.Null(RoomWalk.Plan(FloorOf(r), r.Places, asleep, Look.Cutaway.Walk, 1, turn));

        var smithy = AllRooms.Value.First(r => r.Id == "smithy");
        var guests = Enumerable.Range(0, smithy.Workers).Select(i => Guest(i, RoomTask.Work, i)).ToList();
        var a = RoomWalk.Plan(FloorOf(smithy), smithy.Places, RoomPeople.Seat(smithy.Places, guests), Look.Cutaway.Walk, 1, 5);
        var b = RoomWalk.Plan(FloorOf(smithy), smithy.Places, RoomPeople.Seat(smithy.Places, Enumerable.Reverse(guests)), Look.Cutaway.Walk, 1, 5);
        Assert.NotNull(a);
        Assert.Equal((a.Id, a.To, a.Length), (b!.Id, b.To, b.Length));
    }

    [Fact]
    public void AlmostEveryPlaceCanBeReachedFromTheDoor()
    {
        var by = AllRooms.Value.GroupBy(r => r.Id).Select(g => (Id: g.Key, Share: g.SelectMany(r =>
        {
            var traffic = TrafficOf(r);
            return r.Places.Where(p => p.Piece >= 0).Select(p => traffic.PathFrom(traffic.Door, p) is not null ? 1.0 : 0);
        }).Average())).ToList();
        Assert.All(by, x => Assert.True(x.Share > 0.75, $"{x.Id}: {x.Share:0.00}"));
        Assert.True(by.Count(x => x.Share > 0.99) > by.Count / 2);
    }

    private static RoomTraffic TrafficOf(Room r) => new(r.Inside, r.Furniture, RoomPlanner.Stacks(r.Footprint, r.Variant, r.Inside), Look.Cutaway.Walk, 7, x => Look.Goods(x) is not null);

    [Fact]
    public void NewcomersWalkFromTheDoorToTheirPlace()
    {
        var (walked, came) = (0, 0);
        foreach (var r in AllRooms.Value.Where((_, i) => i % 5 == 0))
        {
            var traffic = TrafficOf(r);
            List<RoomGuest> guests = [Guest(1, RoomTask.Rest, 0, asleep: true), Guest(2, RoomTask.Work, 0), Guest(3, RoomTask.Stand, 1)];
            traffic.Advance(100);
            traffic.SetGuests(guests, walk: true);
            // The way is looked over every few centimetres: a corner may be grazed.
            List<RoomBlock> solid = [.. r.Furniture.Where(p => !p.Item.Flat).Select(RoomPlanner.BlockOf), .. RoomPlanner.Stacks(r.Footprint, r.Variant, r.Inside)];
            var last = new Dictionary<long, Vec2>();
            for (var t = 100.0; t < 130 && traffic.Walks.Any(w => w.OneWay); t += 0.05)
            {
                traffic.Advance(t);
                foreach (var a in traffic.Actors().Where(a => a.Walking && a.Walked is not null))
                {
                    var (id, p) = (a.Figure.Guest.Id, a.Figure.Place);
                    var at = new Vec2(p.X, p.Y);
                    var place = traffic.Figures.Single(f => f.Guest.Id == id).Place;
                    if (!last.TryGetValue(id, out var before)) Assert.True(at.DistanceTo(traffic.Door) < 0.1, $"{r}: starts {at.DistanceTo(traffic.Door):0.00} m from the door");
                    else Assert.True(at.DistanceTo(before) <= Look.Cutaway.Walk.Speed * 0.05 + 1e-6, $"{r}: a jump");
                    last[id] = at;
                    if (at.DistanceTo(new Vec2(place.X, place.Y)) > 1.6 && at.DistanceTo(traffic.Door) > 1)
                        Assert.True(solid.All(o => !o.Overlaps(p.Block, -0.17)), $"{r}: walks through the furniture"); // squeezing by
                }
            }
            Assert.DoesNotContain(traffic.Walks, w => w.OneWay);
            Assert.All(traffic.Actors().Where(a => !a.Walking), a => Assert.Contains(a.Figure, traffic.Figures)); // one may be on a stroll already
            Assert.Equal(traffic.Figures.Count, traffic.Actors().Count);
            came += traffic.Figures.Count;
            walked += last.Count;
        }
        Assert.True(walked > came * 0.8, $"only {walked} of {came} walked in");
    }

    [Fact]
    public void AnOpenedRoomFindsPeopleAtTheirPlacesAndANewTaskMovesThem()
    {
        var r = AllRooms.Value.First(r => r.Id == "house");
        var traffic = TrafficOf(r);
        traffic.Advance(10);
        traffic.SetGuests([Guest(1, RoomTask.Rest, 0)], walk: false);
        Assert.Empty(traffic.Walks);
        var bench = traffic.Figures.Single().Place;
        // To bed: from the bench, not from the door.
        Assert.True(traffic.SetGuests([Guest(1, RoomTask.Rest, 0, asleep: true)], walk: true));
        var walk = Assert.Single(traffic.Walks);
        Assert.True(walk.OneWay);
        Assert.Equal(bench, walk.From);
        Assert.Equal(RoomUseKind.Sleep, walk.To.Use);
        // Pause: the same time changes nothing.
        traffic.Advance(11);
        var there = traffic.Actors().Single();
        Assert.False(traffic.Advance(11));
        Assert.Equal(there, traffic.Actors().Single());
        // The dead do not walk out.
        traffic.SetGuests([], walk: true, leaves: _ => false);
        Assert.Empty(traffic.Walks);
        Assert.Empty(traffic.Actors());
    }

    [Fact]
    public void WhoeverLeavesWalksOutByTheDoorAndMayTurnRound()
    {
        var r = AllRooms.Value.First(r => r.Id == "tavern");
        var traffic = TrafficOf(r);
        traffic.Advance(10);
        traffic.SetGuests([Guest(1, RoomTask.Sit, 0)], walk: false);
        var bench = traffic.Figures.Single().Place;
        Assert.True(traffic.SetGuests([], walk: true));
        Assert.Empty(traffic.Figures);
        Assert.Equal([1L], traffic.Leaving);
        traffic.Advance(10.5);
        var half = traffic.Actors().Single();
        Assert.True(half.Walking && half.Walked > 0);
        // Back again: from where they are, not from the door.
        traffic.SetGuests([Guest(1, RoomTask.Sit, 0)], walk: true);
        Assert.Empty(traffic.Leaving);
        Assert.Equal((half.Figure.Place.X, half.Figure.Place.Y), traffic.Walks.Single() is var w ? (w.From.X, w.From.Y) : default);
        Assert.Equal(bench, traffic.Walks.Single().To);
        traffic.SetGuests([], walk: true);
        var last = default(RoomActor);
        for (var t = 10.5; t < 30 && traffic.Leaving.Count > 0; t += 0.05)
        {
            last = traffic.Actors().Single();
            traffic.Advance(t);
        }
        Assert.Empty(traffic.Actors());
        Assert.True(new Vec2(last!.Figure.Place.X, last.Figure.Place.Y).DistanceTo(traffic.Door) < 0.2);
    }

    [Fact]
    public void InTheColdNewcomersWarmThemselvesAtTheFireOneAtATime()
    {
        var warmed = 0;
        foreach (var r in AllRooms.Value.Where(r => r.Id is "house" or "tavern"))
        {
            var traffic = TrafficOf(r);
            traffic.Advance(0);
            traffic.SetGuests([Guest(1, RoomTask.Sit, 0), Guest(2, RoomTask.Sit, 1), Guest(3, RoomTask.Lie, 2)], walk: true, warm: true);
            var by = traffic.Walks.Where(w => w.To.Use == RoomUseKind.Visit).ToList();
            if (by.Count == 0) continue; // no way to the hearth, or none
            warmed++;
            var id = Assert.Single(by).Id;
            Assert.NotEqual(3, id);
            Assert.NotNull(r.Furniture[by[0].To.Piece].Item.Flame);
            traffic.Advance(by[0].Seconds - 0.1);
            Assert.Equal(by[0].To, traffic.Actors().Single(a => a.Figure.Guest.Id == id).Figure.Place); // stands at the fire
            for (var t = by[0].Seconds; t < 60 && traffic.Walks.Any(w => w.OneWay); t += 0.1) traffic.Advance(t);
            Assert.DoesNotContain(traffic.Walks, w => w.OneWay);
        }
        Assert.True(warmed > 0);
    }

    [Fact]
    public void PeopleComeThroughTheDoorOneAfterAnother()
    {
        var r = AllRooms.Value.First(r => r.Id == "tavern");
        var traffic = TrafficOf(r);
        traffic.Advance(0);
        traffic.SetGuests([.. Enumerable.Range(1, 4).Select(i => Guest(i, RoomTask.Sit, -1))], walk: true);
        Assert.Equal(4, traffic.Walks.Count());
        Assert.Single(traffic.Actors());
        traffic.Advance(0.8);
        Assert.Equal(2, traffic.Actors().Count);
        for (var t = 1.0; t < 30; t += 0.5) traffic.Advance(t);
        Assert.Equal(4, traffic.Actors().Count);
    }

    [Fact]
    public void OnlyThingsThatAreThereAreCarried()
    {
        var (fetched, brought) = (0, 0);
        foreach (var r in AllRooms.Value.Where(r => r.Workers > 0 && Look.Room(r.Id)!.Furnishing.Any(f => f.Item.Goods == GoodsSource.Input)).Where((_, i) => i % 7 == 0))
        {
            foreach (var full in new[] { true, false })
            {
                var traffic = TrafficOf(r);
                var recipe = TestData.Defs.RecipeFor(r.Id);
                if (recipe is null) continue;
                var stocks = !full ? RoomStocks.Empty : RoomStocks.Empty with
                {
                    Input = Stock(10, [.. recipe.Inputs.Keys.Select(k => (k, 3))]), Output = Stock(10, [.. recipe.Outputs.Keys.Select(k => (k, 3))]),
                };
                traffic.SetGuests([.. Enumerable.Range(0, r.Workers).Select(i => Guest(i, RoomTask.Work, i))], walk: false);
                traffic.SetGoods(RoomStock.Fill(r.Furniture, stocks, Look));
                for (var t = 0.0; t < 120; t += 0.25)
                {
                    traffic.Advance(t);
                    var hands = traffic.Actors().Where(a => a.Load is not null).ToList();
                    // What is in somebody's hands is missing on its shelf.
                    Assert.Equal(traffic.Stored.Count - hands.Count, traffic.Goods().Count);
                    if (hands.Count == 0) continue;
                    Assert.True(full, $"{r}: something out of nothing");
                    var walk = Assert.Single(traffic.Walks, w => w.Id == hands[0].Figure.Guest.Id);
                    Assert.Contains(traffic.Stored, g => g.Piece == walk.Load!.Piece && g.Resource == hands[0].Load);
                    Assert.Equal(walk.Load!.Out ? GoodsSource.Output : GoodsSource.Input, r.Furniture[walk.Load.Piece].Item.Goods);
                    if (walk.Load.Out) brought++; else fetched++;
                }
            }
        }
        Assert.True(fetched > 0 && brought > 0, $"fetched {fetched}, brought {brought}");
    }

    [Fact]
    public void AThingTakenAwayMeanwhileIsNotBroughtBack()
    {
        var r = AllRooms.Value.First(r => r.Id == "bakery");
        var traffic = TrafficOf(r);
        traffic.SetGuests([Guest(1, RoomTask.Work, 0)], walk: false);
        traffic.SetGoods(RoomStock.Fill(r.Furniture, RoomStocks.Empty with { Input = Stock(10, ("flour", 5)) }, Look));
        var t = 0.0;
        while (!traffic.Walks.Any(w => w.Load is { Out: false }) && t < 600) traffic.Advance(t += 0.25);
        Assert.Contains(traffic.Walks, w => w.Load is { Resource: "flour" });
        traffic.SetGoods([]);
        Assert.All(traffic.Walks, w => Assert.Null(w.Load));
    }

    [Fact]
    public void TheOrderKeyChangesWhenTheWalkerPassesSomething()
    {
        var room = new OrientedRect(new Vec2(0, 0), 6, 6, 0);
        RoomPiece Box(double x, double y) => new(null, new RoomBlock(x - 0.3, y - 0.3, x + 0.3, y + 0.3, 0, 1), []);
        RoomBlock Walker(double x, double y) => new RoomPlace(RoomUseKind.Stand, x, y, 0, default, false, null, 0).Block;
        RoomPiece[] pieces = [Box(0, 0)];
        var behind = RoomContents.OrderKey(room, pieces, Walker(-1, -1));
        Assert.Equal(behind, RoomContents.OrderKey(room, pieces, Walker(-1.2, -0.9)));
        Assert.NotEqual(behind, RoomContents.OrderKey(room, pieces, Walker(1, 1)));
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
            { "cutaway": { "cut": "cut_wall", "night": 2 }, "walk": { "every": 5, "speed": 0 },
              "furniture": {
                "bed": { "size": [1, 2], "solids": [ { "size": [1, 1, 1], "material": "wood" } ], "spots": [ { "use": "sleep", "at": [0, 0, 0] }, { "use": "sit", "at": [0] } ], "slots": [ [1] ] },
                "rack": { "size": [1, 1], "solids": [ { "size": [1, 1, 1], "material": "wood" } ], "holds": { "gold": { "size": [1, 1], "solids": [ { "size": [1, 1, 1], "material": "wood" } ] } } } },
              "goods": { "mana": { "size": [1, 1] } },
              "buildings": { "house": { "floor": "floor_boards", "furniture": [ { "item": "bed", "goods": "input" } ] } } }
            """, TestData.Defs, Catalog.Style.Materials));
        foreach (var part in new[] { "needs a cover", "a spot of 'bed'", "a slot of 'bed'", "'gold'", "no slots", "'mana'", "bed shows goods", "cutaway night", "walk needs" }) Assert.Contains(part, ex.Message);
    }
}
