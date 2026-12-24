using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// The page of the settlement's own embassies (factions stage Ф3): whom to send to the chosen faction, what
/// for and with what; or, when an embassy is on its way there, where it is and how to get it back.
/// </summary>
public sealed partial class DiplomacyPanel
{
    private const int RosterSlots = 6;
    private static readonly (EmbassyPurpose Purpose, string Key, string Text)[] Goals =
    [
        (EmbassyPurpose.Gift, "dip:goal:gift", "Подарунок"), (EmbassyPurpose.TradeAgreement, "dip:goal:trade", "Торговий договір"),
        (EmbassyPurpose.Alliance, "dip:goal:alliance", "Союз"), (EmbassyPurpose.Peace, "dip:goal:peace", "Мир"),
    ];

    private VBoxContainer _embassy = null!, _form = null!;
    private HBoxContainer _sendRow = null!, _cargoRow = null!;
    private Label _cargo = null!, _plan = null!, _status = null!;
    private EmbassyPurpose _goal;
    private int _amount;
    private bool _armed;
    /// <summary>The best speakers when the page was opened (so the buttons do not jump about), and those chosen.</summary>
    private List<int> _roster = [];
    private readonly HashSet<int> _going = [];

    /// <summary>What the page of embassies says.</summary>
    public string EmbassyText => string.Join("\n", _status.Text, _cargo.Text, _plan.Text);
    /// <summary>Settlers offered for the journey, by button.</summary>
    public IReadOnlyList<int> Roster => _roster;
    public int EmbassyAmount => _amount;

    private Embassy? Current => Selected is { } f
        ? World.Diplomacy.Embassies.FirstOrDefault(e => e.Faction == f.Id && e.Phase != EmbassyPhase.Held) ?? World.Diplomacy.Embassies.FirstOrDefault(e => e.Faction == f.Id)
        : null;

    private void BuildEmbassy(VBoxContainer content)
    {
        _embassy = new VBoxContainer();
        content.AddChild(_embassy);
        _status = AddBody(_embassy, wrap: true);
        _form = new VBoxContainer();
        _embassy.AddChild(_form);
        var goals = AddFlow(_form, lineGap: 4);
        foreach (var (purpose, key, text) in Goals)
            AddButton(goals, key, text, () => { SetGoal(purpose); Refresh(); }).ToggleMode = true;
        _cargoRow = AddRow(_form);
        AddButton(_cargoRow, "dip:gift_prev", "<", () => { StepGift(-1); Refresh(); }, "Інший товар");
        AddButton(_cargoRow, "dip:gift_next", ">", () => { StepGift(1); Refresh(); }, "Інший товар");
        AddButton(_cargoRow, "dip:less", "−", () => { StepAmount(-GiftStep); Refresh(); }, "Менше");
        AddButton(_cargoRow, "dip:more", "+", () => { StepAmount(GiftStep); Refresh(); }, "Більше");
        _cargo = AddBody(_cargoRow, wrap: true);
        _cargo.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var people = AddFlow(_form, lineGap: 4);
        for (var i = 0; i < RosterSlots; i++)
        {
            var slot = i;
            AddButton(people, $"dip:who{slot}", "", () => { ToggleWho(slot); Refresh(); }).ToggleMode = true;
        }
        _plan = AddBody(_form, wrap: true);
    }

    /// <summary>Below the scrolled part, so that the way to send them is always in sight.</summary>
    private void BuildSendRow(VBoxContainer right)
    {
        _sendRow = AddRow(right);
        AddButton(_sendRow, "dip:armed", "", () => { _armed = !_armed; Refresh(); }, "Кожен бере зброю зі складу; вдома її повертають").ToggleMode = true;
        AddButton(_sendRow, "dip:send", "Вирушати", SendEmbassy);
        AddButton(_sendRow, "dip:recall", "Відкликати", () => { if (Current is { } e) Sim.Enqueue(new RecallEmbassyCommand(e.Id)); RequestRefresh(); });
        AddButton(_sendRow, "dip:ransom", "Викупити", () =>
        {
            if (HeldBy(Selected) is { } e) Sim.Enqueue(new RansomEmbassyCommand(e.Id));
            RequestRefresh();
        });
    }

