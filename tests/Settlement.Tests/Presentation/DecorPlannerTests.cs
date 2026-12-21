using Settlement.Simulation.Buildings;
using Settlement.Core.Geometry;
using Settlement.Presentation.Buildings;
using Settlement.Presentation.Flora;

namespace Settlement.Tests.Presentation;

public class DecorPlannerTests
{
    private static readonly Lazy<VisualCatalog> Catalog = new(() =>
        VisualCatalog.LoadFromDirectory(Path.Combine(TestData.RepoRoot, "data", "visuals"), TestData.Defs));

    private static List<DecorSite> Village() =>
    [
        new(1, "house", new OrientedRect(new Vec2(20, 20), 6, 5, 0.3), 1, BuildingCondition.Intact, true),
        new(2, "woodcutter", new OrientedRect(new Vec2(40, 20), 6, 6, 0), 1, BuildingCondition.Intact, true),
        new(3, "woodshed", new OrientedRect(new Vec2(48, 22), 5, 4, 0), 1, BuildingCondition.Intact, true),
        new(4, "smithy", new OrientedRect(new Vec2(20, 40), 6, 5, -0.5), 1, BuildingCondition.Intact, true),
        new(5, "house", new OrientedRect(new Vec2(40, 40), 6, 5, 1.1), 1, BuildingCondition.Ruin, true),
        new(6, "barracks", new OrientedRect(new Vec2(70, 40), 10, 8, 0.2), 1, BuildingCondition.Intact, false),
    ];

    /// <summary>The woodcutter (2) and the woodshed (3) form an active timber yard.</summary>
    private static readonly DecorPair[] TimberYard = [new("timber_yard", 2, 3)];

    private static List<FloraInstance> Plan(List<DecorSite> sites, ulong seed = 777, IEnumerable<DecorPair>? pairs = null) =>
        DecorPlanner.Plan(sites, Catalog.Value, new FloraObstacles(sites.Select(s => s.Footprint), null), _ => true, seed, pairs ?? TimberYard);

    private static string Name(FloraInstance f) => Catalog.Value.Flora.Species[f.Species].Id;

    [Fact]
    public void YardsAreDeterministicAndIndependentOfTheSiteOrder()
    {
        var sites = Village();
        var a = Plan(sites);
        Assert.NotEmpty(a);
        Assert.Equal(a, Plan(sites));
        sites.Reverse();
        Assert.Equal(a, Plan(sites));
        Assert.NotEqual(a, Plan(Village(), 778));
    }

    [Fact]
    public void PropsStayOutOfFootprintsOffEachOtherAndOutOfTheDoorway()
    {
        var sites = Village();
        var props = Plan(sites);
        // Props only, but for the weeds growing on a ruin (stage R9e).
        Assert.All(props, p => Assert.True(Catalog.Value.Flora.Species[p.Species].Prop || Name(p) is "grass" or "bush", Name(p)));
        foreach (var p in props)
        {
            var at = new Vec2(p.X, p.Y);
            Assert.All(sites, s => Assert.False(s.Footprint.Contains(at), $"{Name(p)} in {s.DefId}"));
        }
        for (var i = 0; i < props.Count; i++)
        for (var j = i + 1; j < props.Count; j++)
            Assert.True(new Vec2(props[i].X, props[i].Y).DistanceTo(new Vec2(props[j].X, props[j].Y)) > 0.3);
        // In front of the house door (local x 0, y just past the front wall) the path is free.
        var house = sites[0].Footprint;
        foreach (var p in props)
        {
            var local = house.ToLocal(new Vec2(p.X, p.Y));
            Assert.False(Math.Abs(local.X) < DecorPlanner.DoorPath && local.Y > house.Depth / 2 && local.Y < house.Depth / 2 + 1.5, Name(p));
        }
    }

    [Fact]
    public void BuildingsGetTheirOwnTradeAroundThem()
    {
        var sites = Village();
        var props = Plan(sites);
        List<string> Near(DecorSite s) => props.Where(p => s.Footprint.Center.DistanceTo(new Vec2(p.X, p.Y)) < Math.Max(s.Footprint.Width, s.Footprint.Depth)).Select(Name).ToList();
        Assert.Contains("chopping_block", Near(sites[1]));
        Assert.Contains("anvil", Near(sites[3]));
        // A ruin is surrounded by rubble, boards and weeds only; a site still being built has no yard yet.
        Assert.All(Near(sites[4]).Where(n => n != "log_cart"), n => Assert.True(n is "rubble" or "debris" or "grass" or "bush" || Near(sites[3]).Contains(n) || Near(sites[1]).Contains(n), n));
        Assert.Contains("rubble", Near(sites[4]));
        Assert.DoesNotContain(props, p => sites[5].Footprint.Center.DistanceTo(new Vec2(p.X, p.Y)) < 9);
    }

    [Fact]
    public void ActiveCombinationsShareAPropBetweenThem()
    {
        var sites = Village();
        var carts = Plan(sites).Where(p => Name(p) == "log_cart").ToList();
        Assert.Single(carts);
        var mid = DecorPlanner.Between(sites[1].Footprint, sites[2].Footprint);
        Assert.True(mid.DistanceTo(new Vec2(carts[0].X, carts[0].Y)) < 4);
        // The same buildings without an active combination (e.g. the shed burnt down to half) share nothing.
        Assert.DoesNotContain(Plan(sites, pairs: []), p => Name(p) == "log_cart");
        // A pair naming a building that is gone is skipped.
        Assert.DoesNotContain(Plan(sites, pairs: [new("timber_yard", 2, 99)]), p => Name(p) == "log_cart");
        // The order of the pairs does not matter.
        DecorPair[] two = [new("timber_yard", 2, 3), new("well_street", 1, 4)];
        Assert.Equal(Plan(sites, pairs: two), Plan(sites, pairs: two.Reverse()));
    }

