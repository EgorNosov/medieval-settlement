using System.Text;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// Neighbours (stage 7), a window of its own since factions stage Ф2: the map of the wider world with
/// the appeals under it, and beside it the list of factions, the chosen one, its memory and what can be done.
/// </summary>
public sealed partial class DiplomacyPanel : SidePanel
{
    private const int AppealSlots = 4;
    /// <summary>By how many units (or coins) the gift grows with one press.</summary>
    private const int GiftStep = 10;

    private WorldMapView _map = null!;
    private HFlowContainer _list = null!;
    private Label _head = null!, _body = null!, _terms = null!, _noAppeals = null!;
    private VBoxContainer _reasons = null!;
    private readonly List<(HBoxContainer Row, Label Text)> _appealRows = [];
    private enum Page { About, Memory, Fame, Embassy, Campaign }
    private Page _page;
    private HFlowContainer _acts = null!;
    private int _factionIndex;
    private int _giftIndex;
    /// <summary>With which of the goods a tribute would be paid (request → number in the list of choices).</summary>
    private readonly Dictionary<int, int> _pay = [];
    /// <summary>The factions the buttons and the map were made for.</summary>
    private string _listed = "";
    /// <summary>Requests and offers shown with answer buttons (slot → item).</summary>
    private readonly List<(int Id, bool IsOffer)> _appeals = [];

    public WorldMapView Map => _map;
    /// <summary>What the window says of the chosen faction, whichever page is open.</summary>
    public string Text => string.Join("\n", _head.Text, _body.Text, _terms.Text);
    /// <summary>The lines of its memory.</summary>
    public string ReasonsText => string.Join("\n", _reasons.GetChildren().OfType<HBoxContainer>().Select(r => string.Join(" ", r.GetChildren().OfType<Label>().Select(l => l.Text))));
    public string AppealsText => string.Join("\n", _appealRows.Where(r => r.Row.Visible).Select(r => r.Text.Text));
    /// <summary>Faction the panel acts on.</summary>
    public Faction? Selected => World.Diplomacy.Factions.ElementAtOrDefault(_factionIndex);
    /// <summary>What the embassy carries to the selected faction.</summary>
    public string? GiftResource => GiftOptions().ElementAtOrDefault(_giftIndex);
    /// <summary>The request or offer behind each answer row (for the automated test).</summary>
    public IReadOnlyList<(int Id, bool IsOffer)> Appeals => _appeals;

    public event Action? CloseRequested;

    protected override string Title => "Дипломатія";
    public override bool Whole => true;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsPreset(LayoutPreset.FullRect);
        var sides = new HBoxContainer();
        sides.AddThemeConstantOverride("separation", 12);
        AddChild(sides);