    private Embassy? HeldBy(Faction? f) => World.Diplomacy.Embassies.FirstOrDefault(e => e.Faction == f?.Id && e.Phase == EmbassyPhase.Held);

    /// <summary>A fresh form for the chosen faction: the best speaker goes, with a gift, or for peace in a war.</summary>
    private void ResetEmbassy()
    {
        _armed = false;
        _going.Clear();
        _roster = World.Settlers.Where(EmbassyRules.MayGo).OrderByDescending(s => EmbassyRules.Tact(World, s)).ThenBy(s => s.Id.Value).Take(RosterSlots).Select(s => s.Id.Value).ToList();
        if (_roster.Count > 0) _going.Add(_roster[0]);
        SetGoal(Selected?.Stance == Stance.War ? EmbassyPurpose.Peace : EmbassyPurpose.Gift);
    }

    private void SetGoal(EmbassyPurpose goal)
    {
        _goal = goal;
        _amount = goal == EmbassyPurpose.Gift ? GiftStep : 0;
    }

    private void StepAmount(int delta) =>
        _amount = Math.Clamp(_amount + delta, _goal == EmbassyPurpose.Gift ? GiftStep : 0, World.Defs.Diplomacy.Embassy.MaxCargo);

    private void ToggleWho(int slot)
    {
        if (slot >= _roster.Count) return;
        var id = _roster[slot];
        if (!_going.Remove(id) && _going.Count < World.Defs.Diplomacy.Embassy.MaxPeople) _going.Add(id);
    }

    private List<Settler> Going() => _roster.Where(_going.Contains).Select(id => World.GetSettler(new SettlerId(id))).OfType<Settler>().Where(EmbassyRules.MayGo).ToList();

    /// <summary>What they carry: for a peace, coins with something to spare (the rest comes home), otherwise the gift set.</summary>
    private (string? Resource, int Amount) Cargo(Faction f)
    {
        if (_goal != EmbassyPurpose.Peace) return (GiftResource, _amount);
        var price = EmbassyRules.PeacePrice(World, f, EmbassyRules.Tact(World, Going()));
        var spare = (int)Math.Ceiling(price * 1.2);
        return (World.Defs.Trade.Currency, Math.Max(price, Math.Min(spare, World.StockTotal(World.Defs.Trade.Currency))));
    }

    private void SendEmbassy()
    {
        if (Selected is { } f)
        {
            var (resource, amount) = Cargo(f);
            Sim.Enqueue(new SendEmbassyCommand(f.Id, _goal, Going().Select(s => s.Id.Value).ToList(), resource, amount, _armed));
        }
        RequestRefresh();
    }

