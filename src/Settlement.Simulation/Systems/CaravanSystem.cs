using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Navigation;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Merchant caravans. While a trading post stands, a caravan sets out every few days (in the
/// trading seasons) from the nearest reachable map edge, walks to the post, trades by the player's
/// orders, stays a while and walks back. Every unit sold lowers what merchants pay for it, every
/// unit bought raises their price; prices drift back to the base price day by day.
/// </summary>
public sealed class CaravanSystem : ISimulationSystem
{
    public int Interval => 1;

    public void Tick(SimContext c)
    {
        var w = c.World;
        RecoverPrices(w);
        foreach (var caravan in w.Caravans) caravan.PreviousPosition = caravan.Position;

        TrySpawn(c);
        for (var i = w.Caravans.Count - 1; i >= 0; i--)
        {
            var caravan = w.Caravans[i];
            if (Advance(c, caravan))
            {
                w.Caravans.RemoveAt(i);
                c.Events.Publish(new CaravanLeft(caravan.Id));
            }
        }
    }

    private static void RecoverPrices(GameWorld w)
    {
        var rate = w.Defs.Trade.PriceRecoveryPerDay;
        while (w.Market.LastRecoveryDay < w.Day)
        {
            w.Market.LastRecoveryDay++;
            foreach (var factors in new[] { w.Market.SellFactor, w.Market.BuyFactor })
                foreach (var key in factors.Keys.ToList())
                    factors[key] += (1 - factors[key]) * rate;
        }
    }

    // ----- Arrival -----

    private static void TrySpawn(SimContext c)
    {
        var w = c.World;
        PlanJourney(w);
        var trade = w.Defs.Trade;
        if (w.Caravans.Count > 0) return;
        // Merchants of a faction set out days ahead and are seen on the world map until they arrive.
        var journey = w.Diplomacy.Journeys.FirstOrDefault(j => j.Kind == PartyKind.Caravan && j.ArrivesDay <= w.Day);
        var faction = journey?.Faction;
        if (journey is null && !WhoComes(w)) return;
        if (journey is not null) w.Diplomacy.Journeys.Remove(journey);
        var post = w.Buildings
            .Where(b => w.Defs.Building(b.DefId).TradePost && w.IsComplete(b.Id))
            .OrderBy(b => b.Id.Value)
            .FirstOrDefault();
        if (post is null || w.AccessPoint(post.Id) is not { } access) return;

        // Try once per day, even if no edge can reach the post.
        if (journey is null) w.LastCaravanDay = w.Day;
        if ((RoadOf(w, faction, access) ?? FindEntry(w, access)) is not { } entry) return;
        var path = Pathfinder.FindPath(w.Nav, entry, access);
        if (path is null) return;

        var caravan = new Caravan(w.NextCaravanId++, entry, entry, post.Id) { Path = path, Faction = faction };
        var factionGoods = faction is null ? null : w.Defs.Factions.First(f => f.Id == faction).Goods;
        if (factionGoods is { Count: > 0 })
            foreach (var (res, n) in factionGoods.OrderBy(kv => kv.Key, StringComparer.Ordinal)) // fuller from a rich faction
                caravan.Goods[res] = Math.Max(1, (int)Math.Round(n * DiplomacyRules.WealthFactor(w, w.Diplomacy.Get(faction!)!)));
        else
            foreach (var g in trade.Goods) caravan.Goods[g.Resource] = g.Amount;
        if (faction is not null) w.Diplomacy.Get(faction)!.LastCaravanDay = w.Day;
        w.Caravans.Add(caravan);
        c.Events.Publish(new CaravanSpawned(caravan));
    }

    /// <summary>Whether a caravan of nobody's merchants is due (a game without factions): every intervalDays.</summary>
    private static bool WhoComes(GameWorld w) =>
        !HasFactions(w) && w.Day - w.LastCaravanDay >= w.Defs.Trade.IntervalDays && w.Defs.Trade.Seasons.Contains(w.Season.Id);

    private static bool HasFactions(GameWorld w) => w.Defs.Diplomacy.Enabled && w.Diplomacy.Factions.Any(f => DiplomacyRules.Def(w, f).Trades);

    /// <summary>
    /// Settles which faction's merchants come next and when: only factions at peace send them; with a trade
    /// agreement they come tradeAgreementIntervalDays after the last ones, otherwise intervalDays; near neighbours
    /// more often than far ones. The caravan sets out as many days before as its road is long.
    /// </summary>
    private static void PlanJourney(GameWorld w)
    {
        if (!HasFactions(w) || w.Diplomacy.Journeys.Any(j => j.Kind == PartyKind.Caravan)) return;
        if (!w.Buildings.Any(b => w.Defs.Building(b.DefId).TradePost && w.IsComplete(b.Id))) return;
        var atPeace = w.Diplomacy.Factions.Where(f => f.Stance == Stance.Peace && DiplomacyRules.Def(w, f).Trades && !DealRules.KeepsCaravans(w, f)).ToList();
        if (atPeace.Count == 0) return;
        var partners = atPeace.Where(f => f.TradeAgreement).ToList();
        var due = w.LastCaravanDay + (partners.Count > 0 ? w.Defs.Diplomacy.TradeAgreementIntervalDays : w.Defs.Trade.IntervalDays);
        Town TownOf(Faction f) => WorldMapRules.NearestToPlayer(w, f);
        long Arrival(Faction f) => Math.Max((long)Math.Ceiling(due), w.Day + WorldMapRules.DaysToPlayer(w, TownOf(f)));
        var who = (partners.Count > 0 ? partners : atPeace)
            .OrderByDescending(f => (Arrival(f) - f.LastCaravanDay) / (1.0 + WorldMapRules.DaysToPlayer(w, TownOf(f))))
            .ThenBy(f => f.Id, StringComparer.Ordinal).First();
        var arrives = Arrival(who);
        if (!w.Defs.Trade.Seasons.Contains(w.Defs.Seasons[w.Defs.SeasonIndexOfDay(arrives)].Id)) return; // nobody sets out into the winter
        w.LastCaravanDay = arrives;
        w.Diplomacy.Journeys.Add(new Journey
        {
            Faction = who.Id, Kind = PartyKind.Caravan, From = TownOf(who).Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
            StartDay = arrives - WorldMapRules.DaysToPlayer(w, TownOf(who)), ArrivesDay = arrives,
        });
    }

    /// <summary>The end of the road from the faction's town nearest to the settlement, if the post can be reached from there.</summary>
    private static Vec2? RoadOf(GameWorld w, string? faction, Vec2 access)
    {
        if (faction is null || w.Diplomacy.Get(faction) is not { } f) return null;
        var at = w.RoadEnd(WorldMapRules.NearestToPlayer(w, f).Position);
        return w.Nav.IsGround(at) && w.Nav.RegionOf(at) == w.Nav.RegionOf(access) ? at : null;
    }

    /// <summary>The walkable map-edge cell in the post's area closest to it.</summary>
    private static Vec2? FindEntry(GameWorld w, Vec2 target)
    {
        var region = w.Nav.RegionOf(target);
        if (region < 0) return null;
        Vec2? best = null;
        var bestDistance = double.MaxValue;
        void Try(int x, int y)
        {
            if (!w.Nav.IsGround(x, y) || w.Nav.RegionOf(x, y) != region) return;
            var p = w.Map.CellCenter(x, y);
            var d = p.DistanceTo(target);
            if (d < bestDistance) { bestDistance = d; best = p; }
        }
        for (var x = 0; x < w.Map.Width; x++) { Try(x, 0); Try(x, w.Map.Height - 1); }
        for (var y = 1; y < w.Map.Height - 1; y++) { Try(0, y); Try(w.Map.Width - 1, y); }
        return best;
    }

    // ----- Movement and trading -----

    /// <summary>Moves the caravan on; returns true when it has left the map.</summary>
    private static bool Advance(SimContext c, Caravan caravan)
    {
        var w = c.World;
        var postGone = w.GetBuilding(caravan.Post) is null;
        switch (caravan.Phase)
        {
            case CaravanPhase.Arriving:
                if (postGone) { StartLeaving(w, caravan); return false; }
                if (!Walk(c, caravan)) return false;
                var record = Exchange(w, caravan);
                w.LastTrade = record;
                if (caravan.Faction is { } id && w.Diplomacy.Get(id) is { } partner && (record.Sold.Count > 0 || record.Bought.Count > 0))
                {
                    FactionLore.Remember(w, partner, DeedKind.Trade, w.Defs.Diplomacy.TradeVisitAttitude);
                    partner.Wealth = Math.Max(0, partner.Wealth + record.CoinsSpent - record.CoinsEarned); // the coins stay with the faction
                    FactionLore.Learn(w, partner); // merchants talk
                }
                c.Events.Publish(new CaravanTraded(caravan.Id, record));
                caravan.Phase = CaravanPhase.Trading;
                caravan.Timer = w.Defs.Trade.StaySeconds;
                return false;
            case CaravanPhase.Trading:
                caravan.Timer -= c.Dt;
                if (caravan.Timer <= 1e-9 || postGone) StartLeaving(w, caravan);
                return false;
            default:
                return caravan.Path is null || Walk(c, caravan);
        }
    }

    private static void StartLeaving(GameWorld w, Caravan caravan)
    {
        caravan.Phase = CaravanPhase.Leaving;
        caravan.Path = Pathfinder.FindPath(w.Nav, caravan.Position, caravan.Exit);
        caravan.PathIndex = 0;
    }

    /// <summary>
    /// A new way from where the caravan is (its old one led over ice that broke up, stage R10c); if
    /// there is none to the post, it turns back, and if there is none home either, it leaves the map.
    /// </summary>
    internal static void FindWay(GameWorld w, Caravan caravan)
    {
        if (caravan.Phase == CaravanPhase.Trading) return;
        if (caravan.Phase == CaravanPhase.Arriving && w.AccessPoint(caravan.Post) is { } access
            && Pathfinder.FindPath(w.Nav, caravan.Position, access) is { } path)
        {
            caravan.Path = path;
            caravan.PathIndex = 0;
            return;
        }
        StartLeaving(w, caravan);
    }

    /// <summary>Walks along the path (terrain and roads change the speed); true at the end.</summary>
    private static bool Walk(SimContext c, Caravan caravan)
    {
        var w = c.World;
        var path = caravan.Path!;
        var budget = w.Defs.Trade.WalkSpeed * w.WalkSpeedFactor * c.Dt;
        while (budget > 1e-9 && caravan.PathIndex < path.Count)
        {
            var (cx, cy) = w.Nav.CellOf(caravan.Position);
            var cost = w.Nav.IsWalkable(cx, cy) ? w.Nav.Cost(cx, cy) : 1f;
            var target = path[caravan.PathIndex];
            var distance = caravan.Position.DistanceTo(target);
            var reach = budget / cost;
            if (reach >= distance)
            {
                caravan.Position = target;
                caravan.PathIndex++;
                budget -= distance * cost;
            }
            else
            {
                caravan.Position += (target - caravan.Position) * (reach / distance);
                budget = 0;
            }
        }
        return caravan.PathIndex >= path.Count;
    }

    /// <summary>
    /// Instant exchange with the settlement's storages: first sell orders (until the caravan's
    /// buying capacity), then buy orders (while coins and goods last).
    /// </summary>
    internal static TradeRecord Exchange(GameWorld w, Caravan caravan)
    {
        var trade = w.Defs.Trade;
        var market = w.Market;
        var currency = trade.Currency;
        var near = w.GetBuilding(caravan.Post)?.Position ?? caravan.Position;
        var sold = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var bought = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var earned = 0;
        var spent = 0;

        // ----- The settlement sells -----
        var capacity = trade.BuyCapacity;
        foreach (var (resource, order) in w.TradeOrders.Where(o => o.Value.Mode == TradeMode.Sell).ToList())
        {
            var basePrice = w.Defs.Resource(resource).Price;
            var units = Math.Min(capacity, w.StockTotal(resource) - order.Amount);
            for (var i = 0; i < units; i++)
            {
                if (Take(w, near, resource, 1) == 0) break;
                market.CoinBalance += basePrice * market.Sell(resource);
                market.SellFactor[resource] = Math.Max(trade.MinPriceFactor, market.Sell(resource) * (1 - trade.PriceStep));
                sold[resource] = sold.GetValueOrDefault(resource) + 1;
                capacity--;
            }
            // Whole coins go to storage; fractions wait in the balance.
            var coins = (int)Math.Floor(market.CoinBalance + 1e-9);
            var stored = Put(w, near, currency, coins);
            market.CoinBalance -= stored;
            earned += stored;
            if (capacity <= 0) break;
        }

        // ----- The settlement buys -----
        foreach (var (resource, order) in w.TradeOrders.Where(o => o.Value.Mode == TradeMode.Buy).ToList())
        {
            var basePrice = w.Defs.Resource(resource).Price;
            var units = Math.Min(caravan.Goods.GetValueOrDefault(resource), order.Amount - w.StockTotal(resource));
            for (var i = 0; i < units; i++)
            {
                var price = basePrice * DiplomacyRules.Markup(w, caravan.Faction) * market.Buy(resource);
                // Pay from the balance, topping it up with coins from storage.
                while (market.CoinBalance + 1e-9 < price && Take(w, near, currency, 1) == 1)
                {
                    market.CoinBalance += 1;
                    spent++;
                }
                if (market.CoinBalance + 1e-9 < price) break;
                if (Put(w, near, resource, 1) == 0) break;
                market.CoinBalance -= price;
                market.BuyFactor[resource] = Math.Min(trade.MaxPriceFactor, market.Buy(resource) * (1 + trade.PriceStep));
                caravan.Goods[resource]--;
                bought[resource] = bought.GetValueOrDefault(resource) + 1;
            }
        }
        // Change that adds up to a whole coin goes back to storage.
        var change = (int)Math.Floor(market.CoinBalance + 1e-9);
        var back = Put(w, near, currency, change);
        market.CoinBalance -= back;
        spent -= back;
        if (spent < 0) { earned -= spent; spent = 0; }
        return new TradeRecord(sold, bought, earned, spent);
    }

    private static int Take(GameWorld w, Vec2 near, string resource, int amount)
    {
        var taken = 0;
        foreach (var (_, storage) in w.StoragesByDistance(near))
        {
            taken += storage.TakeUnreserved(resource, amount - taken);
            if (taken >= amount) break;
        }
        return taken;
    }

    private static int Put(GameWorld w, Vec2 near, string resource, int amount)
    {
        var put = 0;
        foreach (var (_, storage) in w.StoragesFor(resource, near))
        {
            if (put >= amount) break;
            put += storage.Add(resource, amount - put);
        }
        return put;
    }
}