    [Fact]
    public void CombinationPropFindsRoomEvenWhenThePairStandsClose()
    {
        // The woodshed 1 m from the woodcutter: the cart does not fit in the gap, but it still
        // stands by the pair (it is placed before the yard decor, which would crowd it out).
        var sites = Village();
        sites[2] = sites[2] with { Footprint = new OrientedRect(new Vec2(46.5, 20), 5, 4, 0) };
        var carts = Plan(sites).Where(p => Name(p) == "log_cart").ToList();
        var cart = Assert.Single(carts);
        Assert.True(DecorPlanner.Between(sites[1].Footprint, sites[2].Footprint).DistanceTo(new Vec2(cart.X, cart.Y)) < 6);
    }

    [Fact]
    public void BetweenIsTheMiddleOfTheGap()
    {
        var a = new OrientedRect(new Vec2(0, 0), 10, 8, 0);
        var b = new OrientedRect(new Vec2(9, 0), 4, 4, 0); // gap from x = 5 to x = 7
        Assert.Equal(new Vec2(6, 0), DecorPlanner.Between(a, b));
    }

    [Fact]
    public void PropsKeepOffBlockedGround()
    {
        var sites = Village();
        var props = DecorPlanner.Plan(sites, Catalog.Value, new FloraObstacles(sites.Select(s => s.Footprint), null), p => p.X < 30, 777);
        Assert.All(props, p => Assert.True(p.X < 30));
    }

    [Fact]
    public void PropVariantsLineUpWithTheBuilding()
    {
        var woodpile = Catalog.Value.Flora.Find("woodpile")!;
        Assert.True(woodpile.Prop);
        Assert.Equal(0, woodpile.VariantFacing(0));
        Assert.Equal(woodpile.VariantFacing(0.1), woodpile.VariantFacing(Math.PI + 0.1));
        for (var v = 0; v < woodpile.Variants; v++)
            Assert.Equal(v, woodpile.VariantFacing(woodpile.VariantYaw(v)));
    }

    /// <summary>Stage R9e: the yard follows the condition as the data says ("conditions").</summary>
    [Fact]
    public void AYardThinsOutWithWearAndCollectsDebrisAndWeeds()
    {
        var catalog = Catalog.Value;
        Assert.True(catalog.DecorOf(BuildingCondition.Worn).Keep < 1);
        Assert.Equal(0, catalog.DecorOf(BuildingCondition.Ruin).Keep);
        Assert.Same(ConditionDecor.None, catalog.DecorOf(BuildingCondition.Intact));

        // Many houses in each condition, far apart, so every yard has room.
        List<DecorSite> Row(BuildingCondition condition) => Enumerable.Range(0, 30)
            .Select(i => new DecorSite((ulong)(100 + i), "house", new OrientedRect(new Vec2(20 + 25 * i, 20), 6, 5, 0), 1, condition, true)).ToList();
        Dictionary<string, int> Count(BuildingCondition condition)
        {
            var sites = Row(condition);
            return DecorPlanner.Plan(sites, catalog, new FloraObstacles(sites.Select(s => s.Footprint), null), _ => true, 777)
                .GroupBy(Name).ToDictionary(g => g.Key, g => g.Count());
        }
        var own = catalog.Building("house").Decor.Select(r => catalog.Flora.Species[r.Prop].Id).ToHashSet();
        int Own(Dictionary<string, int> c) => c.Where(kv => own.Contains(kv.Key)).Sum(kv => kv.Value);
        var intact = Count(BuildingCondition.Intact);
        var worn = Count(BuildingCondition.Worn);
        var damaged = Count(BuildingCondition.Damaged);
        var ruin = Count(BuildingCondition.Ruin);
        Assert.True(Own(worn) < Own(intact) && Own(damaged) < Own(worn), $"{Own(intact)} {Own(worn)} {Own(damaged)}");
        Assert.False(intact.ContainsKey("debris"));
        Assert.True(damaged.GetValueOrDefault("debris") >= 30);
        Assert.Equal(0, Own(ruin));
        Assert.True(ruin.GetValueOrDefault("rubble") >= 60 && ruin.GetValueOrDefault("grass") > 0, string.Join(", ", ruin));
    }

    [Fact]
    public void ConditionYardsAreValidated()
    {
        var dir = Directory.CreateTempSubdirectory("visuals");
        try
        {
            foreach (var f in Directory.GetFiles(Path.Combine(TestData.RepoRoot, "data", "visuals")))
                File.Copy(f, Path.Combine(dir.FullName, Path.GetFileName(f)));
            var path = Path.Combine(dir.FullName, VisualCatalog.BuildingsFile);
            var text = File.ReadAllText(path).Replace("\"worn\":    { \"keep\": 0.75", "\"mouldy\":  { \"keep\": 1.5");
            File.WriteAllText(path, text);
            var error = Assert.Throws<InvalidDataException>(() => VisualCatalog.LoadFromDirectory(dir.FullName, TestData.Defs));
            Assert.Contains("unknown condition", error.Message);
        }
        finally { dir.Delete(true); }
    }
}
