using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// The panel of what is selected: a building, a ruin, a settler, a party or an enemy, with the
/// actions that apply to it. The words are in <see cref="BuildingText"/> and <see cref="PersonText"/>.
/// </summary>
public sealed partial class SelectionPanel : HudPanel
{
    private const int StockLimitStep = 10;
    /// <summary>Width of the panel's text, pixels.</summary>
    public const float TextWidth = 420;
    /// <summary>Who is inside the selected building (stage R11a): a button per person, up to this many.</summary>
    private const int InsideSlots = 10;

    private Label _title = null!;
    private InfoView _view = null!;
    private VBoxContainer _body = null!;
    private FitScroll _words = null!;
    private Control _labour = null!;
    private Label _priority = null!, _workers = null!, _limit = null!;
    private HBoxContainer _ruinButtons = null!;
    private HBoxContainer _repairButtons = null!;
    private HBoxContainer _conditionButtons = null!;
    private HBoxContainer _trainButtons = null!;
    private HBoxContainer _soldierButtons = null!;
    private HBoxContainer _roomNav = null!;
    private Label _roomNavLabel = null!;
    private VBoxContainer _insideBox = null!;
    private Label _insideTitle = null!;
    private readonly List<SettlerId> _inside = [];

    // Rows shown by the last refresh: decided first, applied once at the end, so a row is never
    // hidden and shown again within a refresh (hiding a button drops a click being made on it).
    private bool _showRuinRow, _showRepairRow, _showConditionRow;

    /// <summary>The player wants to see the squad of the selected soldier.</summary>
    public event Action<int>? SquadRequested;

    public Label TitleLabel => _title;
    public PanelInfo? Info => _view.Info;
    public float WordsHeight => _view.GetCombinedMinimumSize().Y;

    /// <summary>Something that exists is selected. The HUD decides whether there is room to show it.</summary>
    public bool HasTarget { get; private set; }

    /// <summary>The player wants to keep the selected building or settler on the screen, or no longer.</summary>
    public event Action<BuildingId?, SettlerId?>? PinRequested;

