using System.Text;
using Godot;
using Settlement.Core.Defs;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>Trade: caravans, prices and the standing order for each resource.</summary>
public sealed partial class TradePanel : SidePanel
{
    private const int AmountStep = 10;

    private Label _body = null!;
    private int _index;

    public Label Body => _body;
    /// <summary>Resource the order buttons act on.</summary>
    public string? Resource => Goods().ElementAtOrDefault(_index)?.Id;

    protected override string Title => "Торгівля";

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column, wrap: true);
        var tradeRow = AddRow(column);
        AddButton(tradeRow, "trade_prev", "<", () => { _index = (_index + Goods().Count - 1) % Goods().Count; Refresh(); });
        AddButton(tradeRow, "trade_next", ">", () => { _index = (_index + 1) % Goods().Count; Refresh(); });
        AddButton(tradeRow, "trade_sell", "Продавати", () => Order(TradeMode.Sell, 0));
        AddButton(tradeRow, "trade_buy", "Купувати", () => Order(TradeMode.Buy, 0));
        AddButton(tradeRow, "trade_none", "Не торгувати", () => Order(TradeMode.None, 0));
        var tradeRow2 = AddRow(column);
        AddButton(tradeRow2, "trade_amount_down", "Межа −", () => Order(null, -AmountStep));
        AddButton(tradeRow2, "trade_amount_up", "Межа +", () => Order(null, AmountStep));
    }

    public override void Bind() => _index = 0;

    private List<ResourceDef> Goods() => Defs.Resources.Where(r => r.Price > 0).ToList();

    /// <summary>Sets the order of the selected resource: a new mode and/or a changed amount.</summary>
    private void Order(TradeMode? mode, int amountDelta)
    {
        if (Resource is not { } res) return;
        var w = World;
        var current = w.TradeOrders.GetValueOrDefault(res);
        var newMode = mode ?? current?.Mode ?? TradeMode.None;
        if (newMode == TradeMode.None) { Sim.Enqueue(new SetTradeOrderCommand(res, TradeMode.None, 0)); return; }
        // A new order starts at today's stock: sell what comes on top of it, or buy a bit more.
        var amount = current is not null && mode is null ? current.Amount : current?.Amount ?? w.StockTotal(res);
        if (current is null && newMode == TradeMode.Buy) amount += AmountStep;
        Sim.Enqueue(new SetTradeOrderCommand(res, newMode, Math.Max(0, amount + amountDelta)));
    }

    public override void Refresh()
    {
        var w = World;
        var trade = w.Defs.Trade;
        var currency = w.Defs.Resource(trade.Currency).Name;
        var text = new StringBuilder();
        var post = w.Buildings.Any(b => w.Defs.Building(b.DefId).TradePost && w.IsComplete(b.Id));
        if (!post) text.AppendLine("Немає торгового пункту (потрібна технологія «Торгівля»).");
        else if (w.Caravans.Count > 0)
            text.AppendLine(w.Caravans[0].Phase switch
            {
                CaravanPhase.Arriving => "Каравана йде до торгового пункту.",
                CaravanPhase.Trading => "Каравана торгує на пункті.",
                _ => "Каравана відходить.",
            });
        else if (w.Diplomacy.Journeys.FirstOrDefault(j => j.Kind == Settlement.Simulation.Diplomacy.PartyKind.Caravan) is { } coming)
            text.AppendLine($"Наступна каравана: {Names.Faction(w, coming.Faction)}, ≈{Math.Max(0, coming.ArrivesDay - w.Day)} дн.");
        else
        {
            var next = Math.Max(0, w.LastCaravanDay + trade.IntervalDays - w.Day);
            text.AppendLine(trade.Seasons.Contains(w.Season.Id)
                ? $"Наступна каравана: ≈{next:0} дн."
                : $"Каравани не ходять у таку пору ({w.Season.Name.ToLowerInvariant()}).");
        }
        text.AppendLine($"{currency}: {w.StockTotal(trade.Currency)}");
        if (w.LastTrade is { } last)
        {
            string List(IReadOnlyDictionary<string, int> goods) =>
                goods.Count == 0 ? "нічого" : string.Join(", ", goods.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"));
            text.AppendLine($"Остання каравана: продано {List(last.Sold)} (+{last.CoinsEarned}), куплено {List(last.Bought)} (−{last.CoinsSpent})");
        }
        if (FameRules.PriceFactor(w, null) is > 1.005 and var risk) text.AppendLine($"Через лиху славу купці беруть у середньому на {(risk - 1) * 100:0}% дорожче.");
        text.AppendLine("Товар: наказ · ми продаємо / купуємо за");
        var goods = Goods();
        _index = Math.Clamp(_index, 0, goods.Count - 1);
        for (var i = 0; i < goods.Count; i++)
        {
            var r = goods[i];
            var order = w.TradeOrders.GetValueOrDefault(r.Id) switch
            {
                { Mode: TradeMode.Sell } o => $"продавати понад {o.Amount}",
                { Mode: TradeMode.Buy } o => $"купувати до {o.Amount}",
                _ => "—",
            };
            var sell = r.Price * w.Market.Sell(r.Id);
            var buy = r.Price * DiplomacyRules.Markup(w, null) * w.Market.Buy(r.Id);
            text.AppendLine($"{(i == _index ? ">" : "  ")} {r.Name} ({w.StockTotal(r.Id)}): {order} · {sell:0.0} / {buy:0.0}");
        }
        _body.Text = text.Tidy();
    }
}
