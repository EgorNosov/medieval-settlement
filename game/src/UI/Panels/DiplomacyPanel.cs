using System.Text;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>Neighbours: attitudes, gifts, treaties, war and their requests (stage 7).</summary>
public sealed partial class DiplomacyPanel : SidePanel
{
    private const int AppealSlots = 4;
    /// <summary>Units (or coins) sent by one press of the gift button.</summary>
    private const int GiftStep = 10;

    private Label _body = null!;
    private Label _appealsBody = null!;
    private int _factionIndex;
    private int _giftIndex;
    /// <summary>Requests and offers shown with answer buttons (slot → item).</summary>
    private readonly List<(int Id, bool IsOffer)> _appeals = [];

    public Label Body => _body;
    public Label AppealsBody => _appealsBody;
    /// <summary>Faction the panel acts on.</summary>
    public Faction? Selected => World.Diplomacy.Factions.ElementAtOrDefault(_factionIndex);
    /// <summary>What the gift button sends to the selected faction.</summary>
    public string? GiftResource => GiftOptions().ElementAtOrDefault(_giftIndex);
    /// <summary>The request or offer behind each answer row (for the automated test).</summary>
    public IReadOnlyList<(int Id, bool IsOffer)> Appeals => _appeals;

    protected override string Title => "Дипломатія";

    protected override void Fill(VBoxContainer column)
    {
        var dipNav = AddRow(column);
        AddButton(dipNav, "dip:prev", "<", () => { StepFaction(-1); Refresh(); });
        AddButton(dipNav, "dip:next", ">", () => { StepFaction(1); Refresh(); });
        _body = AddBody(column, wrap: true);
        var giftRow = AddRow(column);
        AddButton(giftRow, "dip:gift_prev", "<", () => { StepGift(-1); Refresh(); });
        AddButton(giftRow, "dip:gift_next", ">", () => { StepGift(1); Refresh(); });
        AddButton(giftRow, "dip:gift", "Подарувати", () => Send(f => GiftResource is { } r ? new SendGiftCommand(f.Id, r, GiftStep) : null));
        var treatyRow = AddRow(column);
        AddButton(treatyRow, "dip:trade", "Торговий договір", () => Send(f => f.TradeAgreement ? new BreakTreatyCommand(f.Id, Treaty.TradeAgreement) : new ProposeTreatyCommand(f.Id, Treaty.TradeAgreement)));
        AddButton(treatyRow, "dip:alliance", "Союз", () => Send(f => f.Alliance ? new BreakTreatyCommand(f.Id, Treaty.Alliance) : new ProposeTreatyCommand(f.Id, Treaty.Alliance)));
        AddButton(treatyRow, "dip:aid", "Попросити допомоги", () => Send(f => new AskAidCommand(f.Id)));
        var warRow = AddRow(column);
        AddButton(warRow, "dip:war", "Оголосити війну", () => Send(f => new DeclareWarCommand(f.Id)));
        AddButton(warRow, "dip:peace", "Мир", () => Send(f => new ProposePeaceCommand(f.Id)));
        AddBody(column, size: 15).Text = "Звернення";
        _appealsBody = AddBody(column, wrap: true);
        var appealRow = new GridContainer { Columns = AppealSlots };
        column.AddChild(appealRow);
        for (var i = 0; i < AppealSlots; i++)
        {
            var slot = i;
            var pair = new HBoxContainer();
            appealRow.AddChild(pair);
            AddButton(pair, $"dip:yes{slot}", $"{slot + 1}: так", () => Answer(slot, true));
            AddButton(pair, $"dip:no{slot}", "ні", () => Answer(slot, false));
        }
    }

    public override void Bind() => _factionIndex = _giftIndex = 0;

    /// <summary>Makes a faction the one the panel acts on; false when there is no such faction.</summary>
    public bool Select(string factionId)
    {
        var i = World.Diplomacy.Factions.FindIndex(f => f.Id == factionId);
        if (i < 0) return false;
        _factionIndex = i;
        return true;
    }