    protected override void Build()
    {
        Name = "InfoPanel";
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        OffsetLeft = OffsetRight = -10;
        GrowHorizontal = GrowDirection.Begin;
        var info = new VBoxContainer();
        AddChild(info);
        var top = AddRow(info);
        _title = AddBody(top, size: 18);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddButton(top, "pin", "Закріпити", () => PinRequested?.Invoke(Tools.Selected, Tools.SelectedSettler), "Лишити цю панель, щоб порівняти з іншою");
        AddButton(top, "info:close", "×", () => Tools.ClearSelected(), "Закрити");
        // A fixed width with wrapped lines: the panel does not jump sideways (and move its
        // buttons) when a longer line appears.
        _view = new InfoView(Shell, TextWidth, named: true);
        // The words scroll alone, so the buttons under them stay in sight; when even the buttons do
        // not fit (a small window, a large interface) all of it scrolls.
        Scroll = new FitScroll();
        info.AddChild(Scroll);
        info = _body = new VBoxContainer();
        _words = new FitScroll();
        info.AddChild(_words);
        _words.Hold(_view);
        var labour = new GridContainer { Columns = 4, Name = "Labour" };
        labour.AddThemeConstantOverride("h_separation", 6);
        info.AddChild(labour);
        _labour = labour;
        _priority = Stepper(labour, "Пріоритет", "prio_down", "prio_up", d => (id, s) => new SetBuildingPriorityCommand(id, s.Priority + d));
        _workers = Stepper(labour, "Працівники", "workers_down", "workers_up", d => (id, s) => new SetWorkerLimitCommand(id, s.WorkerLimit + d));
        _limit = Stepper(labour, "Ліміт запасу", "limit_down", "limit_up", d => (id, s) =>
            new SetStockLimitCommand(id, Math.Max(0, (s.StockLimit ?? (d < 0 ? StockLimitStep : 0)) + d * StockLimitStep)));
        var actionRow = AddRow(info);
        AddButton(actionRow, "pause_building", "Пауза", () => Labour((id, s) => new SetBuildingPausedCommand(id, !s.Paused)));
        AddButton(actionRow, "move", "Перемістити", () => Tools.BeginMovingSelected());
        AddButton(actionRow, "demolish_selected", "Знести", () => Tools.DemolishSelected());
        AddButton(actionRow, "upgrade", "Покращити", () =>
        {
            if (Tools.Selected is { } id) { Sim.Enqueue(new UpgradeBuildingCommand(id)); RequestRefresh(); }
        });
        // A farm may reckon by itself how much food to sow.
        var auto = AddButton(actionRow, "limit_auto", "Сіяти за потребою", () => Labour((id, s) => new SetStockLimitCommand(id, s.StockLimit, Auto: !s.AutoLimit)),
            "Ферма сама рахує, скільки їжі посіяти до нового врожаю");
        auto.ToggleMode = true;
        var plant = AddButton(actionRow, "replant", "Садити ліс", () => Labour((id, s) => new SetReplantCommand(id, !s.Replant)),
            "Де зрубано останнє дерево, лісоруб садить нові: за пів року там знову ліс");
        plant.ToggleMode = true;
        Buttons["replant"].Visible = false;
        AddButton(actionRow, "crop_next", "Інша культура", NextCrop);
        var rest = AddButton(actionRow, "field_rest", "Під пар", () =>
        {
            if (Tools.Selected is { } id && World.GetState(id)?.Field is { } field) { Sim.Enqueue(new SetFieldRestCommand(id, !field.Resting)); RequestRefresh(); }
        }, "Поле не засівають: земля відпочиває вдвічі швидше");
        rest.ToggleMode = true;
        rest.Visible = false;
        // Ruins (stage R9d): clear (builders, part of the cost back) or restore the same building.
        _ruinButtons = AddRow(info, "RuinButtons");
        AddButton(_ruinButtons, "ruin_clear", "Розчистити", () =>
        {
            if (Tools.Selected is { } id && World.GetRuin(id) is { } r) { Sim.Enqueue(new ClearRuinCommand(id, r.Clearing is null)); RequestRefresh(); }
        });
        AddButton(_ruinButtons, "ruin_restore", "Відновити", () =>
        {
            if (Tools.Selected is { } id) { Sim.Enqueue(new RestoreRuinCommand(id)); RequestRefresh(); }
        });
        // Repair priority (stage R9e): off, normal, high, urgent; the chosen one is pressed.
        _repairButtons = AddRow(info, "RepairButtons");
        AddLabel(_repairButtons, "Ремонт:", 0);
        foreach (var priority in Enum.GetValues<RepairPriority>())
        {
            var p = priority;
            var label = p switch { RepairPriority.Off => "Ні", RepairPriority.Normal => "Звич.", RepairPriority.High => "Висок.", _ => "Термін." };
            var key = "repair:" + p.ToString().ToLowerInvariant();
            AddButton(_repairButtons, key, label, () =>
            {
                if (Tools.Selected is { } id) { Sim.Enqueue(new SetRepairPriorityCommand(id, p)); RequestRefresh(); }
            });
            var button = Buttons[key];
            button.ToggleMode = true;
            button.TooltipText = "Пріоритет ремонту: " + Units.Describe(p);
        }
        // Creative condition tool (stage R9e): age, damage, soot or renew the selected building.
        _conditionButtons = AddRow(info, "ConditionButtons");
        AddButton(_conditionButtons, "cr:age", "Постарити", () => Condition(ConditionTool.Age));
        AddButton(_conditionButtons, "cr:damage", "Пошкодити", () => Condition(ConditionTool.Damage));
        AddButton(_conditionButtons, "cr:soot", "Закоптити", () => Condition(ConditionTool.Soot));
        AddButton(_conditionButtons, "cr:renew", "Як нова", () => Condition(ConditionTool.Renew));
        _trainButtons = AddRow(info, "TrainButtons");
        _soldierButtons = AddRow(info);
        AddButton(_soldierButtons, "disband", "Розпустити", () =>
        {
            if (Tools.SelectedSettler is { } sid) { Sim.Enqueue(new DisbandSoldierCommand(sid)); RequestRefresh(); }
        });
        AddButton(_soldierButtons, "show_squad", "Загін", RequestSquad);
        // Rooms of one kind in turn (stage R11e).
        _roomNav = new HBoxContainer { Name = "RoomNav", Visible = false };
        info.AddChild(_roomNav);
        AddButton(_roomNav, "room:prev", "<", () => { Tools.SelectNextRoom(-1); RequestRefresh(); });
        _roomNavLabel = AddLabel(_roomNav, "", 0);
        AddButton(_roomNav, "room:next", ">", () => { Tools.SelectNextRoom(1); RequestRefresh(); });
        Buttons["room:prev"].TooltipText = "Попередня будівля цього типу";
        Buttons["room:next"].TooltipText = "Наступна будівля цього типу";
        // Last in the panel: the list changes often and must not move the other buttons.
        _insideBox = new VBoxContainer { Name = "Inside", Visible = false };
        info.AddChild(_insideBox);
        _insideTitle = AddLabel(_insideBox, "", 0);
        _insideTitle.AddThemeFontSizeOverride("font_size", 14);
        var insideFlow = new HFlowContainer();
        _insideBox.AddChild(insideFlow);
        for (var i = 0; i < InsideSlots; i++)
        {
            var slot = i;
            AddButton(insideFlow, $"inside:{i}", "", () =>
            {
                if (slot >= _inside.Count || World.GetSettler(_inside[slot]) is null) return;
                Tools.SelectSettler(_inside[slot]);
                RequestRefresh();
            });
        }
        Scroll.Hold(_body);
    }