        var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sides.AddChild(left);
        _map = new WorldMapView(Shell) { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _map.FactionClicked += id => { Select(id); Refresh(); };
        left.AddChild(_map);
        _noAppeals = AddBody(left);
        _noAppeals.Text = "Звернень до вас немає.";
        for (var i = 0; i < AppealSlots; i++)
        {
            var slot = i;
            var row = AddRow(left);
            var text = AddBody(row, wrap: true);
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            AddButton(row, $"dip:pay{slot}", "Інше", () => { if (slot < _appeals.Count) _pay[_appeals[slot].Id] = _pay.GetValueOrDefault(_appeals[slot].Id) + 1; Refresh(); }, "Заплатити іншим товаром");
            AddButton(row, $"dip:yes{slot}", "Так", () => Answer(slot, true));
            AddButton(row, $"dip:no{slot}", "Ні", () => Answer(slot, false));
            _appealRows.Add((row, text));
        }

        var right = new VBoxContainer { CustomMinimumSize = new Vector2(470, 0) };
        sides.AddChild(right);
        var top = AddRow(right);
        var title = AddLabel(top, Title);
        title.AddThemeFontSizeOverride("font_size", 18);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddButton(top, "dip:close", "×", () => CloseRequested?.Invoke(), "Закрити (Esc)");
        _list = AddFlow(right, lineGap: 4);
        _head = AddBody(right, size: 15, wrap: true);
        var pages = AddFlow(right, lineGap: 4);
        AddButton(pages, "dip:about", "Відомості", () => ShowPage(Page.About)).ToggleMode = true;
        AddButton(pages, "dip:memory", "Ставлення", () => ShowPage(Page.Memory), "Чому вони так до вас ставляться").ToggleMode = true;
        AddButton(pages, "dip:fame", "Слава", () => ShowPage(Page.Fame), "Що про вас розповідають на дорогах").ToggleMode = true;
        AddButton(pages, "dip:embassy", "Посольство", () => ShowPage(Page.Embassy)).ToggleMode = true;
        AddButton(pages, "dip:campaign", "Похід", () => ShowPage(Page.Campaign)).ToggleMode = true;

        var scroll = new FitScroll { SizeFlagsVertical = SizeFlags.ExpandFill, Limit = 70 }; // takes what height is left
        right.AddChild(scroll);
        var content = new VBoxContainer();
        _body = AddBody(content, wrap: true);
        _reasons = new VBoxContainer();
        content.AddChild(_reasons);
        _terms = AddBody(content, wrap: true); // scrolls: a small window with large text has no height to spare
        BuildEmbassy(content);
        BuildCampaign(content);
        scroll.Hold(content);

        BuildSendRow(right);
        BuildMarchRow(right);
        _acts = AddFlow(right, lineGap: 4);
        AddButton(_acts, "dip:trade", "Розірвати договір", () => Send(f => new BreakTreatyCommand(f.Id, Treaty.TradeAgreement)));
        AddButton(_acts, "dip:alliance", "Розірвати союз", () => Send(f => new BreakTreatyCommand(f.Id, Treaty.Alliance)));
        AddButton(_acts, "dip:repay", "Повернути борг", () => Send(f => new RepayLoanCommand(f.Id)));
        AddButton(_acts, "dip:unprotect", "Відмовитися від захисту", () => Send(f => new EndProtectionCommand(f.Id)));
        AddButton(_acts, "dip:aid", "Попросити допомоги", () => Send(f => new AskAidCommand(f.Id)));
        AddButton(_acts, "dip:war", "Оголосити війну", () => Send(f => new DeclareWarCommand(f.Id)));
    }

    protected override void Fill(VBoxContainer column) { } // laid out by Build

    public override void LimitHeight(float height) { } // it always takes the whole room

    public override void Bind()
    {
        _factionIndex = _giftIndex = 0;
        _page = Page.About;
        _pay.Clear();
        ResetEmbassy();
        ResetCampaign();
        ListFactions();
    }

    private string Listed() => string.Join(",", World.Diplomacy.Factions.Select(f => f.Id));

    /// <summary>A button for every faction there is; again when one has fallen.</summary>
    private void ListFactions()
    {
        _listed = Listed();
        _map.Bind();
        ClearButtons(_list, "dip:f:");
        foreach (var f in World.Diplomacy.Factions)
        {
            var id = f.Id;
            var button = AddButton(_list, "dip:f:" + id, "", () => { Select(id); Refresh(); });
            button.ToggleMode = true;
            button.Icon = Flag(Units.ParseColour(DiplomacyRules.Def(World, f).Color));
        }
    }