    private void RefreshEmbassy(Faction f)
    {
        var w = World;
        var settings = w.Defs.Diplomacy.Embassy;
        var days = Sim.GameSeconds / w.Defs.Calendar.SecondsPerDay;
        var (current, held) = (Current, HeldBy(f));
        // While some are held, others may still go to make peace.
        var form = current is null || current == held;
        var said = w.Diplomacy.Embassies.Where(e => e.Faction == f.Id)
            .Select(e => FactionWords.Embassy(w, e, days) + ": " + string.Join(", ", EmbassyRules.People(w, e).Select(s => s.Name)) + ".").ToList();
        _status.Visible = said.Count > 0;
        _status.Text = string.Join("\n", said);
        _form.Visible = form;
        Buttons["dip:armed"].Visible = Buttons["dip:send"].Visible = form;
        Buttons["dip:recall"].Visible = current?.Phase is EmbassyPhase.Gathering or EmbassyPhase.Going;
        Buttons["dip:ransom"].Visible = held is not null;
        if (held is not null) Buttons["dip:ransom"].Text = $"Викупити ({EmbassyRules.Ransom(w, held)} монет)";
        if (!form) return;

        // The state of affairs may have changed under an open page.
        if ((_goal == EmbassyPurpose.Peace) != (f.Stance == Stance.War)) SetGoal(f.Stance == Stance.War ? EmbassyPurpose.Peace : EmbassyPurpose.Gift);
        foreach (var (purpose, key, _) in Goals)
        {
            Buttons[key].SetPressedNoSignal(purpose == _goal);
            Buttons[key].Disabled = purpose switch
            {
                EmbassyPurpose.Peace => f.Stance != Stance.War,
                EmbassyPurpose.Gift => f.Stance == Stance.War,
                EmbassyPurpose.TradeAgreement => f.Stance == Stance.War || f.TradeAgreement,
                _ => f.Stance == Stance.War || f.Alliance || !f.TradeAgreement,
            };
        }
        for (var i = 0; i < RosterSlots; i++)
        {
            var button = Buttons[$"dip:who{i}"];
            var s = i < _roster.Count ? w.GetSettler(new SettlerId(_roster[i])) : null;
            button.Visible = s is not null && EmbassyRules.MayGo(s);
            if (s is null) continue;
            button.Text = $"{s.Name}: {FactionWords.Speaker(EmbassyRules.Tact(w, s))}";
            button.TooltipText = $"Дар слова {EmbassyRules.Eloquence(w, s) * 100:0}%, настрій {s.Mood * 100:0}%\nЗа всіх говорить найкращий промовець.";
            button.SetPressedNoSignal(_going.Contains(s.Id.Value));
        }

        var people = Going();
        var tact = EmbassyRules.Tact(w, people);
        var (resource, amount) = Cargo(f);
        foreach (var key in new[] { "dip:gift_prev", "dip:gift_next", "dip:less", "dip:more" }) Buttons[key].Visible = _goal != EmbassyPurpose.Peace;
        var gain = amount > 0 && resource is not null && _goal != EmbassyPurpose.Peace ? DiplomacyRules.GiftAttitude(w, f, resource, amount) * EmbassyRules.GiftFactor(w, tact) : 0;
        _cargo.Text = resource is null ? "" : amount == 0 ? "Без дарунка"
            : $"{w.Defs.Resource(resource).Name} {amount} (є {w.StockTotal(resource)})" + (gain > 0 ? $" → {FactionWords.Signed(gain)}" : "");

        var lines = new List<string>();
        if (_goal == EmbassyPurpose.Peace) lines.Add($"За мир просять близько {EmbassyRules.PeacePrice(w, f, tact)} монет; зайве повернеться.");
        else if (_goal != EmbassyPurpose.Gift)
        {
            var treaty = _goal == EmbassyPurpose.TradeAgreement ? Treaty.TradeAgreement : Treaty.Alliance;
            var needed = treaty == Treaty.TradeAgreement ? w.Defs.Diplomacy.TradeAgreementFrom : w.Defs.Diplomacy.AllianceFrom;
            lines.Add((EmbassyRules.Agrees(w, f, treaty, EmbassyRules.TreatyBonus(w, tact) + gain) ? "Мабуть, погодяться" : "Мабуть, відмовлять") +
                      $": треба ставлення {needed:0}, буде близько {f.Attitude + gain:0}, промовець {FactionWords.Signed(EmbassyRules.TreatyBonus(w, tact))}.");
        }
        var away = EmbassyRules.DaysAway(w, f);
        var food = EmbassyRules.Provisions(w, people, away);
        lines.Add($"Дорога: {WorldMapRules.DaysToPlayer(w, f.Capital)} дн. в один бік. Їжа: "
            + (people.Count == 0 ? "—" : food is null ? "бракує!" : string.Join(", ", food.Select(x => $"{w.Defs.Resource(x.Resource).Name} {x.Amount}"))) + ".");
        lines.Add($"Оберіть 1–{settings.MaxPeople} людей. Озброєні ({w.Defs.Resource(settings.Weapon).Name}: є {w.StockTotal(settings.Weapon)}) краще захищені від грабіжників.");
        _plan.Text = string.Join("\n", lines);
        Buttons["dip:armed"].SetPressedNoSignal(_armed);
        Buttons["dip:armed"].Text = _armed ? "Зброя: так" : "Зброя: ні";
        var why = EmbassyRules.Check(w, f, _goal, people, resource, amount, _armed);
        Buttons["dip:send"].Disabled = why != PlacementError.None;
        Buttons["dip:send"].TooltipText = why switch
        {
            PlacementError.None => "Люди підуть до краю карти й далі світом",
            PlacementError.NotEnoughResources => "Бракує вантажу, їжі або зброї",
            _ => $"Оберіть здорових людей; удома має лишитися щонайменше {settings.StayHome}",
        };
    }
}