    /// <summary>Least height the words are left with before the buttons scroll too.</summary>
    private const float LeastWords = 100;

    public override void LimitHeight(float height)
    {
        var frame = GetCombinedMinimumSize().Y - Scroll!.CustomMinimumSize.Y;
        var buttons = _body.GetCombinedMinimumSize().Y - _words.CustomMinimumSize.Y;
        _words.Limit = Math.Max(LeastWords, height - frame - buttons);
        Scroll.Limit = Math.Max(60, height - frame);
    }

    /// <summary>"Words − value +"; returns the label of the value.</summary>
    private Label Stepper(Container grid, string words, string down, string up, Func<int, Func<BuildingId, BuildingState, IGameCommand>> change)
    {
        AddBody(grid, size: 14).Text = words;
        AddButton(grid, down, "−", () => Labour(change(-1)));
        var value = AddLabel(grid, "", 90);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        value.AddThemeFontSizeOverride("font_size", 14);
        AddButton(grid, up, "+", () => Labour(change(1)));
        return value;
    }

    public override void Bind()
    {
        ClearButtons(_trainButtons, "train:");
        foreach (var unit in Defs.Units)
        {
            var id = unit.Id;
            AddButton(_trainButtons, "train:" + id, unit.Name, () =>
            {
                if (Tools.Selected is { } b) { Sim.Enqueue(new TrainSoldierCommand(b, id)); RequestRefresh(); }
            });
        }
    }

    private void RequestSquad()
    {
        if (Tools.SelectedSettler is { } sid && World.GetSettler(sid)?.Soldier is { } soldier) SquadRequested?.Invoke(soldier.Squad);
    }

    /// <summary>Sends a labour command for the selected building.</summary>
    private void Labour(Func<BuildingId, BuildingState, IGameCommand> make)
    {
        if (Tools.Selected is { } id && World.GetState(id) is { } state)
        {
            Sim.Enqueue(make(id, state));
            RequestRefresh(); // show the result as soon as the command is applied
        }
    }