    private void StepFaction(int delta)
    {
        var n = World.Diplomacy.Factions.Count;
        _factionIndex = n == 0 ? 0 : ((_factionIndex + delta) % n + n) % n;
        _giftIndex = 0;
    }

    /// <summary>What can be given to the selected faction: coins, then the goods it wants, then the rest in data order.</summary>
    private List<string> GiftOptions()
    {
        var w = World;
        if (Selected is not { } f) return [];
        var wants = w.Defs.Factions.First(d => d.Id == f.Id).Wants;
        return [w.Defs.Trade.Currency, .. wants, .. w.Defs.Resources.Where(r => r.Price > 0 && !wants.Contains(r.Id)).Select(r => r.Id)];
    }

    private void StepGift(int delta)
    {
        var n = GiftOptions().Count;
        _giftIndex = n == 0 ? 0 : ((_giftIndex + delta) % n + n) % n;
    }

    private void Send(Func<Faction, IGameCommand?> make)
    {
        if (Selected is { } f && make(f) is { } command) Sim.Enqueue(command);
        RequestRefresh();
    }

    private void Answer(int slot, bool accept)
    {
        if (slot >= _appeals.Count) return;
        var (id, isOffer) = _appeals[slot];
        Sim.Enqueue(isOffer ? new AnswerOfferCommand(id, accept) : new AnswerRequestCommand(id, accept));
        RequestRefresh();
    }

    private static string AttitudeWord(double a) => a switch
    {
        <= -50 => "ворожнеча",
        < -15 => "неприязнь",
        < 15 => "байдужість",
        < 50 => "приязнь",
        _ => "дружба",
    };