    private static ImageTexture Flag(Color colour)
    {
        var image = Image.CreateEmpty(14, 14, false, Image.Format.Rgba8);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(1, 1, 12, 12), colour);
        return ImageTexture.CreateFromImage(image);
    }

    private void ShowPage(Page page)
    {
        _page = page;
        if (page == Page.Embassy) ResetEmbassy();
        if (page == Page.Campaign) ResetCampaign();
        Refresh();
    }

    /// <summary>Makes a faction the one the panel acts on; false when there is no such faction.</summary>
    public bool Select(string factionId)
    {
        var i = World.Diplomacy.Factions.FindIndex(f => f.Id == factionId);
        if (i < 0) return false;
        if (i == _factionIndex) return true;
        _giftIndex = 0;
        _factionIndex = i;
        ResetEmbassy();
        ResetCampaign();
        return true;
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
        Sim.Enqueue(isOffer ? new AnswerOfferCommand(id, accept) : new AnswerRequestCommand(id, accept, accept ? PayWith(id)?.Resource : null));
        RequestRefresh();
    }

    /// <summary>What a demanded tribute is to be paid with; null when it is no such request.</summary>
    private (string Resource, int Amount)? PayWith(int request) =>
        World.Diplomacy.Requests.FirstOrDefault(r => r.Id == request) is { Kind: RequestKind.Tribute } r && DealRules.TributeChoices(World, r) is var all
            ? all[_pay.GetValueOrDefault(r.Id) % all.Count] : null;

    public override void Refresh()
    {
        var w = World;
        var d = w.Defs.Diplomacy;
        if (_listed != Listed())
        {
            _factionIndex = 0;
            ListFactions();
            ResetEmbassy();
            ResetCampaign();
        }
        _map.Choose(Selected?.Id);
        ShowAppeals();
        if (Selected is not { } f)
        {
            _head.Text = "Сусідніх фракцій немає.";
            foreach (var part in new Control[] { _body, _reasons, _embassy, _sendRow, _campaign, _marchRow, _acts, _terms }) part.Visible = false;
            return;
        }
        foreach (var x in w.Diplomacy.Factions)
        {
            var chip = Buttons["dip:f:" + x.Id];
            chip.Text = $"{x.Capital.Name} {FactionWords.Signed(Math.Round(x.Attitude))}" + (x.Stance == Stance.War ? " · війна" : x.Alliance ? " · союз" : "");
            chip.TooltipText = DiplomacyRules.Name(w, x.Id);
            chip.SetPressedNoSignal(x == f);
        }
        Buttons["dip:about"].SetPressedNoSignal(_page == Page.About);
        Buttons["dip:memory"].SetPressedNoSignal(_page == Page.Memory);
        Buttons["dip:fame"].SetPressedNoSignal(_page == Page.Fame);
        Buttons["dip:embassy"].SetPressedNoSignal(_page == Page.Embassy);
        Buttons["dip:campaign"].SetPressedNoSignal(_page == Page.Campaign);

        var def = DiplomacyRules.Def(w, f);
        _head.Text = $"{def.Name}: {FactionWords.Attitude(f.Attitude)} ({FactionWords.Signed(Math.Round(f.Attitude))}), " +
                     (f.Stance == Stance.War ? $"ВІЙНА з дня {f.StanceSince + 1}" : "мир");
        _body.Visible = _page is Page.About or Page.Fame;
        _reasons.Visible = _page is Page.Memory or Page.Fame;
        _body.Text = _page == Page.Fame ? FactionWords.FameText(w, f) : About(w, f);
        ShowReasons(_page == Page.Fame ? FactionWords.Tales(w, f) : FactionWords.Reasons(w, f));

        _embassy.Visible = _sendRow.Visible = _page == Page.Embassy;
        _campaign.Visible = _marchRow.Visible = _page == Page.Campaign;
        _acts.Visible = _terms.Visible = _page is Page.About or Page.Memory;
        _terms.Text = f.Stance == Stance.War
            ? $"Мир коштує близько {DiplomacyRules.PeaceTribute(w, f)} монет; просити його має посольство."
            : $"Договір — від {d.TradeAgreementFrom - FameRules.TreatyBonus(w, f):0}, союз — від {d.AllianceFrom - FameRules.TreatyBonus(w, f):0}, допомога союзника — від {d.AidMinAttitude:0}. Дарунки й договори — через посольство.";
        Buttons["dip:trade"].Visible = f.TradeAgreement;
        Buttons["dip:alliance"].Visible = f.Alliance;
        RefreshEmbassy(f);
        RefreshCampaign(f);
        Buttons["dip:war"].Disabled = f.Stance == Stance.War;
        Buttons["dip:aid"].Visible = f.Alliance;
        Buttons["dip:unprotect"].Visible = f.Protects;
        var owed = DealRules.Owed(f);
        Buttons["dip:repay"].Visible = f.Loan is not null;
        Buttons["dip:repay"].Text = $"Повернути борг ({owed})";
        Buttons["dip:repay"].Disabled = f.Stance == Stance.War || !DiplomacyRules.HasGoods(w, w.Defs.Trade.Currency, owed);
    }

    private string About(GameWorld w, Faction f)
    {
        var d = w.Defs.Diplomacy;
        var def = DiplomacyRules.Def(w, f);
        var report = FactionLore.Report(w, f);
        var text = new StringBuilder();
        text.AppendLine(def.Description);
        text.AppendLine("Договори: " + (f.Alliance ? "торговий договір, союз" : f.TradeAgreement ? "торговий договір" : "немає"));
        foreach (var deal in FactionWords.Deals(w, f)) text.AppendLine(deal);
        if (w.Diplomacy.Tales.Count > 0) text.AppendLine($"Ваша слава тут: {FactionWords.Fame(FameRules.Of(w, f))} ({FactionWords.Signed(Math.Round(FameRules.Of(w, f)))})");
        text.AppendLine(FactionWords.Source(report));
        text.AppendLine($"Населення {FactionWords.Number(report.People)} · військо {FactionWords.Number(report.Strength)} · скарбниця {FactionWords.Number(report.Wealth)}");
        text.AppendLine("Міста: " + string.Join(", ", f.Towns.Select((t, i) => $"{t.Name}{(t.Capital ? " (столиця)" : "")} {FactionWords.Number(report.Towns[i])}, {WorldMapRules.DaysToPlayer(w, t)} дн. дороги{(t.TributeUntil >= 0 ? $", данина вам до дня {t.TributeUntil + 1}" : "")}")));
        text.AppendLine("Хоче: " + string.Join(", ", def.Wants.Select(r => w.Defs.Resource(r).Name)));
        text.AppendLine("Стосунки: " + string.Join(", ", f.Relations.Select(kv => $"{Names.Faction(w, kv.Key)} {FactionWords.Signed(Math.Round(kv.Value))}")));
        if (f.AtWarWith is { } foe) text.AppendLine($"Воює з: {Names.Faction(w, foe)}");
        var friends = DiplomacyRules.Friends(w, f, null).Select(x => Names.Faction(w, x.Id)).ToList();
        if (friends.Count > 0) text.AppendLine("Стоїть за нею: " + string.Join(", ", friends));
        // Whom it would gladly fight, but does not dare: the other side is too strong with its friends.
        var feared = w.Diplomacy.Factions.Where(o => o != f && f.AtWarWith is null && def.Aggression > 0 && f.Relations.GetValueOrDefault(o.Id) <= d.WarBelow
                && !DiplomacyRules.DaresToAttack(w, f, o))
            .Select(o => string.Join(" + ", DiplomacyRules.Friends(w, o, f).Select(x => x.Id).Prepend(o.Id).Select(id => Names.Faction(w, id)))).ToList();
        if (feared.Count > 0) text.AppendLine("Не наважується напасти на: " + string.Join(", ", feared));
        if (f.Stance == Stance.Peace && f.Attitude <= d.WarBelow && def.Aggression > 0 && !DiplomacyRules.DaresToAttack(w, f, null))
            text.AppendLine("Ненавидить вас, але боїться вашої сили.");
        foreach (var j in w.Diplomacy.Journeys.Where(j => j.Faction == f.Id)) text.AppendLine("У дорозі: " + FactionWords.March(w, j, Sim.GameSeconds / w.Defs.Calendar.SecondsPerDay));
        foreach (var e in w.Diplomacy.Embassies.Where(e => e.Faction == f.Id)) text.AppendLine(FactionWords.Embassy(w, e, Sim.GameSeconds / w.Defs.Calendar.SecondsPerDay));
        foreach (var p in w.Diplomacy.Parties.Where(p => p.Faction == f.Id))
            text.AppendLine($"Біля вас: {Units.PartyCaption(w, p).Split(" · ")[0].ToLowerInvariant()} ({p.Members.Count}) — {Units.PartyGoal(w, p)}");
        return text.Tidy();
    }

    /// <summary>A line and its number, green for what speaks for the player and red for what speaks against.</summary>
    private void ShowReasons(List<AttitudeReason> reasons)
    {
        while (_reasons.GetChildCount() > reasons.Count)
        {
            var last = _reasons.GetChild(_reasons.GetChildCount() - 1);
            _reasons.RemoveChild(last);
            last.QueueFree();
        }
        for (var i = 0; i < reasons.Count; i++)
        {
            if (i >= _reasons.GetChildCount())
            {
                var fresh = AddRow(_reasons);
                AddBody(fresh, wrap: true).SizeFlagsHorizontal = SizeFlags.ExpandFill;
                AddBody(fresh).CustomMinimumSize = new Vector2(44, 0);
            }
            var row = _reasons.GetChild(i);
            var (text, number) = (row.GetChild<Label>(0), row.GetChild<Label>(1));
            text.Text = reasons[i].Text;
            number.Text = FactionWords.Signed(reasons[i].Now);
            number.AddThemeColorOverride("font_color", number.Text == "0" ? Shell.Art.Faint : reasons[i].Now > 0 ? Shell.Art.Good : Shell.Art.Bad);
        }
    }

    /// <summary>All factions' requests and offers, oldest first.</summary>
    private void ShowAppeals()
    {
        var w = World;
        _appeals.Clear();
        var lines = new List<string>();
        foreach (var r in w.Diplomacy.Requests.OrderBy(r => r.Id))
        {
            if (_appeals.Count >= AppealSlots) break;
            _appeals.Add((r.Id, false));
            lines.Add($"{Names.Faction(w, r.Faction)} " + (PayWith(r.Id) is var (goods, amount) ? $"вимагає данину: {w.Defs.Resource(goods).Name} {amount} (є {w.StockTotal(goods)}), до дня {r.Until + 1}"
                : r.Kind == RequestKind.Song ? $"— звідти кобзар: просить вечері й заспіває про вашу добру справу, до дня {r.Until + 1}"
                : r.Kind == RequestKind.Refugees ? $"просить прийняти біженців: {r.Amount} (їжі в запасі на {w.StockValueFor(w.Defs.NeedSettings.FoodNeed) / Math.Max(1, w.SettlerCount) / w.Defs.Needs[w.Defs.NeedIndex(w.Defs.NeedSettings.FoodNeed)].DecayPerDay:0} дн.), до дня {r.Until + 1}"
                : r.Kind == RequestKind.Goods
                ? $"просить {w.Defs.Resource(r.Resource!).Name} {r.Amount} (є {w.StockTotal(r.Resource!)}), до дня {r.Until + 1}"
                : $"просить підтримки проти «{Names.Faction(w, r.Against ?? "")}», до дня {r.Until + 1}"));
        }
        foreach (var o in w.Diplomacy.Offers.OrderBy(o => o.Id))
        {
            if (_appeals.Count >= AppealSlots) break;
            _appeals.Add((o.Id, true));
            lines.Add($"{Names.Faction(w, o.Faction)} пропонує " + o.Kind switch
            {
                OfferKind.Peace => o.Tribute > 0 ? $"мир за {o.Tribute} монет" : "мир",
                OfferKind.TradeAgreement => "торговий договір",
                _ => "союз",
            } + $", до дня {o.Until + 1}");
        }
        _noAppeals.Visible = lines.Count == 0;
        for (var i = 0; i < AppealSlots; i++)
        {
            _appealRows[i].Row.Visible = i < lines.Count;
            if (i < lines.Count) _appealRows[i].Text.Text = lines[i];
            Buttons[$"dip:pay{i}"].Visible = i < _appeals.Count && !_appeals[i].IsOffer && w.Diplomacy.Requests.FirstOrDefault(r => r.Id == _appeals[i].Id) is { Kind: RequestKind.Tribute } asked && DealRules.TributeChoices(w, asked).Count > 1;
        }
    }
}