    private void Condition(ConditionTool tool)
    {
        if (Tools.Selected is not { } id) return;
        Sim.Enqueue(new ChangeConditionCommand(id, tool));
        RequestRefresh();
    }

    private void NextCrop()
    {
        if (Tools.Selected is not { } id || World.GetState(id)?.Field is not { } field) return;
        var crops = Defs.Crops;
        var i = crops.ToList().FindIndex(c => c.Id == field.Crop);
        Sim.Enqueue(new SetFieldCropCommand(id, crops[(i + 1) % crops.Count].Id));
        RequestRefresh();
    }

    public override void Refresh()
    {
        _showRuinRow = _showRepairRow = _showConditionRow = false;
        RefreshSelected();
        _ruinButtons.Visible = _showRuinRow;
        _repairButtons.Visible = _showRepairRow;
        _conditionButtons.Visible = _showConditionRow;
        RefreshInside();
        var rooms = Tools.RoomsLikeSelected();
        _roomNav.Visible = rooms.Count > 1;
        if (Tools.Selected is { } room && _roomNav.Visible)
            _roomNavLabel.Text = $"{rooms.ToList().IndexOf(room) + 1} з {rooms.Count}";
    }

    private void RefreshInside()
    {
        var w = World;
        _inside.Clear();
        if (Tools.Selected is { } id && w.GetBuilding(id) is not null) _inside.AddRange(Tools.PeopleInside(id));
        _insideTitle.Text = $"Усередині: {_inside.Count}" + (_inside.Count > InsideSlots ? $" (показано {InsideSlots})" : "");
        for (var i = 0; i < InsideSlots; i++)
        {
            var button = Buttons[$"inside:{i}"];
            var person = i < _inside.Count ? w.GetSettler(_inside[i]) : null;
            if (person is not null)
            {
                button.Text = person.Name;
                button.TooltipText = $"{person.Name}: {Units.Describe(person.Activity)}";
            }
            button.Visible = person is not null;
        }
        _insideBox.Visible = _inside.Count > 0;
    }

    /// <summary>What there is to say about a building or a ruin; null when it is gone.</summary>
    public static PanelInfo? InfoOf(GameWorld w, BuildingId id) =>
        w.GetRuin(id) is { } ruin ? BuildingText.OfRuin(w, ruin)
        : w.GetBuilding(id) is { } b && w.GetState(id) is { } state ? BuildingText.OfBuilding(w, b, state) : null;

    private void RefreshSelected()
    {
        var w = World;
        HasTarget = true;
        Buttons["pin"].Visible = Tools.Selected is not null || Tools.SelectedSettler is not null;
        if (Tools.SelectedSettler is { } sid && w.GetSettler(sid) is { } s)
            ShowTextOnly(PersonText.OfSettler(w, s, Tools.InsideOf(sid)), soldier: s.IsSoldier);
        else if (Tools.SelectedParty is { } pid && w.Diplomacy.Parties.FirstOrDefault(p => p.Id == pid) is { } party)
            ShowTextOnly(PersonText.OfParty(w, party));
        else if (Tools.SelectedEnemy is { } eid && w.GetEnemy(eid) is { } enemy)
            ShowTextOnly(PersonText.OfEnemy(w, enemy));
        else if (Tools.Selected is { } ruinId && w.GetRuin(ruinId) is { } ruin)
        {
            ShowTextOnly(InfoOf(w, ruinId)!);
            _showRuinRow = true;
            Buttons["ruin_clear"].Text = ruin.Clearing is null ? "Розчистити" : "Не розчищати";
        }
        else if (Tools.Selected is { } id && w.GetBuilding(id) is { } b && w.GetState(id) is { } state)
            ShowBuilding(b, state);
        else HasTarget = false;
    }

    private void Show(PanelInfo info)
    {
        _title.Text = info.Title;
        _view.Show(info);
    }

