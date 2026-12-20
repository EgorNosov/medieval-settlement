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
        new(1, "house", new OrientedRect(new Vec2(20, 20), 6, 5, 0.3), 1, BuildingCondition.New, true),
        new(2, "woodcutter", new OrientedRect(new Vec2(40, 20), 6, 6, 0), 1, BuildingCondition.New, true),
        new(3, "woodshed", new OrientedRect(new Vec2(48, 22), 5, 4, 0), 1, BuildingCondition.New, true),
        new(4, "smithy", new OrientedRect(new Vec2(20, 40), 6, 5, -0.5), 1, BuildingCondition.New, true),
        new(5, "house", new OrientedRect(new Vec2(40, 40), 6, 5, 1.1), 1, BuildingCondition.Ruin, true),
        new(6, "barracks", new OrientedRect(new Vec2(70, 40), 10, 8, 0.2), 1, BuildingCondition.New, false),
    ];

    private static List<FloraInstance> Plan(List<DecorSite> sites, ulong seed = 777) =>
        DecorPlanner.Plan(sites, Catalog.Value, new FloraObstacles(sites.Select(s => s.Footprint), null), _ => true, seed);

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
        Assert.All(props, p => Assert.True(Catalog.Value.Flora.Species[p.Species].Prop));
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
        // A ruin is surrounded by rubble only; a site still being built has no yard yet.
        Assert.All(Near(sites[4]).Where(n => n != "log_cart"), n => Assert.True(n is "rubble" || Near(sites[3]).Contains(n) || Near(sites[1]).Contains(n), n));
        Assert.Contains("rubble", Near(sites[4]));
        Assert.DoesNotContain(props, p => sites[5].Footprint.Center.DistanceTo(new Vec2(p.X, p.Y)) < 9);
    }

    [Fact]
    public void NeighboursShareAPropBetweenThem()
    {
        var sites = Village();
        var carts = Plan(sites).Where(p => Name(p) == "log_cart").ToList();
        Assert.Single(carts);
        var mid = (sites[1].Footprint.Center + sites[2].Footprint.Center) * 0.5;
        Assert.True(mid.DistanceTo(new Vec2(carts[0].X, carts[0].Y)) < 4);
        // Far apart, they share nothing.
        var apart = Village();
        apart[2] = apart[2] with { Footprint = new OrientedRect(new Vec2(90, 90), 5, 4, 0) };
        Assert.DoesNotContain(Plan(apart), p => Name(p) == "log_cart");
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
}
