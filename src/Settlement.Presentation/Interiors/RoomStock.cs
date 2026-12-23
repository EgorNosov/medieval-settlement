using Settlement.Simulation.Buildings;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interiors;

/// <summary>Goods of one stock, in the order of the resource definitions, and the room it has.</summary>
public sealed record StockLook(IReadOnlyList<(string Resource, int Amount)> Goods, int Capacity)
{
    public static readonly StockLook Empty = new([], 0);
    public int Of(string resource) => Goods.FirstOrDefault(g => g.Resource == resource).Amount;
}

/// <summary>Every stock a room may show, as the simulation has it now.</summary>
/// <param name="Before">Finished buildings of the same kind built earlier: they show the first of the settlement's gear.</param>
public sealed record RoomStocks(StockLook Storage, StockLook Input, StockLook Output, StockLook Village, int Before)
{
    public static readonly RoomStocks Empty = new(StockLook.Empty, StockLook.Empty, StockLook.Empty, StockLook.Empty, 0);
}

/// <summary>Goods standing on a piece of furniture; <see cref="Look"/> is placed in the room's frame, its foot at <see cref="Z"/>.</summary>
/// <param name="Piece">Number of the furniture it stands on.</param>
public sealed record StoredGoods(PlacedFurniture Look, double Z, string Resource, int Piece);

/// <summary>
/// Puts real goods on the shelves of an opened room (stage R11d). Shelves and pallets show how full
/// a stock is and of what: every slot stands for an equal share of its capacity, whatever there is
/// a little of still shows, and an empty stock leaves them bare. Racks, stands and stalls made for
/// one thing show it piece by piece. Reads the simulation, never changes it.
/// </summary>
public static class RoomStock
{
    public static RoomStocks Read(GameWorld world, BuildingId id)
    {
        if (world.GetBuilding(id) is not { } building || world.GetState(id) is not { } state) return RoomStocks.Empty;
        StockLook Of(Settlement.Simulation.Resources.Stockpile? s) => s is null ? StockLook.Empty
            : new StockLook([.. world.Defs.Resources.Select(r => (r.Id, s.Amount(r.Id))).Where(g => g.Item2 > 0)], s.Capacity);
        var before = world.Buildings.Count(b => b.DefId == building.DefId && b.Id.Value < id.Value && world.IsComplete(b.Id));
        return new RoomStocks(Of(state.Storage), Of(state.Input), Of(state.Output),
            new StockLook([.. world.Defs.Resources.Select(r => (r.Id, world.StockTotal(r.Id))).Where(g => g.Item2 > 0)], world.StorageCapacityTotal), before);
    }

    public static IReadOnlyList<StoredGoods> Fill(IReadOnlyList<PlacedFurniture> furniture, RoomStocks stocks, InteriorLook look)
    {
        var result = new List<StoredGoods>();
        var numbers = new Dictionary<PlacedFurniture, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < furniture.Count; i++) numbers[furniture[i]] = i;
        foreach (var source in new[] { GoodsSource.Storage, GoodsSource.Input, GoodsSource.Output, GoodsSource.Village })
        {
            var stock = source switch
            {
                GoodsSource.Storage => stocks.Storage,
                GoodsSource.Input => stocks.Input,
                GoodsSource.Output => stocks.Output,
                _ => stocks.Village,
            };
            var pieces = furniture.Where(p => p.Item.Goods == source).ToList();

            // Any goods, by share.
            var slots = pieces.Where(p => p.Item.Holds.Count == 0).SelectMany(p => p.Item.Slots.Select((_, i) => (Piece: p, Slot: i))).ToList();
            var shown = stock.Goods.Where(g => look.Goods(g.Resource) is not null).ToList();
            var counts = Shares([.. shown.Select(g => g.Amount)], stock.Capacity, slots.Count);
            var next = 0;
            for (var g = 0; g < shown.Count; g++)
                for (var k = 0; k < counts[g]; k++, next++) Put(slots[next].Piece, slots[next].Slot, look.Goods(shown[g].Resource)!, shown[g].Resource);

            // Made for one thing: a unit in every slot, those of earlier buildings of this kind left out.
            var used = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in pieces.Where(p => p.Item.Holds.Count > 0))
                for (var i = 0; i < p.Item.Slots.Count; i++)
                    foreach (var (resource, held) in p.Item.Holds.OrderBy(h => h.Key, StringComparer.Ordinal))
                    {
                        var before = source == GoodsSource.Village ? stocks.Before * pieces.Where(q => q.Item.Holds.ContainsKey(resource)).Sum(q => q.Item.Slots.Count) : 0;
                        // What a stable has raised stands in it until it is fetched.
                        var have = Math.Max(0, stock.Of(resource) - before) + (source == GoodsSource.Village ? stocks.Output.Of(resource) : 0);
                        var n = used.GetValueOrDefault(resource);
                        if (n >= have) continue;
                        used[resource] = n + 1;
                        Put(p, i, held, resource);
                        break;
                    }
        }
        return result;

        void Put(PlacedFurniture p, int slot, FurnitureLook goods, string resource)
        {
            var s = p.Item.Slots[slot];
            var at = p.ToRoom(s.X, s.Y);
            result.Add(new StoredGoods(new PlacedFurniture(goods, at.X, at.Y, p.Quarter, p.Lot + 7 * slot), s.Z, resource, numbers[p]));
        }
    }

    /// <summary>
    /// How many of <paramref name="slots"/> each amount fills when all of them together hold
    /// <paramref name="capacity"/>: rounded up, so the last sack still shows; when that is too many,
    /// the biggest heaps give way.
    /// </summary>
    public static int[] Shares(IReadOnlyList<int> amounts, int capacity, int slots)
    {
        var counts = new int[amounts.Count];
        if (slots == 0) return counts;
        var per = Math.Max(1, (double)capacity / slots);
        for (var i = 0; i < counts.Length; i++) counts[i] = (int)Math.Min(slots, Math.Ceiling(amounts[i] / per - 1e-9));
        for (var over = counts.Sum() - slots; over > 0; over--)
        {
            var most = 0;
            for (var i = 1; i < counts.Length; i++)
                if (counts[i] > counts[most] || (counts[i] == counts[most] && amounts[i] < amounts[most])) most = i;
            counts[most]--;
        }
        return counts;
    }
}