    /// <summary>A selection without the actions of buildings; <paramref name="soldier"/> shows those of a soldier.</summary>
    private void ShowTextOnly(PanelInfo info, bool soldier = false)
    {
        Show(info);
        ShowButtons(move: false, demolish: false, labour: false);
        Buttons["upgrade"].Visible = false;
        Buttons["crop_next"].Visible = false;
        Buttons["field_rest"].Visible = false;
        Buttons["limit_auto"].Visible = false;
        Buttons["replant"].Visible = false;
        _trainButtons.Visible = false;
        _soldierButtons.Visible = soldier;
    }

    private void ShowBuilding(Building b, BuildingState state)
    {
        var w = World;
        var defs = w.Defs;
        var id = b.Id;
        var def = defs.Building(b.DefId);
        Show(InfoOf(w, id)!);
        _priority.Text = $"{state.Priority}/{BuildingState.MaxPriority}";
        _workers.Text = $"{state.Workers.Count}/{state.WorkerLimit} (місць {w.WorkersOf(id)})";
        _limit.Text = state.AutoLimit ? "авто" : state.StockLimit is { } most ? most.ToString() : "немає";
        _soldierButtons.Visible = false;
        ShowButtons(move: state.Site is not null, demolish: true, labour: state.Site is null && w.WorkersOf(id) > 0);
        Buttons["limit_auto"].Visible = def.AutoLimit && state.Site is null;
        Buttons["limit_auto"].ButtonPressed = state.AutoLimit;
        Buttons["limit_auto"].Text = def.Farming is not null ? "Сіяти за потребою" : "Робити за потребою";
        Buttons["limit_auto"].TooltipText = def.Farming is not null ? "Ферма сама рахує, скільки їжі посіяти до нового врожаю" : "Тримає запас на кілька днів, щоб їжа не псувалася";
        Buttons["replant"].Visible = state.Site is null && def.Harvest is { } cut && defs.WorldGen.Deposits.Any(x => x.Resource == cut.Resource && x.RegrowDays > 0);
        Buttons["replant"].SetPressedNoSignal(state.Replant);
        var upgrade = w.CheckUpgrade(id);
        Buttons["upgrade"].Visible = upgrade is UpgradeError.None or UpgradeError.Locked;
        Buttons["upgrade"].Disabled = upgrade != UpgradeError.None;
        Buttons["upgrade"].Text = $"Покращити до рів. {state.Level + 1}";
        Buttons["crop_next"].Visible = state.Field is not null && defs.Crops.Count > 1;
        Buttons["field_rest"].Visible = state.Field is not null;
        Buttons["field_rest"].SetPressedNoSignal(state.Field?.Resting ?? false);
        Buttons["pause_building"].Text = state.Paused ? "Відновити" : "Пауза";
        _trainButtons.Visible = def.Barracks is not null && state.Site is null;
        var ages = state.Site is null && (defs.WearDaysOf(def) > 0 || def.Hp > 0);
        _showRepairRow = ages;
        foreach (var p in Enum.GetValues<RepairPriority>())
            Buttons["repair:" + p.ToString().ToLowerInvariant()].SetPressedNoSignal(state.RepairPriority == p);
        _showConditionRow = ages && w.Creative.Enabled;
        if (def.Barracks is { } barracksDef)
            foreach (var unit in defs.Units)
            {
                var button = Buttons["train:" + unit.Id];
                button.Visible = barracksDef.Units.Contains(unit.Id);
                var locked = !w.Research.IsDone(unit.RequiresTech);
                button.Disabled = locked;
                var equipment = unit.Equipment.Count == 0 ? "без спорядження" : string.Join(", ", unit.Equipment.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value}"));
                button.TooltipText = locked ? $"Потрібна технологія: {defs.Tech(unit.RequiresTech!).Name}" : $"Навчити: {equipment}";
            }
    }

    private void ShowButtons(bool move, bool demolish, bool labour)
    {
        Buttons["move"].Visible = move; // only unfinished sites can be moved
        Buttons["demolish_selected"].Visible = demolish;
        Buttons["pause_building"].Visible = labour;
        _labour.Visible = labour;
    }
}