    public override void Refresh()
    {
        var w = World;
        var d = w.Defs.Diplomacy;
        if (Selected is not { } f)
        {
            _body.Text = "Сусідніх фракцій немає.";
            _appealsBody.Text = "";
            return;
        }
        var def = w.Defs.Factions.First(x => x.Id == f.Id);
        var text = new StringBuilder();
        text.AppendLine($"{def.Name} ({_factionIndex + 1}/{w.Diplomacy.Factions.Count}) — столиця {f.Capital.Name}");
        text.AppendLine(def.Description);
        text.AppendLine($"Ставлення: {f.Attitude:0} ({AttitudeWord(f.Attitude)})   " +
                        (f.Stance == Stance.War ? $"ВІЙНА з дня {f.StanceSince + 1}" : "мир"));
        var treaties = new List<string>();
        if (f.TradeAgreement) treaties.Add("торговий договір");
        if (f.Alliance) treaties.Add("союз");
        text.AppendLine("Договори: " + (treaties.Count > 0 ? string.Join(", ", treaties) : "немає"));
        text.AppendLine($"Населення {f.Population:0} · військо {f.Strength:0} · скарбниця {f.Wealth:0}");
        text.AppendLine("Міста: " + string.Join(", ", f.Towns.Select(t => $"{t.Name} {t.Population:0} ({WorldMapRules.DaysToPlayer(w, t)} дн. дороги)")));
        text.AppendLine("Хоче: " + string.Join(", ", def.Wants.Select(r => w.Defs.Resource(r).Name)));
        var parties = w.Diplomacy.Parties.Where(p => p.Faction == f.Id).ToList();
        text.AppendLine(parties.Count == 0 ? "На карті: нікого"
            : "На карті: " + string.Join("; ", parties.Select(p => $"{Units.PartyCaption(w, p).Split(" · ")[0].ToLowerInvariant()} ({p.Members.Count}) — {Units.PartyGoal(w, p)}")));
        if (f.AtWarWith is { } foeId) text.AppendLine($"Воює з: {Names.Faction(World, foeId)}");
        text.AppendLine("Стосунки: " + string.Join(", ", f.Relations.Select(kv => $"{Names.Faction(World, kv.Key)} {kv.Value:0}")) +
                        (f.AtWarWith is { } enemy ? $" — воює з «{Names.Faction(World, enemy)}»" : ""));
        // Whom it would gladly fight, but does not dare: the other side is too strong with its friends.
        var feared = w.Diplomacy.Factions.Where(o => o != f && f.AtWarWith is null && def.Aggression > 0 && f.Relations.GetValueOrDefault(o.Id) <= d.WarBelow
                && !DiplomacyRules.DaresToAttack(w, f, o))
            .Select(o => string.Join(" + ", DiplomacyRules.Friends(w, o, f).Select(x => x.Id).Prepend(o.Id).Select(id => Names.Faction(World, id)))).ToList();
        if (feared.Count > 0) text.AppendLine("Не наважується напасти на: " + string.Join(", ", feared));
        if (f.Stance == Stance.Peace && f.Attitude <= d.WarBelow && def.Aggression > 0 && !DiplomacyRules.DaresToAttack(w, f, null))
            text.AppendLine("Ненавидить вас, але боїться вашої сили.");
        var friends = DiplomacyRules.Friends(w, f, null).Select(x => Names.Faction(World, x.Id)).ToList();
        if (friends.Count > 0) text.AppendLine("Стоїть за нею: " + string.Join(", ", friends));
        if (GiftResource is { } gift)
        {
            var name = gift == w.Defs.Trade.Currency ? "Монети" : w.Defs.Resource(gift).Name;
            text.AppendLine($"Подарунок: {name} {GiftStep} (на складах {w.StockTotal(gift)}) → +{DiplomacyRules.GiftAttitude(w, f, gift, GiftStep):0.#}");
        }
        text.Append(f.Stance == Stance.War
            ? $"Мир коштує {DiplomacyRules.PeaceTribute(w, f)} монет."
            : $"Договір — від {d.TradeAgreementFrom:0}, союз — від {d.AllianceFrom:0}, допомога союзника — від {d.AidMinAttitude:0}.");
        _body.Text = text.Tidy();

        Buttons["dip:trade"].Text = f.TradeAgreement ? "Розірвати договір" : "Торговий договір";
        Buttons["dip:alliance"].Text = f.Alliance ? "Розірвати союз" : "Союз";
        Buttons["dip:war"].Disabled = f.Stance == Stance.War;
        Buttons["dip:peace"].Disabled = f.Stance != Stance.War;
        Buttons["dip:aid"].Disabled = !f.Alliance;

        // All factions' requests and offers, oldest first.
        _appeals.Clear();
        var lines = new List<string>();
        foreach (var r in w.Diplomacy.Requests.OrderBy(r => r.Id))
        {
            if (_appeals.Count >= AppealSlots) break;
            _appeals.Add((r.Id, false));
            lines.Add($"{_appeals.Count}. {Names.Faction(World, r.Faction)}: " + (r.Kind == RequestKind.Goods
                ? $"просить {w.Defs.Resource(r.Resource!).Name} {r.Amount} (є {w.StockTotal(r.Resource!)}), до дня {r.Until + 1}"
                : $"просить підтримки проти «{Names.Faction(World, r.Against ?? "")}», до дня {r.Until + 1}"));
        }
        foreach (var o in w.Diplomacy.Offers.OrderBy(o => o.Id))
        {
            if (_appeals.Count >= AppealSlots) break;
            _appeals.Add((o.Id, true));
            lines.Add($"{_appeals.Count}. {Names.Faction(World, o.Faction)} пропонує " + o.Kind switch
            {
                OfferKind.Peace => o.Tribute > 0 ? $"мир за {o.Tribute} монет" : "мир",
                OfferKind.TradeAgreement => "торговий договір",
                _ => "союз",
            } + $", до дня {o.Until + 1}");
        }
        _appealsBody.Text = lines.Count > 0 ? string.Join("\n", lines) : "Немає.";
        for (var i = 0; i < AppealSlots; i++)
        {
            Buttons[$"dip:yes{i}"].Visible = i < _appeals.Count;
            Buttons[$"dip:no{i}"].Visible = i < _appeals.Count;
        }
    }
}
