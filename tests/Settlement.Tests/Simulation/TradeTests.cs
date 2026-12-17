using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Tests.Simulation;

/// <summary>Trading post, caravans, orders and prices (stage 4).</summary>
public class TradeTests
{
    private static readonly Vec2 PostPos = new(70, 80);

    /// <summary>
    /// A village with a finished trading post; the next caravan is due now. No factions: these tests are
    /// about the market, so the caravans bring the common goods of trade.json (faction caravans: DiplomacyTests).
    /// </summary>
    private static (EconomyFixture F, BuildingId Post) Market(int wood = 100, int coins = 0)
    {
        var f = new EconomyFixture(settlers: 0, wood: wood, stone: 0, forest: false);
        f.World.Diplomacy.Factions.Clear();
        if (coins > 0) f.World.AddToStorages("coins", coins, EconomyFixture.StorePos);
        f.World.CompleteResearch("commerce");
        var post = f.World.AddBuilding("trading_post", PostPos, 0, complete: true).Id;
        f.World.LastCaravanDay = -100;
        ClimateTests.SetClimate(f.World, "summer");
        return (f, post);
    }

    private static TradeRecord WaitForTrade(EconomyFixture f)
    {
        var traded = new List<CaravanTraded>();
        f.Sim.Events.Subscribe<CaravanTraded>(traded.Add);
        f.RunUntil(() => traded.Count > 0, 250);
        return traded[0].Record;
    }

    [Fact]
    public void CaravanWalksInFromTheMapEdgeTradesAndLeaves()
    {
        var (f, post) = Market();
        var spawned = new List<CaravanSpawned>();
        var left = new List<CaravanLeft>();
        f.Sim.Events.Subscribe<CaravanSpawned>(spawned.Add);
        f.Sim.Events.Subscribe<CaravanLeft>(left.Add);

        f.Run(0.2);
        var caravan = Assert.Single(f.World.Caravans);
        Assert.Single(spawned);
        var p = caravan.Position;
        var size = f.World.Map.Width * f.World.Map.CellSize;
        Assert.True(p.X < 2 || p.Y < 2 || p.X > size - 2 || p.Y > size - 2, $"starts at the edge, not {p}");

        WaitForTrade(f);
        Assert.True(caravan.Position.DistanceTo(f.World.AccessPoint(post)!.Value) < 0.5);
        Assert.Equal(CaravanPhase.Trading, caravan.Phase);
        f.RunUntil(() => left.Count > 0, f.World.Defs.Trade.StaySeconds + 250);
        Assert.Empty(f.World.Caravans);
        Assert.Equal(f.World.Day, f.World.LastCaravanDay); // the next one comes intervalDays later
    }

    [Fact]
    public void SellOrderSellsTheSurplusAndLowersThePrice()
    {
        var (f, _) = Market(wood: 100);
        f.Sim.Enqueue(new SetTradeOrderCommand("wood", TradeMode.Sell, 70));
        var record = WaitForTrade(f);

        Assert.Equal(30, record.Sold["wood"]);
        Assert.Equal(70, f.Stock("wood"));
        // 30 units from price 1 falling by 2 % each: about 23.9 coins, whole coins go to storage.
        var expected = Enumerable.Range(0, 30).Sum(i => Math.Pow(0.98, i));
        Assert.Equal((int)expected, f.Stock("coins"));
        Assert.Equal(f.Stock("coins"), record.CoinsEarned);
        Assert.Equal(Math.Pow(0.98, 30), f.World.Market.Sell("wood"), 6);
    }

    [Fact]
    public void CaravanBuysNoMoreThanItsCapacity()
    {
        var (f, _) = Market(wood: 200);
        f.Sim.Enqueue(new SetTradeOrderCommand("wood", TradeMode.Sell, 0));
        var record = WaitForTrade(f);
        Assert.Equal(f.World.Defs.Trade.BuyCapacity, record.Sold["wood"]);
        Assert.True(f.World.Market.Sell("wood") >= f.World.Defs.Trade.MinPriceFactor);
    }

    [Fact]
    public void BuyOrderSpendsCoinsAndRaisesThePrice()
    {
        var (f, _) = Market(wood: 0, coins: 100);
        f.Sim.Enqueue(new SetTradeOrderCommand("tools", TradeMode.Buy, 4));
        var record = WaitForTrade(f);

        Assert.Equal(4, f.Stock("tools"));
        Assert.Equal(4, record.Bought["tools"]);
        var price = f.World.Defs.Resource("tools").Price * f.World.Defs.Trade.Markup; // 18
        var cost = Enumerable.Range(0, 4).Sum(i => price * Math.Pow(1.02, i));
        Assert.Equal(100 - (int)Math.Ceiling(cost), f.Stock("coins"));
        Assert.True(f.World.Market.Buy("tools") > 1);
    }

    [Fact]
    public void NotEnoughCoinsBuysWhatTheyCover()
    {
        var (f, _) = Market(wood: 0, coins: 40);
        f.Sim.Enqueue(new SetTradeOrderCommand("tools", TradeMode.Buy, 10));
        var record = WaitForTrade(f);
        Assert.Equal(2, record.Bought["tools"]); // 18 + 18.36 ≤ 40 < + 18.73
        Assert.Equal(2, f.Stock("tools"));
        Assert.InRange(f.Stock("coins"), 3, 4);
    }

    [Fact]
    public void PricesRecoverDayByDay()
    {
        var (f, _) = Market();
        f.World.Market.SellFactor["wood"] = 0.5;
        f.World.Market.BuyFactor["tools"] = 2;
        f.Run(f.World.Defs.Calendar.SecondsPerDay + 1);
        var r = f.World.Defs.Trade.PriceRecoveryPerDay;
        Assert.Equal(0.5 + 0.5 * r, f.World.Market.Sell("wood"), 6);
        Assert.Equal(2 - 1 * r, f.World.Market.Buy("tools"), 6);
    }

    [Fact]
    public void NoCaravansWithoutAPostOrInWinter()
    {
        var f = new EconomyFixture(settlers: 0);
        f.World.LastCaravanDay = -100;
        f.Run(5);
        Assert.Empty(f.World.Caravans);

        var (g, _) = Market();
        ClimateTests.SetClimate(g.World, "winter");
        g.Run(5);
        Assert.Empty(g.World.Caravans);
    }

    [Fact]
    public void OrdersAreOnlyForTradableGoods()
    {
        var (f, _) = Market();
        var rejected = new List<CommandRejected>();
        f.Sim.Events.Subscribe<CommandRejected>(rejected.Add);
        f.Sim.Enqueue(new SetTradeOrderCommand("coins", TradeMode.Sell, 0));
        f.Sim.Enqueue(new SetTradeOrderCommand("gold", TradeMode.Buy, 5));
        f.Sim.Enqueue(new SetTradeOrderCommand("bread", TradeMode.Sell, 10));
        f.Sim.Enqueue(new SetTradeOrderCommand("bread", TradeMode.None, 0));
        f.Run(0.1);
        Assert.Equal(2, rejected.Count);
        Assert.Empty(f.World.TradeOrders);
    }

    [Fact]
    public void DemolishedPostSendsTheCaravanAway()
    {
        var (f, post) = Market();
        f.Run(1);
        Assert.Single(f.World.Caravans);
        f.Sim.Enqueue(new DemolishBuildingCommand(post));
        f.Run(1);
        Assert.Equal(CaravanPhase.Leaving, f.World.Caravans[0].Phase);
    }
}
