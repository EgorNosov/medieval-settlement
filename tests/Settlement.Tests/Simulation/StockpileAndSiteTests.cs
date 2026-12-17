using Settlement.Simulation.Construction;
using Settlement.Simulation.Resources;

namespace Settlement.Tests.Simulation;

public class StockpileAndSiteTests
{
    [Fact]
    public void AddRespectsCapacity()
    {
        var s = new Stockpile(10);
        Assert.Equal(7, s.Add("wood", 7));
        Assert.Equal(3, s.Add("stone", 8));
        Assert.Equal(10, s.Total);
        Assert.Equal(0, s.FreeSpace);
    }

    [Fact]
    public void ReservedStockCannotBeClaimedTwice()
    {
        var s = new Stockpile(100);
        s.Add("wood", 8);
        Assert.True(s.ReserveOut("wood", 5));
        Assert.False(s.ReserveOut("wood", 5));
        Assert.Equal(3, s.Available("wood"));
        s.TakeReserved("wood", 5);
        Assert.Equal(3, s.Amount("wood"));
        Assert.Equal(3, s.Available("wood"));
    }

    [Fact]
    public void ReservedSpaceCountsAsUsed()
    {
        var s = new Stockpile(10);
        Assert.True(s.ReserveIn(8));
        Assert.Equal(2, s.FreeSpace);
        Assert.False(s.ReserveIn(5));
        s.StoreReserved("wood", 8);
        Assert.Equal(8, s.Total);
        Assert.Equal(0, s.ReservedIn);
    }

    [Fact]
    public void ReleasingMoreThanReservedIsABug()
    {
        var s = new Stockpile(10);
        Assert.Throws<InvalidOperationException>(() => s.ReleaseIn(1));
    }

    [Fact]
    public void SiteNeedsAllMaterialsBeforeWork()
    {
        var site = new ConstructionSite(new Dictionary<string, int> { ["wood"] = 10, ["stone"] = 5 }, workRequired: 4);
        Assert.False(site.AddWork(10)); // no materials yet: work does not count
        Assert.Equal(0, site.WorkDone);

        Assert.True(site.ReserveDelivery("wood", 10));
        Assert.False(site.ReserveDelivery("wood", 1)); // already fully claimed
        site.Deliver("wood", 10);
        site.ReserveDelivery("stone", 5);
        site.Deliver("stone", 5);
        Assert.True(site.AllDelivered);
        Assert.Equal(0.5, site.Progress, 6);

        Assert.False(site.AddWork(3));
        Assert.True(site.AddWork(1));
        Assert.True(site.IsComplete);
        Assert.Equal(1.0, site.Progress, 6);
    }

    [Fact]
    public void ReleasedDeliveryCanBeClaimedAgain()
    {
        var site = new ConstructionSite(new Dictionary<string, int> { ["wood"] = 5 }, 1);
        site.ReserveDelivery("wood", 5);
        site.ReleaseDelivery("wood", 5);
        Assert.Equal(5, site.Unclaimed("wood"));
    }
}
