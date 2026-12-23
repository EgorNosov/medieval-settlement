using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Presentation.Weather;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>
/// Placeholder interface built in code: top bar (date, speed, settlement summary, alerts, stock),
/// build bar with category tabs, selected-object panel, side panels (statistics, research, trade,
/// army, event log), a debug panel (F9) and a status line.
/// Reads state; acts via ToolController, the clock or simulation commands.
/// </summary>
public partial class Hud : CanvasLayer
{
    private const int StockLimitStep = 10;
    private const int TradeAmountStep = 10;

    private GameSimulation _sim = null!;
    private ToolController _tools = null!;

    private Label _time = null!;
    private Label _speed = null!;
    private Label _summary = null!;
    private Label _seed = null!;
    private Label _mode = null!;
    private Label _status = null!;
    private PanelContainer _infoPanel = null!;
    /// <summary>Width of the selection panel's text, pixels.</summary>
    private const float InfoWidth = 420;
    private PanelContainer _confirmPanel = null!;
    private Label _confirmText = null!;
    private (int Squad, int Party)? _pendingAttack;
    private Label _infoTitle = null!;
    private HBoxContainer _roomNav = null!;
    private Label _roomNavLabel = null!;
    private Label _infoBody = null!;
    private HBoxContainer _labourButtons = null!;
    private HBoxContainer _categoryTabs = null!;
    private HBoxContainer _buildButtons = null!;
    private Label _resources = null!;
    private PanelContainer _statsPanel = null!;
    private Label _statsBody = null!;
    private PanelContainer _researchPanel = null!;
    private Label _researchBody = null!;
    private VBoxContainer _techButtons = null!;
    private PanelContainer _tradePanel = null!;
    private Label _tradeBody = null!;
    private int _tradeIndex;
    private Label _alert = null!;
    private PanelContainer _militaryPanel = null!;
    private Label _militaryBody = null!;
    private PanelContainer _logPanel = null!;
    private PanelContainer _combosPanel = null!;
    /// <summary>The panels on the left: one is open at a time.</summary>
    private readonly List<PanelContainer> _sidePanels = [];
    private PanelContainer _weatherPanel = null!;
    private Label _weatherNow = null!;
    private Label _weatherEffects = null!;
    private WindArrow _windArrow = null!;
    private WindArrow _weatherArrow = null!;
    private Label _combosBody = null!;
    private Label _logBody = null!;
    private PanelContainer _debugPanel = null!;
    private VBoxContainer _debugButtons = null!;
    private HBoxContainer _trainButtons = null!;
    private HBoxContainer _ruinButtons = null!;
    // Who is inside the selected building (stage R11a): a button per person, up to InsideSlots.
    private const int InsideSlots = 10;
    private VBoxContainer _insideBox = null!;
    private Label _insideTitle = null!;
    private readonly List<SettlerId> _inside = [];
    private HBoxContainer _repairButtons = null!;
    private HBoxContainer _conditionButtons = null!;
    private HBoxContainer _soldierButtons = null!;
    private int _squadIndex;
    private readonly List<IDisposable> _subscriptions = [];
    private string? _category;
    private double _statusTimeLeft;
    private double _infoRefresh;

    public event Action? NewMapRequested;
    public event Action? MenuRequested;

    private PanelContainer _creativePanel = null!;
    private Label _creativeBody = null!;
    private int _creativeResource;

    private PanelContainer _diplomacyPanel = null!;
    private Label _diplomacyBody = null!;
    private Label _appealsBody = null!;
    private int _factionIndex;
    private int _giftIndex;
    /// <summary>Requests and offers shown with answer buttons (slot → item).</summary>
    private readonly List<(int Id, bool IsOffer)> _appeals = [];
    private const int AppealSlots = 4;
    /// <summary>Units (or coins) sent by one press of the gift button.</summary>
    private const int GiftStep = 10;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();

    public Label StatusLabel => _status;
    public Label ResourcesLabel => _resources;
    public Label SummaryLabel => _summary;
    public Label TimeLabel => _time;
    public Label InfoBody => _infoBody;
    public Label InfoTitle => _infoTitle;
    public PanelContainer InfoPanel => _infoPanel;
    public PanelContainer StatsPanel => _statsPanel;
    public Label StatsBody => _statsBody;
    public PanelContainer ResearchPanel => _researchPanel;
    public Label ResearchBody => _researchBody;
    public PanelContainer TradePanel => _tradePanel;
    public Label TradeBody => _tradeBody;
    public Label AlertLabel => _alert;
    public PanelContainer MilitaryPanel => _militaryPanel;
    public Label MilitaryBody => _militaryBody;
    public PanelContainer LogPanel => _logPanel;
    public PanelContainer CombosPanel => _combosPanel;
    public PanelContainer WeatherPanel => _weatherPanel;
    public string WeatherText => _weatherNow.Text + "\n" + _weatherEffects.Text;
    public WindArrow WindArrow => _windArrow;
    /// <summary>Text of the combinations overview (for the automated test).</summary>
    public string CombosText => _combosBody.Text;
    /// <summary>Text of the selected object panel (for the automated test).</summary>
    public string InfoText => _infoBody.Text;
    public Label LogBody => _logBody;
    public PanelContainer DebugPanel => _debugPanel;
    public PanelContainer CreativePanel => _creativePanel;
    /// <summary>"Attack a peaceful party?" — a declaration of war waits for the player's yes.</summary>
    public PanelContainer ConfirmPanel => _confirmPanel;
    public Label ConfirmText => _confirmText;
    public Label CreativeBody => _creativeBody;
    public PanelContainer DiplomacyPanel => _diplomacyPanel;
    public Label DiplomacyBody => _diplomacyBody;
    public Label AppealsBody => _appealsBody;
    /// <summary>Faction the diplomacy panel acts on.</summary>
    public Faction? SelectedFaction => _sim.World.Diplomacy.Factions.ElementAtOrDefault(_factionIndex);
    /// <summary>What the gift button sends to the selected faction.</summary>
    public string? GiftResource => GiftOptions().ElementAtOrDefault(_giftIndex);
    /// <summary>The request or offer behind each answer row (for the automated test).</summary>
    public IReadOnlyList<(int Id, bool IsOffer)> Appeals => _appeals;
    /// <summary>Resource the creative panel adds or removes.</summary>
    public string CreativeResource => _sim.World.Defs.Resources[_creativeResource].Id;
    /// <summary>Squad the army panel's order buttons act on.</summary>
    public Squad? SelectedSquad => _sim.World.Squads.Values.ElementAtOrDefault(_squadIndex);
    /// <summary>Resource the trade panel's order buttons act on.</summary>
    public string? TradeResource => TradeGoods().ElementAtOrDefault(_tradeIndex)?.Id;
    /// <summary>Category whose building buttons are shown.</summary>
    public string? OpenCategory => _category;

    public override void _Ready()
    {
        Layer = 2; // over the rain and snow (WeatherView, layer 1)
        // ----- Top bar: controls and summary, then the stock line -----
        var top = new PanelContainer { Name = "TopBar" };
        top.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        AddChild(top);
        var topCol = new VBoxContainer();
        topCol.AddThemeConstantOverride("separation", 0);
        top.AddChild(topCol);
        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 6);
        topCol.AddChild(topRow);

        _time = AddLabel(topRow, "", 295);
        _speed = AddLabel(topRow, "", 100);
        AddButton(topRow, "pause", "Пауза", () => _sim.Clock.TogglePause());
        AddButton(topRow, "speed1", "×1", () => SetSpeed(1));
        AddButton(topRow, "speed2", "×2", () => SetSpeed(2));
        AddButton(topRow, "speed3", "×3", () => SetSpeed(3));
        topRow.AddChild(new VSeparator());
        _summary = AddLabel(topRow, "", 0);
        _summary.Name = "Summary";
        topRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        AddButton(topRow, "research", "Дослідження", () => TogglePanel(_researchPanel));
        AddButton(topRow, "trade", "Торгівля", () => TogglePanel(_tradePanel));
        AddButton(topRow, "military", "Військо", () => TogglePanel(_militaryPanel));
        AddButton(topRow, "diplomacy", "Дипломатія", () => TogglePanel(_diplomacyPanel));
        AddButton(topRow, "log", "Журнал", () => TogglePanel(_logPanel));
        AddButton(topRow, "stats", "Статистика", ToggleStats);

        _resources = AddLabel(topCol, "", 0);
        _resources.Name = "Resources";
        _resources.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _resources.AddThemeFontSizeOverride("font_size", 13);

        // Third line: threat warnings on the left, map seed and "new map" on the right.
        var alertRow = new HBoxContainer();
        alertRow.AddThemeConstantOverride("separation", 12);
        topCol.AddChild(alertRow);
        _alert = AddLabel(alertRow, "", 0);
        _alert.Name = "Alert";
        _alert.AddThemeColorOverride("font_color", new Color(1f, 0.4f, 0.3f));
        _alert.AddThemeFontSizeOverride("font_size", 14);
        alertRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        _seed = AddLabel(alertRow, "", 0);
        _seed.AddThemeFontSizeOverride("font_size", 13);
        _windArrow = new WindArrow(22) { Name = "WindArrow", TooltipText = "Куди дме вітер" };
        alertRow.AddChild(_windArrow);
        AddButton(alertRow, "weather", "Погода", () => TogglePanel(_weatherPanel));
        Buttons["weather"].TooltipText = "Погода, вітер і їхній вплив";
        AddButton(alertRow, "combos", "Комбінації", () => TogglePanel(_combosPanel));
        AddButton(alertRow, "creative", "Творчість", () => TogglePanel(_creativePanel));
        AddButton(alertRow, "newmap", "Нова карта", () => NewMapRequested?.Invoke());
        AddButton(alertRow, "menu", "Меню", () => MenuRequested?.Invoke());

        // ----- Bottom bar: category tabs + tools, then buildings of the open category -----
        var bottom = new PanelContainer { Name = "BuildBar" };
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bottom.GrowVertical = Control.GrowDirection.Begin;
        AddChild(bottom);
        var bottomCol = new VBoxContainer();
        bottom.AddChild(bottomCol);
        _categoryTabs = new HBoxContainer();
        _categoryTabs.AddThemeConstantOverride("separation", 6);
        bottomCol.AddChild(_categoryTabs);
        _buildButtons = new HBoxContainer();
        _buildButtons.AddThemeConstantOverride("separation", 6);
        bottomCol.AddChild(_buildButtons);
        _mode = AddLabel(bottomCol, "", 0);
        _mode.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));

        // ----- Status line (above the build bar) -----
        _status = new Label { Name = "Status", HorizontalAlignment = HorizontalAlignment.Center };
        _status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        _status.OffsetTop = -140;
        _status.OffsetBottom = -110;
        _status.GrowHorizontal = Control.GrowDirection.Both;
        _status.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
        _status.AddThemeColorOverride("font_outline_color", Colors.Black);
        _status.AddThemeConstantOverride("outline_size", 4);
        _status.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_status);

        // ----- Confirmation of an attack on a peaceful party -----
        _confirmPanel = new PanelContainer { Name = "ConfirmPanel", Visible = false };
        _confirmPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
        _confirmPanel.OffsetLeft = -230;
        _confirmPanel.OffsetRight = 230;
        _confirmPanel.OffsetTop = -60;
        AddChild(_confirmPanel);
        var confirmCol = new VBoxContainer();
        _confirmPanel.AddChild(confirmCol);
        _confirmText = AddLabel(confirmCol, "", 0);
        _confirmText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _confirmText.CustomMinimumSize = new Vector2(440, 0);
        var confirmRow = new HBoxContainer();
        confirmCol.AddChild(confirmRow);
        AddButton(confirmRow, "confirm:yes", "Напасти й оголосити війну", () =>
        {
            if (_pendingAttack is { } a) _sim.Enqueue(new AttackPartyCommand(a.Squad, a.Party, Confirmed: true));
            CloseConfirm();
        });
        AddButton(confirmRow, "confirm:no", "Скасувати", CloseConfirm);

        // ----- Selected object panel -----
        _infoPanel = new PanelContainer { Name = "InfoPanel", Visible = false };
        _infoPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _infoPanel.OffsetTop = 105;
        _infoPanel.OffsetLeft = -340;
        _infoPanel.OffsetRight = -10;
        _infoPanel.GrowHorizontal = Control.GrowDirection.Begin;
        AddChild(_infoPanel);
        var info = new VBoxContainer();
        _infoPanel.AddChild(info);
        _infoTitle = AddLabel(info, "", 0);
        _infoTitle.AddThemeFontSizeOverride("font_size", 18);
        _infoBody = AddLabel(info, "", 0);
        _infoBody.AddThemeFontSizeOverride("font_size", 14);
        // A fixed width with wrapped lines: the panel no longer jumps sideways (and moves its
        // buttons) when a longer line appears.
        _infoBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _infoBody.CustomMinimumSize = new Vector2(InfoWidth, 0);
        _labourButtons = new HBoxContainer();
        info.AddChild(_labourButtons);
        AddButton(_labourButtons, "prio_down", "Пріор −", () => Labour((id, s) => new SetBuildingPriorityCommand(id, s.Priority - 1)));
        AddButton(_labourButtons, "prio_up", "Пріор +", () => Labour((id, s) => new SetBuildingPriorityCommand(id, s.Priority + 1)));
        AddButton(_labourButtons, "workers_down", "Роб −", () => Labour((id, s) => new SetWorkerLimitCommand(id, s.WorkerLimit - 1)));
        AddButton(_labourButtons, "workers_up", "Роб +", () => Labour((id, s) => new SetWorkerLimitCommand(id, s.WorkerLimit + 1)));
        var labourRow2 = new HBoxContainer();
        info.AddChild(labourRow2);
        AddButton(labourRow2, "limit_down", "Ліміт −", () => Labour((id, s) =>
            new SetStockLimitCommand(id, Math.Max(0, (s.StockLimit ?? StockLimitStep) - StockLimitStep))));
        AddButton(labourRow2, "limit_up", "Ліміт +", () => Labour((id, s) =>
            new SetStockLimitCommand(id, (s.StockLimit ?? 0) + StockLimitStep)));
        AddButton(labourRow2, "pause_building", "Пауза", () => Labour((id, s) => new SetBuildingPausedCommand(id, !s.Paused)));
        var infoButtons = new HBoxContainer();
        info.AddChild(infoButtons);
        AddButton(infoButtons, "move", "Перемістити", () => _tools.BeginMovingSelected());
        AddButton(infoButtons, "demolish_selected", "Знести", () => _tools.DemolishSelected());
        AddButton(infoButtons, "upgrade", "Покращити", () =>
        {
            if (_tools.Selected is { } id) { _sim.Enqueue(new UpgradeBuildingCommand(id)); _infoRefresh = 0; }
        });
        AddButton(infoButtons, "crop_next", "Інша культура", NextCrop);
        // Ruins (stage R9d): clear (builders, part of the cost back) or restore the same building.
        _ruinButtons = new HBoxContainer { Name = "RuinButtons" };
        info.AddChild(_ruinButtons);
        AddButton(_ruinButtons, "ruin_clear", "Розчистити", () =>
        {
            if (_tools.Selected is { } id && _sim.World.GetRuin(id) is { } r) { _sim.Enqueue(new ClearRuinCommand(id, r.Clearing is null)); _infoRefresh = 0; }
        });
        AddButton(_ruinButtons, "ruin_restore", "Відновити", () =>
        {
            if (_tools.Selected is { } id) { _sim.Enqueue(new RestoreRuinCommand(id)); _infoRefresh = 0; }
        });
        // Repair priority (stage R9e): off, normal, high, urgent; the chosen one is pressed.
        _repairButtons = new HBoxContainer { Name = "RepairButtons" };
        info.AddChild(_repairButtons);
        AddLabel(_repairButtons, "Ремонт:", 0);
        foreach (var priority in Enum.GetValues<RepairPriority>())
        {
            var p = priority;
            var label = p switch { RepairPriority.Off => "Ні", RepairPriority.Normal => "Звич.", RepairPriority.High => "Висок.", _ => "Термін." };
            var key = "repair:" + p.ToString().ToLowerInvariant();
            AddButton(_repairButtons, key, label, () =>
            {
                if (_tools.Selected is { } id) { _sim.Enqueue(new SetRepairPriorityCommand(id, p)); _infoRefresh = 0; }
            });
            var button = Buttons[key];
            button.ToggleMode = true;
            button.TooltipText = "Пріоритет ремонту: " + Units.Describe(p);
        }
        // Creative condition tool (stage R9e): age, damage, soot or renew the selected building.
        _conditionButtons = new HBoxContainer { Name = "ConditionButtons" };
        info.AddChild(_conditionButtons);
        AddButton(_conditionButtons, "cr:age", "Постарити", () => Condition(ConditionTool.Age));
        AddButton(_conditionButtons, "cr:damage", "Пошкодити", () => Condition(ConditionTool.Damage));
        AddButton(_conditionButtons, "cr:soot", "Закоптити", () => Condition(ConditionTool.Soot));
        AddButton(_conditionButtons, "cr:renew", "Як нова", () => Condition(ConditionTool.Renew));
        _trainButtons = new HBoxContainer { Name = "TrainButtons" };
        info.AddChild(_trainButtons);
        _soldierButtons = new HBoxContainer();
        info.AddChild(_soldierButtons);
        AddButton(_soldierButtons, "disband", "Розпустити", () =>
        {
            if (_tools.SelectedSettler is { } sid) { _sim.Enqueue(new DisbandSoldierCommand(sid)); _infoRefresh = 0; }
        });
        AddButton(_soldierButtons, "show_squad", "Загін", ShowSelectedSquad);
        // Rooms of one kind in turn (stage R11e).
        _roomNav = new HBoxContainer { Name = "RoomNav", Visible = false };
        info.AddChild(_roomNav);
        AddButton(_roomNav, "room:prev", "<", () => { _tools.SelectNextRoom(-1); _infoRefresh = 0; });
        _roomNavLabel = AddLabel(_roomNav, "", 0);
        AddButton(_roomNav, "room:next", ">", () => { _tools.SelectNextRoom(1); _infoRefresh = 0; });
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
                if (slot >= _inside.Count || _sim.World.GetSettler(_inside[slot]) is null) return;
                _tools.SelectSettler(_inside[slot]);
                _infoRefresh = 0;
            });
        }

        // ----- Statistics panel -----
        _statsPanel = new PanelContainer { Name = "StatsPanel", Visible = false };
        _statsPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        _statsPanel.OffsetTop = 145;
        _statsPanel.OffsetLeft = 10;
        _statsPanel.OffsetRight = 430;
        AddChild(_statsPanel);
        var statsCol = new VBoxContainer();
        _statsPanel.AddChild(statsCol);
        AddLabel(statsCol, "Економіка", 0).AddThemeFontSizeOverride("font_size", 18);
        _statsBody = AddLabel(statsCol, "", 0);
        _statsBody.AddThemeFontSizeOverride("font_size", 13);

        // ----- Research panel -----
        _researchPanel = SidePanel("ResearchPanel");
        var researchCol = new VBoxContainer();
        _researchPanel.AddChild(researchCol);
        AddLabel(researchCol, "Дослідження", 0).AddThemeFontSizeOverride("font_size", 18);
        _researchBody = AddLabel(researchCol, "", 0);
        _researchBody.AddThemeFontSizeOverride("font_size", 13);
        _techButtons = new VBoxContainer();
        researchCol.AddChild(_techButtons);

        // ----- Trade panel -----
        _tradePanel = SidePanel("TradePanel");
        var tradeCol = new VBoxContainer();
        _tradePanel.AddChild(tradeCol);
        AddLabel(tradeCol, "Торгівля", 0).AddThemeFontSizeOverride("font_size", 18);
        _tradeBody = AddLabel(tradeCol, "", 0);
        _tradeBody.AddThemeFontSizeOverride("font_size", 13);
        var tradeRow = new HBoxContainer();
        tradeCol.AddChild(tradeRow);
        AddButton(tradeRow, "trade_prev", "<", () => { _tradeIndex = (_tradeIndex + TradeGoods().Count - 1) % TradeGoods().Count; RefreshTrade(); });
        AddButton(tradeRow, "trade_next", ">", () => { _tradeIndex = (_tradeIndex + 1) % TradeGoods().Count; RefreshTrade(); });
        AddButton(tradeRow, "trade_sell", "Продавати", () => Order(TradeMode.Sell, 0));
        AddButton(tradeRow, "trade_buy", "Купувати", () => Order(TradeMode.Buy, 0));
        AddButton(tradeRow, "trade_none", "Не торгувати", () => Order(TradeMode.None, 0));
        var tradeRow2 = new HBoxContainer();
        tradeCol.AddChild(tradeRow2);
        AddButton(tradeRow2, "trade_amount_down", "Межа −", () => Order(null, -TradeAmountStep));
        AddButton(tradeRow2, "trade_amount_up", "Межа +", () => Order(null, TradeAmountStep));

        // ----- Army panel -----
        _militaryPanel = SidePanel("MilitaryPanel");
        var militaryCol = new VBoxContainer();
        _militaryPanel.AddChild(militaryCol);
        AddLabel(militaryCol, "Військо", 0).AddThemeFontSizeOverride("font_size", 18);
        _militaryBody = AddLabel(militaryCol, "", 0);
        _militaryBody.AddThemeFontSizeOverride("font_size", 13);
        var squadRow = new HBoxContainer();
        militaryCol.AddChild(squadRow);
        AddButton(squadRow, "squad_prev", "<", () => { StepSquad(-1); RefreshMilitary(); });
        AddButton(squadRow, "squad_next", ">", () => { StepSquad(1); RefreshMilitary(); });
        AddButton(squadRow, "order_move", "Рух", () => SquadOrder(OrderKind.Move));
        AddButton(squadRow, "order_guard", "Охорона", () => SquadOrder(OrderKind.Guard));
        AddButton(squadRow, "order_attack", "Атака", () => SquadOrder(OrderKind.Attack));
        var squadRow2 = new HBoxContainer();
        militaryCol.AddChild(squadRow2);
        AddButton(squadRow2, "order_hold", "Утримувати", () => SquadOrder(OrderKind.Hold));
        AddButton(squadRow2, "order_retreat", "Відступ", () => SquadOrder(OrderKind.Retreat));
        AddButton(squadRow2, "order_garrison", "У вежу", () => SquadOrder(OrderKind.Garrison));
        AddButton(squadRow2, "order_none", "Скасувати наказ", () => SquadOrder(OrderKind.None));
        var levyRow = new HBoxContainer();
        militaryCol.AddChild(levyRow);
        AddButton(levyRow, "levy_arm", "До зброї! (списи всім)", () => { _sim.Enqueue(new CallToArmsCommand(true)); _infoRefresh = 0; });
        AddButton(levyRow, "levy_disarm", "Відбій", () => { _sim.Enqueue(new CallToArmsCommand(false)); _infoRefresh = 0; });

        // ----- Event log panel -----
        _logPanel = SidePanel("LogPanel");
        var logCol = new VBoxContainer();
        _logPanel.AddChild(logCol);
        AddLabel(logCol, "Журнал подій", 0).AddThemeFontSizeOverride("font_size", 18);
        _logBody = AddLabel(logCol, "", 0);
        _logBody.AddThemeFontSizeOverride("font_size", 13);
        _logBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        // ----- Building combinations overview -----
        _combosPanel = SidePanel("CombosPanel");
        _combosPanel.OffsetRight = 620;
        var combosCol = new VBoxContainer();
        _combosPanel.AddChild(combosCol);
        AddLabel(combosCol, "Комбінації будівель", 0).AddThemeFontSizeOverride("font_size", 18);
        _combosBody = AddLabel(combosCol, "", 0);
        _combosBody.AddThemeFontSizeOverride("font_size", 12);
        _combosBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _combosBody.CustomMinimumSize = new Vector2(590, 0);

        // ----- Weather panel (stage R10f) -----
        _weatherPanel = SidePanel("WeatherPanel");
        var weatherCol = new VBoxContainer();
        _weatherPanel.AddChild(weatherCol);
        AddLabel(weatherCol, "Погода", 0).AddThemeFontSizeOverride("font_size", 18);
        var weatherRow = new HBoxContainer();
        weatherRow.AddThemeConstantOverride("separation", 12);
        weatherCol.AddChild(weatherRow);
        _weatherArrow = new WindArrow(52) { TooltipText = "Куди дме вітер" };
        weatherRow.AddChild(_weatherArrow);
        _weatherNow = AddLabel(weatherRow, "", 0);
        _weatherNow.AddThemeFontSizeOverride("font_size", 14);
        AddLabel(weatherCol, "Вплив зараз", 0).AddThemeFontSizeOverride("font_size", 15);
        _weatherEffects = AddLabel(weatherCol, "", 0);
        _weatherEffects.AddThemeFontSizeOverride("font_size", 13);
        _weatherEffects.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _weatherEffects.CustomMinimumSize = new Vector2(440, 0);

        // ----- Creative mode panel (only in creative games) -----
        _creativePanel = SidePanel("CreativePanel");
        var creativeCol = new VBoxContainer();
        _creativePanel.AddChild(creativeCol);
        AddLabel(creativeCol, "Творчість", 0).AddThemeFontSizeOverride("font_size", 18);
        _creativeBody = AddLabel(creativeCol, "", 0);
        _creativeBody.AddThemeFontSizeOverride("font_size", 13);
        var crRow1 = new HBoxContainer();
        creativeCol.AddChild(crRow1);
        AddButton(crRow1, "cr:infinite", "Нескінченні ресурси", () => Creative(new SetInfiniteResourcesCommand(!_sim.World.Creative.InfiniteResources)));
        AddButton(crRow1, "cr:threats", "Напади", () => Creative(new SetThreatsCommand(!_sim.World.ThreatsEnabled)));
        var crRow2 = new HBoxContainer();
        creativeCol.AddChild(crRow2);
        AddButton(crRow2, "cr:season", "Пора року", () => Creative(new SetSeasonCommand(NextIndex(_sim.World.Creative.Season, _sim.World.Defs.Seasons.Count))));
        AddButton(crRow2, "cr:weather", "Погода", () => Creative(new SetWeatherCommand(NextIndex(_sim.World.Creative.Weather, _sim.World.Defs.Weather.Count))));
        AddButton(crRow2, "cr:snow", "Сніг", () => Creative(new SetSnowCommand(NextStep(_sim.World.Creative.Snow, _sim.World.Defs.Creative.SnowSteps))));
        AddButton(crRow2, "cr:time", "Час доби", () => Creative(new SetTimeOfDayCommand(NextPhase(_sim.World.Creative.TimeOfDay))));
        // Strength of the weather and the wind (stage R10f).
        var crWind = new HBoxContainer();
        creativeCol.AddChild(crWind);
        AddButton(crWind, "cr:strength", "Сила погоди", () => Creative(new SetWeatherStrengthCommand(NextStep(_sim.World.Creative.Intensity, _sim.World.Defs.Creative.WeatherSteps))));
        AddButton(crWind, "cr:wind", "Вітер", () => Creative(new SetWindCommand(_sim.World.Creative.WindAngle, NextStep(_sim.World.Creative.Wind, _sim.World.Defs.Creative.WindSteps))));
        AddButton(crWind, "cr:wind_turn", "Напрям вітру", () => Creative(new SetWindCommand(NextAngle(_sim.World.Creative.WindAngle, _sim.World.Defs.Creative.WindTurn), _sim.World.Creative.Wind)));
        var crRow3 = new HBoxContainer();
        creativeCol.AddChild(crRow3);
        AddButton(crRow3, "cr:res_prev", "<", () => { StepCreativeResource(-1); RefreshCreative(); });
        AddButton(crRow3, "cr:res_next", ">", () => { StepCreativeResource(1); RefreshCreative(); });
        AddButton(crRow3, "cr:res_add", "+50", () => Creative(new AddResourceCommand(CreativeResource, 50)));
        AddButton(crRow3, "cr:res_remove", "−50", () => Creative(new AddResourceCommand(CreativeResource, -50)));
        var crRow4 = new HBoxContainer();
        creativeCol.AddChild(crRow4);
        AddButton(crRow4, "cr:pop_add", "Мешканці +5", () => Creative(new ChangePopulationCommand(5)));
        AddButton(crRow4, "cr:pop_remove", "Мешканці −5", () => Creative(new ChangePopulationCommand(-5)));
        var crRow5 = new HBoxContainer();
        creativeCol.AddChild(crRow5);
        AddButton(crRow5, "cr:research_all", "Усі технології", () => Creative(new ResearchAllCommand()));
        AddButton(crRow5, "cr:finish_all", "Добудувати все", () => Creative(new FinishAllConstructionCommand()));

        // ----- Diplomacy panel (stage 7) -----
        _diplomacyPanel = SidePanel("DiplomacyPanel");
        var dipCol = new VBoxContainer();
        _diplomacyPanel.AddChild(dipCol);
        AddLabel(dipCol, "Дипломатія", 0).AddThemeFontSizeOverride("font_size", 18);
        var dipNav = new HBoxContainer();
        dipCol.AddChild(dipNav);
        AddButton(dipNav, "dip:prev", "<", () => { StepFaction(-1); RefreshDiplomacy(); });
        AddButton(dipNav, "dip:next", ">", () => { StepFaction(1); RefreshDiplomacy(); });
        _diplomacyBody = AddLabel(dipCol, "", 0);
        _diplomacyBody.AddThemeFontSizeOverride("font_size", 13);
        _diplomacyBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var giftRow = new HBoxContainer();
        dipCol.AddChild(giftRow);
        AddButton(giftRow, "dip:gift_prev", "<", () => { StepGift(-1); RefreshDiplomacy(); });
        AddButton(giftRow, "dip:gift_next", ">", () => { StepGift(1); RefreshDiplomacy(); });
        AddButton(giftRow, "dip:gift", "Подарувати", () => Diplomacy(f => GiftResource is { } r ? new SendGiftCommand(f.Id, r, GiftStep) : null));
        var treatyRow = new HBoxContainer();
        dipCol.AddChild(treatyRow);
        AddButton(treatyRow, "dip:trade", "Торговий договір", () => Diplomacy(f => f.TradeAgreement ? new BreakTreatyCommand(f.Id, Treaty.TradeAgreement) : new ProposeTreatyCommand(f.Id, Treaty.TradeAgreement)));
        AddButton(treatyRow, "dip:alliance", "Союз", () => Diplomacy(f => f.Alliance ? new BreakTreatyCommand(f.Id, Treaty.Alliance) : new ProposeTreatyCommand(f.Id, Treaty.Alliance)));
        AddButton(treatyRow, "dip:aid", "Попросити допомоги", () => Diplomacy(f => new AskAidCommand(f.Id)));
        var warRow = new HBoxContainer();
        dipCol.AddChild(warRow);
        AddButton(warRow, "dip:war", "Оголосити війну", () => Diplomacy(f => new DeclareWarCommand(f.Id)));
        AddButton(warRow, "dip:peace", "Мир", () => Diplomacy(f => new ProposePeaceCommand(f.Id)));
        AddLabel(dipCol, "Звернення", 0).AddThemeFontSizeOverride("font_size", 15);
        _appealsBody = AddLabel(dipCol, "", 0);
        _appealsBody.AddThemeFontSizeOverride("font_size", 13);
        _appealsBody.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var appealRow = new GridContainer { Columns = AppealSlots };
        dipCol.AddChild(appealRow);
        for (var i = 0; i < AppealSlots; i++)
        {
            var slot = i;
            var pair = new HBoxContainer();
            appealRow.AddChild(pair);
            AddButton(pair, $"dip:yes{slot}", $"{slot + 1}: так", () => Answer(slot, true));
            AddButton(pair, $"dip:no{slot}", "ні", () => Answer(slot, false));
        }

        // ----- Debug panel (F9): start any event now, for testing -----
        _debugPanel = new PanelContainer { Name = "DebugPanel", Visible = false };
        _debugPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterRight);
        _debugPanel.OffsetLeft = -260;
        _debugPanel.OffsetRight = -10;
        _debugPanel.GrowHorizontal = Control.GrowDirection.Begin;
        AddChild(_debugPanel);
        var debugCol = new VBoxContainer();
        _debugPanel.AddChild(debugCol);
        AddLabel(debugCol, "Налагодження: викликати подію", 0);
        _debugButtons = new VBoxContainer();
        debugCol.AddChild(_debugButtons);

        // ----- Controls help -----
        var help = new Label
        {
            Name = "Help",
            Text = "WASD/стрілки, середня кнопка — камера · коліщатко — масштаб · Q/E — поворот\n" +
                   "ЛКМ — дія · ПКМ/Esc — скасувати · R — дорога · X — знесення · Пробіл — пауза · 1/2/3 — швидкість · Esc/F10 — меню · F9 — події (налагодження)",
        };
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        help.OffsetTop = 100;
        help.OffsetLeft = 10;
        help.AddThemeFontSizeOverride("font_size", 12);
        help.AddThemeColorOverride("font_outline_color", Colors.Black);
        help.AddThemeConstantOverride("outline_size", 3);
        AddChild(help);
    }

    public void Bind(GameSimulation sim, ToolController tools)
    {
        if (_tools is not null)
        {
            _tools.StateChanged -= RefreshTools;
            _tools.Message -= ShowMessage;
            _tools.OutpostClicked -= ShowFaction;
            _tools.PartyAttackRequested -= AskAttack;
        }
        _sim = sim;
        _tools = tools;
        _tools.StateChanged += RefreshTools;
        _tools.Message += ShowMessage;
        _tools.OutpostClicked += ShowFaction;
        _tools.PartyAttackRequested += AskAttack;
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _subscriptions.Add(sim.Events.Subscribe<ThreatStarted>(e => ShowMessage(e.Text, 6)));
        _subscriptions.Add(sim.Events.Subscribe<RaidEnded>(_ => ShowMessage(sim.World.EventLog.LastOrDefault()?.Text ?? "", 6)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingDestroyed>(e =>
            ShowMessage($"Знищено: {sim.World.Defs.Building(e.DefId).Name} ({CauseName(e.Cause)})", 5)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerDied>(e => ShowMessage($"Помер(ла) {e.Name}: {CauseName(e.Cause)}", 5)));
        _subscriptions.Add(sim.Events.Subscribe<LevyChanged>(e =>
            ShowMessage(e.Count > 0 ? $"До зброї! Озброєно мешканців: {e.Count}" : "Відбій: ополченці повернули списи на склад", 4)));
        _subscriptions.Add(sim.Events.Subscribe<ThreatImpossible>(e => ShowMessage($"Подія «{EventName(e.EventId)}» зараз неможлива", 4)));

        foreach (var child in _categoryTabs.GetChildren()) child.QueueFree();
        foreach (var child in _techButtons.GetChildren()) child.QueueFree();
        foreach (var key in Buttons.Keys.ToList())
            if (key.StartsWith("cat:") || key.StartsWith("tool:") || key.StartsWith("tech:") || key.StartsWith("event:") || key.StartsWith("train:"))
                Buttons.Remove(key);
        foreach (var child in _debugButtons.GetChildren()) child.QueueFree();
        foreach (var child in _trainButtons.GetChildren()) child.QueueFree();
        _tradeIndex = 0;
        _squadIndex = 0;

        foreach (var ev in sim.World.Defs.Threats.Events)
        {
            var id = ev.Id;
            AddButton(_debugButtons, "event:" + id, ev.Name, () => _sim.Enqueue(new TriggerEventCommand(id)));
        }
        // Debug: wreck the selected building as enemies would, to see its ruin (stage R9d).
        AddButton(_debugButtons, "event:wreck_selected", "Зруйнувати вибрану", () =>
        {
            if (_tools.Selected is { } b) _sim.Enqueue(new DebugWreckBuildingCommand(b));
        });
        foreach (var unit in sim.World.Defs.Units)
        {
            var id = unit.Id;
            AddButton(_trainButtons, "train:" + id, unit.Name, () =>
            {
                if (_tools.Selected is { } b) { _sim.Enqueue(new TrainSoldierCommand(b, id)); _infoRefresh = 0; }
            });
        }

        // Tabs only for categories that have buildings, in data order.
        var defs = sim.World.Defs;
        foreach (var category in defs.Categories.Where(c => defs.Buildings.Any(b => b.Category == c.Id)))
        {
            var id = category.Id;
            AddButton(_categoryTabs, "cat:" + id, category.Name, () => ShowCategory(id));
        }
        _categoryTabs.AddChild(new VSeparator());
        AddButton(_categoryTabs, "tool:road", defs.Roads[0].Name, () => _tools.SetMode(ToolMode.Road));
        AddButton(_categoryTabs, "tool:demolish", "Знесення", () => _tools.SetMode(ToolMode.Demolish));
        AddButton(_categoryTabs, "tool:select", "Вибір", () => _tools.SetMode(ToolMode.Select));

        ShowCategory(defs.Buildings[0].Category);
        _seed.Text = sim.World.Creative.Enabled ? $"Творчість · Seed: {sim.World.Seed}" : $"Seed: {sim.World.Seed}";
        Buttons["creative"].Visible = sim.World.Creative.Enabled;
        foreach (var p in _sidePanels) p.Visible = false;
        _creativeResource = 0;
        _factionIndex = 0;
        _giftIndex = 0;
        Buttons["diplomacy"].Visible = sim.World.Diplomacy.Factions.Count > 0;
        _subscriptions.Add(sim.Events.Subscribe<SettlerRemoved>(_ => _infoRefresh = 0));
        _subscriptions.Add(sim.Events.Subscribe<DiplomacyChanged>(_ => _infoRefresh = 0));
        _subscriptions.Add(sim.Events.Subscribe<WarDeclared>(e =>
            ShowMessage(e.ByPlayer ? $"Війну оголошено: {FactionName(e.Faction)}" : $"{FactionName(e.Faction)} оголошує вам війну!", 6)));
        _subscriptions.Add(sim.Events.Subscribe<PeaceMade>(e => ShowMessage($"Мир: {FactionName(e.Faction)}", 5)));
        _subscriptions.Add(sim.Events.Subscribe<RequestReceived>(_ => ShowMessage("Нове звернення (Дипломатія)", 4)));
        _subscriptions.Add(sim.Events.Subscribe<OfferReceived>(_ => ShowMessage("Нова пропозиція (Дипломатія)", 4)));
        RefreshTools();
    }

    /// <summary>Shows the build buttons of one category (like clicking its tab).</summary>
    public void ShowCategory(string categoryId)
    {
        _category = categoryId;
        foreach (var child in _buildButtons.GetChildren())
        {
            _buildButtons.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var key in Buttons.Keys.ToList())
            if (key.StartsWith("build:")) Buttons.Remove(key);
        foreach (var def in _sim.World.Defs.Buildings.Where(b => b.Category == categoryId))
        {
            var id = def.Id;
            AddButton(_buildButtons, "build:" + id, def.Name, () =>
            {
                if (def.Wall) _tools.BeginWall(id);
                else _tools.BeginPlacing(id);
            });
        }
        foreach (var (key, button) in Buttons)
            if (key.StartsWith("cat:")) button.ButtonPressed = key == "cat:" + categoryId;
        RefreshBuildLocks();
    }

    public void ShowMessage(string text) => ShowMessage(text, 3.0);

    private void ShowMessage(string text, double seconds)
    {
        if (text.Length == 0) return;
        _status.Text = text;
        _statusTimeLeft = seconds;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_sim is null || !@event.IsActionPressed(InputActions.DebugPanel)) return;
        _debugPanel.Visible = !_debugPanel.Visible;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_sim is null) return;
        _time.Text = DateText();
        _speed.Text = _sim.Clock.IsPaused ? "ПАУЗА" : $"Швидкість ×{_sim.Clock.Speed:0}";

        _infoRefresh -= delta;
        if (_infoRefresh <= 0)
        {
            _infoRefresh = 0.2;
            RefreshEconomy();
            RefreshAlert();
            RefreshWeather();
            RefreshInfo();
            RefreshPanels();
            RefreshBuildLocks();
        }

        if (_statusTimeLeft > 0)
        {
            _statusTimeLeft -= delta;
            if (_statusTimeLeft <= 0) _status.Text = "";
        }
    }

    /// <summary>Build buttons of buildings whose technology is missing are disabled.</summary>
    private void RefreshBuildLocks()
    {
        foreach (var (key, button) in Buttons)
        {
            if (!key.StartsWith("build:")) continue;
            var def = _sim.World.Defs.Building(key[6..]);
            var locked = !_sim.World.Research.IsDone(def.RequiresTech);
            button.Disabled = locked;
            button.TooltipText = locked ? $"Потрібна технологія: {_sim.World.Defs.Tech(def.RequiresTech!).Name}" : "";
        }
    }

    /// <summary>"Рік 1, Весна, день 3/12, 14:20": the clock is the share of the day mapped onto 24 hours.</summary>
    private string DateText()
    {
        var cal = _sim.World.Defs.Calendar;
        var day = _sim.World.Day;
        var dayShare = _sim.GameSeconds % cal.SecondsPerDay / cal.SecondsPerDay;
        var minutes = (int)(dayShare * 24 * 60);
        // Day within the season, e.g. "Весна, день 3/12".
        var dayOfYear = (int)(day % cal.DaysPerYear);
        var seasonIndex = _sim.World.Defs.SeasonIndexOfDay(day);
        var seasonStart = _sim.World.Defs.Seasons.Take(seasonIndex).Sum(s => s.Days);
        var season = _sim.World.Defs.Seasons[seasonIndex];
        // Creative mode can fix another season: show the one in effect, the day count stays the calendar's.
        var shown = _sim.World.Creative.Season is not null ? $"{_sim.World.Season.Name} (обрано)" : season.Name;
        return $"Рік {day / cal.DaysPerYear + 1}, {shown}, день {dayOfYear - seasonStart + 1}/{season.Days}, " +
               $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private void SetSpeed(double speed)
    {
        _sim.Clock.SetSpeed(speed);
        _sim.Clock.Resume();
    }

    /// <summary>Sends a labour command for the selected building.</summary>
    private void Labour(Func<BuildingId, BuildingState, IGameCommand> make)
    {
        if (_tools.Selected is { } id && _sim.World.GetState(id) is { } state)
        {
            _sim.Enqueue(make(id, state));
            _infoRefresh = 0; // show the result as soon as the command is applied
        }
    }

    private void RefreshTools()
    {
        var defs = _sim.World.Defs;
        _mode.Text = _tools.Mode switch
        {
            ToolMode.Select => "Режим: вибір. Клацніть на будівлю або мешканця, щоб побачити інформацію.",
            ToolMode.PlaceBuilding => $"Будівництво: {defs.Building(_tools.BuildingDefId!).Name}. ЛКМ — поставити, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.MoveBuilding => "Переміщення: ЛКМ — нове місце, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.Road => "Дорога: ЛКМ — початок, ЛКМ — кінець (можна продовжувати). ПКМ — обірвати.",
            ToolMode.Demolish => "Знесення: ЛКМ по будівлі або дорозі.",
            ToolMode.Wall => $"{defs.Building(_tools.BuildingDefId!).Name}: ЛКМ — початок, ЛКМ — кінець лінії. ПКМ — скасувати.",
            ToolMode.SquadOrder => _tools.PendingOrder switch
            {
                OrderKind.Attack => "Наказ «атака»: клацніть по ворогу. ПКМ — скасувати.",
                OrderKind.Garrison => "Наказ «у вежу»: клацніть по вежі. ПКМ — скасувати.",
                _ => $"Наказ «{Units.Describe(_tools.PendingOrder)}»: клацніть місце на карті. ПКМ — скасувати.",
            },
            _ => "",
        };

        RefreshInfo();
    }

    private void RefreshEconomy()
    {
        var w = _sim.World;
        var sb = new StringBuilder();
        foreach (var r in w.Defs.Resources) sb.Append($"{r.Name}: {w.StockTotal(r.Id)}   ");
        var homeless = 0;
        var working = 0;
        foreach (var s in w.Settlers)
        {
            if (s.Home is null) homeless++;
            if (s.Workplace is not null) working++;
        }
        sb.Append($"Склад: {w.StorageUsedTotal}/{w.StorageCapacityTotal}   ");
        sb.Append($"Мешканці: {w.SettlerCount} (працюють {working}, без житла {homeless})");
        _resources.Text = sb.ToString();

        var settings = w.Defs.NeedSettings;
        var food = w.StockValueFor(settings.FoodNeed);
        var foodNeed = w.Defs.Needs[w.Defs.NeedIndex(settings.FoodNeed)];
        var daysOfFood = w.SettlerCount > 0 ? food / (w.SettlerCount * foodNeed.DecayPerDay) : 0;
        var mood = w.SettlerCount > 0 ? w.Settlers.Average(s => s.Mood) : 0;
        _summary.Text = $"Мешканці: {w.SettlerCount}   Їжа: {food:0} (≈{daysOfFood:0.#} дн.)   Настрій: {mood * 100:0}%"
                        + (w.Famine ? "   ГОЛОД!" : "");
        _summary.AddThemeColorOverride("font_color", w.Famine ? new Color(1f, 0.4f, 0.35f) : Colors.White);
    }

    private void ToggleStats() => TogglePanel(_statsPanel);

    // ---------- Creative mode ----------

    private void Condition(ConditionTool tool)
    {
        if (_tools.Selected is { } id) Creative(new ChangeConditionCommand(id, tool));
    }

    private void Creative(IGameCommand command)
    {
        _sim.Enqueue(command);
        _infoRefresh = 0;
    }

    /// <summary>Cycles null (automatic) → 0 → 1 → … → last → null.</summary>
    /// <summary>Following the clock → dawn → day → dusk → night → following the clock.</summary>
    private static DayPhase? NextPhase(DayPhase? current) =>
        current is { } p ? (p == DayPhase.Night ? null : p + 1) : DayPhase.Dawn;

    private static string PhaseName(DayPhase p) => p switch
    {
        DayPhase.Dawn => "світанок",
        DayPhase.Day => "день",
        DayPhase.Dusk => "вечір",
        _ => "ніч",
    };

    private static int? NextIndex(int? current, int count) => current is { } i ? (i + 1 < count ? i + 1 : null) : 0;

    /// <summary>Next value of a list of steps, then none (back to the climate's own), then the first again.</summary>
    private static double? NextStep(double? current, IReadOnlyList<double> steps)
    {
        if (current is not { } v) return steps.Count > 0 ? steps[0] : null;
        for (var i = 0; i < steps.Count; i++)
            if (Math.Abs(steps[i] - v) < 1e-9) return i + 1 < steps.Count ? steps[i + 1] : null;
        return null;
    }

    /// <summary>Turns a fixed wind by a step (degrees) from 0; after a full round back to the weather's own.</summary>
    private static double? NextAngle(double? current, double turn)
    {
        if (current is not { } a) return 0;
        var next = (Mathf.RadToDeg(a) + 360 + 1e-6) % 360 + turn;
        return next > 360 - 1e-3 ? null : Mathf.DegToRad(Math.Round(next, 3));
    }

    private void StepCreativeResource(int step)
    {
        var n = _sim.World.Defs.Resources.Count;
        _creativeResource = ((_creativeResource + step) % n + n) % n;
    }

    private void RefreshCreative()
    {
        var w = _sim.World;
        var c = w.Creative;
        _creativeBody.Text =
            "Будівництво безкоштовне й миттєве.\n" +
            $"Нескінченні ресурси: {(c.InfiniteResources ? "так" : "ні")}   Напади й події: {(w.ThreatsEnabled ? "увімкнено" : "вимкнено")}\n" +
            $"Пора року: {(c.Season is { } s ? w.Defs.Seasons[s].Name : "за календарем")} ({w.Season.Name})\n" +
            $"Погода: {(c.Weather is { } x ? w.Defs.Weather[x].Name + (w.Defs.WeatherPossible(x, w.Climate.Season) ? "" : " — не в цю пору") : "випадкова")} ({w.Weather.Name})\n" +
            $"Сила погоди: {(c.Intensity is { } si ? $"{si:P0}" : "випадкова")}   Вітер: {(c.Wind is { } wi ? $"{wi:P0}" : "за погодою")}, напрям: {(c.WindAngle is not null ? "обрано" : "за погодою")}\n" +
            $"Сніг: {(c.Snow is { } sn ? $"{sn:P0}" + (w.Defs.SnowCanLie(w.Climate.Season) ? "" : " — не в цю пору") : "за погодою")} ({w.Climate.Snow:P0}), лід {w.Climate.Ice:P0}\n" +
            $"Час доби: {(c.TimeOfDay is { } tod ? PhaseName(tod) : "за годинником")}\n" +
            $"Ресурс: {w.Defs.Resources[_creativeResource].Name} — на складах {w.StockTotal(CreativeResource)}\n" +
            $"Мешканців: {w.SettlerCount}";
    }

    /// <summary>Opens one of the left-side panels (statistics, research, trade) and closes the others.</summary>
    /// <summary>Asks before a squad attacks a party of a faction at peace: that means war.</summary>
    private void AskAttack(int squad, int party)
    {
        var w = _sim.World;
        if (w.Diplomacy.Parties.FirstOrDefault(p => p.Id == party) is not { } p) return;
        _pendingAttack = (squad, party);
        _confirmText.Text = $"{Units.PartyCaption(w, p)}: ця фракція з вами в мирі. Напад на загін — це оголошення війни " +
                            $"«{FactionName(p.Faction)}». Напасти?";
        _confirmPanel.Visible = true;
    }

    private void CloseConfirm()
    {
        _pendingAttack = null;
        _confirmPanel.Visible = false;
    }

    /// <summary>Opens the diplomacy panel on a faction (a click on its camp).</summary>
    public void ShowFaction(string factionId)
    {
        var i = _sim.World.Diplomacy.Factions.FindIndex(f => f.Id == factionId);
        if (i < 0) return;
        _factionIndex = i;
        if (!_diplomacyPanel.Visible) TogglePanel(_diplomacyPanel);
        else RefreshPanels();
    }

    private void TogglePanel(PanelContainer panel)
    {
        var open = !panel.Visible;
        foreach (var p in _sidePanels) p.Visible = false;
        panel.Visible = open;
        if (open) { RefreshPanels(); RefreshWeather(); }
    }

    private void RefreshPanels()
    {
        if (_statsPanel.Visible) RefreshStats();
        if (_creativePanel.Visible) RefreshCreative();
        if (_diplomacyPanel.Visible) RefreshDiplomacy();
        if (_researchPanel.Visible) RefreshResearch();
        if (_tradePanel.Visible) RefreshTrade();
        if (_militaryPanel.Visible) RefreshMilitary();
        if (_logPanel.Visible) RefreshLog();
        if (_combosPanel.Visible) RefreshCombos();
    }

    // ---------- Building combinations ----------

    private void RefreshCombos()
    {
        var w = _sim.World;
        var defs = w.Defs;
        var settings = defs.CombosSettings;
        var text = new StringBuilder();
        if (!settings.Enabled || defs.Combos.Count == 0)
        {
            _combosBody.Text = "Комбінації вимкнено в налаштуваннях гри.";
            return;
        }
        text.AppendLine("Дві будівлі певних типів поруч дають одна одній бонус. Обидві мають бути добудовані, не горіти й мати достатньо міцності.");
        text.AppendLine($"Бонус одного правила будівля отримує лише раз, хоч скільки партнерів поруч. Сума всіх комбінацій обмежена: швидкість ≤ +{settings.MaxWorkSpeed * 100:0} %, ноша ≤ +{settings.MaxCarry} од., настрій ≤ +{settings.MaxMood * 100:0} %.");
        text.AppendLine($"Діє зараз: {w.Combos.Active.Count}");
        foreach (var rule in defs.Combos)
        {
            var count = w.Combos.Active.Count(c => c.Combo == rule.Id);
            var limits = (rule.MaxPerA > 1 ? $", одна «{defs.Building(rule.A).Name}» — до {rule.MaxPerA}" : "") + (rule.MaxPerB > 1 ? $", одна «{defs.Building(rule.B).Name}» — до {rule.MaxPerB}" : "");
            text.AppendLine($"{(count > 0 ? "●" : "○")} {rule.Name}{(count > 0 ? $" (діє: {count})" : "")}: {defs.Building(rule.A).Name} + {defs.Building(rule.B).Name} ≤ {rule.Within:0.#} м{limits}");
            text.AppendLine("     " + string.Join("; ", ComboRules.DescribeBonuses(defs, rule)));
        }
        _combosBody.Text = text.ToString().TrimEnd();
    }

    /// <summary>The combinations block of the building panel: active, paused and possible ones.</summary>
    private void DescribeCombos(StringBuilder text, Building b, BuildingId id)
    {
        var w = _sim.World;
        var defs = w.Defs;
        var rules = defs.Combos.Where(r => r.A == b.DefId || r.B == b.DefId).ToList();
        if (rules.Count == 0) return;
        text.AppendLine("Комбінації:");
        var active = w.Combos.Of(id).ToList();
        foreach (var c in active)
        {
            var partner = w.GetBuilding(c.A == id ? c.B : c.A);
            text.AppendLine($"  ● {defs.Combo(c.Combo).Name}: з «{(partner is null ? "?" : defs.Building(partner.DefId).Name)}» ({c.Gap:0.#} м)");
        }
        var paused = ComboRules.Paused(w, id);
        foreach (var (rule, _, reason) in paused)
            text.AppendLine($"  ◐ {rule.Name} не діє: {reason}");
        foreach (var rule in rules.Where(r => active.All(c => c.Combo != r.Id) && paused.All(p => p.Rule.Id != r.Id)))
        {
            var other = rule.A == b.DefId ? rule.B : rule.A;
            text.AppendLine($"  ○ {rule.Name}: поставте «{defs.Building(other).Name}» не далі {rule.Within:0.#} м");
        }
        var bonus = w.Combos.BonusOf(id);
        if (!bonus.IsNone)
        {
            var parts = new List<string>();
            if (bonus.WorkSpeed > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.WorkSpeed, bonus.WorkSpeed));
            if (bonus.Carry > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Carry, bonus.Carry));
            if (bonus.Mood > 0) parts.Add(ComboRules.DescribeBonus(ComboBonusKind.Mood, bonus.Mood));
            text.AppendLine("  Разом: " + string.Join(", ", parts));
        }
    }

    // ---------- Diplomacy ----------

    private string FactionName(string id) => _sim.World.Defs.Factions.FirstOrDefault(f => f.Id == id)?.Name ?? id;

    private void StepFaction(int delta)
    {
        var n = _sim.World.Diplomacy.Factions.Count;
        _factionIndex = n == 0 ? 0 : ((_factionIndex + delta) % n + n) % n;
        _giftIndex = 0;
    }

    /// <summary>What can be given to the selected faction: coins, then the goods it wants, then the rest in data order.</summary>
    private List<string> GiftOptions()
    {
        var w = _sim.World;
        if (SelectedFaction is not { } f) return [];
        var wants = w.Defs.Factions.First(d => d.Id == f.Id).Wants;
        return [w.Defs.Trade.Currency, .. wants, .. w.Defs.Resources.Where(r => r.Price > 0 && !wants.Contains(r.Id)).Select(r => r.Id)];
    }

    private void StepGift(int delta)
    {
        var n = GiftOptions().Count;
        _giftIndex = n == 0 ? 0 : ((_giftIndex + delta) % n + n) % n;
    }

    private void Diplomacy(Func<Faction, IGameCommand?> make)
    {
        if (SelectedFaction is { } f && make(f) is { } command) _sim.Enqueue(command);
        _infoRefresh = 0;
    }

    private void Answer(int slot, bool accept)
    {
        if (slot >= _appeals.Count) return;
        var (id, isOffer) = _appeals[slot];
        _sim.Enqueue(isOffer ? new AnswerOfferCommand(id, accept) : new AnswerRequestCommand(id, accept));
        _infoRefresh = 0;
    }

    private static string AttitudeWord(double a) => a switch
    {
        <= -50 => "ворожнеча",
        < -15 => "неприязнь",
        < 15 => "байдужість",
        < 50 => "приязнь",
        _ => "дружба",
    };

    private void RefreshDiplomacy()
    {
        var w = _sim.World;
        var d = w.Defs.Diplomacy;
        if (SelectedFaction is not { } f)
        {
            _diplomacyBody.Text = "Сусідніх фракцій немає.";
            _appealsBody.Text = "";
            return;
        }
        var def = w.Defs.Factions.First(x => x.Id == f.Id);
        var text = new StringBuilder();
        text.AppendLine($"{def.Name} ({_factionIndex + 1}/{w.Diplomacy.Factions.Count}) — поселення {def.Settlement}");
        text.AppendLine(def.Description);
        text.AppendLine($"Ставлення: {f.Attitude:0} ({AttitudeWord(f.Attitude)})   " +
                        (f.Stance == Stance.War ? $"ВІЙНА з дня {f.StanceSince + 1}" : "мир"));
        var treaties = new List<string>();
        if (f.TradeAgreement) treaties.Add("торговий договір");
        if (f.Alliance) treaties.Add("союз");
        text.AppendLine("Договори: " + (treaties.Count > 0 ? string.Join(", ", treaties) : "немає"));
        text.AppendLine($"Населення {f.Population:0} · військо {f.Strength:0} · скарбниця {f.Wealth:0}");
        text.AppendLine("Хоче: " + string.Join(", ", def.Wants.Select(r => w.Defs.Resource(r).Name)));
        var parties = w.Diplomacy.Parties.Where(p => p.Faction == f.Id).ToList();
        text.AppendLine(parties.Count == 0 ? "На карті: нікого"
            : "На карті: " + string.Join("; ", parties.Select(p => $"{Units.PartyCaption(w, p).Split(" · ")[0].ToLowerInvariant()} ({p.Members.Count}) — {Units.PartyGoal(w, p)}")));
        if (f.AtWarWith is { } foeId) text.AppendLine($"Воює з: {FactionName(foeId)}");
        text.AppendLine("Стосунки: " + string.Join(", ", f.Relations.Select(kv => $"{FactionName(kv.Key)} {kv.Value:0}")) +
                        (f.AtWarWith is { } enemy ? $" — воює з «{FactionName(enemy)}»" : ""));
        if (GiftResource is { } gift)
        {
            var name = gift == w.Defs.Trade.Currency ? "Монети" : w.Defs.Resource(gift).Name;
            text.AppendLine($"Подарунок: {name} {GiftStep} (на складах {w.StockTotal(gift)}) → +{DiplomacyRules.GiftAttitude(w, f, gift, GiftStep):0.#}");
        }
        text.Append(f.Stance == Stance.War
            ? $"Мир коштує {DiplomacyRules.PeaceTribute(w, f)} монет."
            : $"Договір — від {d.TradeAgreementFrom:0}, союз — від {d.AllianceFrom:0}, допомога союзника — від {d.AidMinAttitude:0}.");
        _diplomacyBody.Text = text.ToString().Replace("\r\n", "\n");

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
            lines.Add($"{_appeals.Count}. {FactionName(r.Faction)}: " + (r.Kind == RequestKind.Goods
                ? $"просить {w.Defs.Resource(r.Resource!).Name} {r.Amount} (є {w.StockTotal(r.Resource!)}), до дня {r.Until + 1}"
                : $"просить підтримки проти «{FactionName(r.Against ?? "")}», до дня {r.Until + 1}"));
        }
        foreach (var o in w.Diplomacy.Offers.OrderBy(o => o.Id))
        {
            if (_appeals.Count >= AppealSlots) break;
            _appeals.Add((o.Id, true));
            lines.Add($"{_appeals.Count}. {FactionName(o.Faction)} пропонує " + o.Kind switch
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

    // ---------- Threats ----------

    /// <summary>Top-bar warning: enemies, fires and the sick.</summary>
    private void RefreshAlert()
    {
        var w = _sim.World;
        var parts = new List<string>();
        if (w.EnemyCount > 0)
            parts.Add("Вороги: " + string.Join(", ", w.Enemies.GroupBy(e => e.DefId).Select(g => $"{w.Defs.Enemy(g.Key).Name} ×{g.Count()}")));
        var fires = w.Buildings.Count(b => w.GetState(b.Id)!.Burning);
        if (fires > 0) parts.Add($"Пожежі: {fires}");
        var sick = w.Settlers.Count(s => s.Disease is not null);
        if (sick > 0) parts.Add($"Хворих: {sick}");
        _alert.Text = string.Join("   ", parts);
    }

    private void RefreshLog()
    {
        var w = _sim.World;
        var text = new StringBuilder();
        if (w.EventLog.Count == 0) text.AppendLine("Поки що нічого не сталося.");
        foreach (var e in Enumerable.Reverse(w.EventLog)) text.AppendLine($"День {e.Day + 1}: {e.Text}");
        if (!w.ThreatsEnabled) text.AppendLine("(Загрози вимкнено в даних.)");
        _logBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
    }

    private void StepSquad(int delta)
    {
        var n = _sim.World.Squads.Count;
        _squadIndex = n == 0 ? 0 : ((_squadIndex + delta) % n + n) % n;
    }

    private void SquadOrder(OrderKind kind)
    {
        if (SelectedSquad is not { } squad) { ShowMessage("Немає загонів — навчіть солдатів у казармі"); return; }
        if (kind is OrderKind.Move or OrderKind.Guard or OrderKind.Attack or OrderKind.Garrison) _tools.BeginSquadOrder(squad.Id, kind);
        else _sim.Enqueue(new SquadOrderCommand(squad.Id, kind));
        _infoRefresh = 0;
    }

    /// <summary>Opens the army panel on the squad of the selected soldier.</summary>
    private void ShowSelectedSquad()
    {
        if (_tools.SelectedSettler is not { } sid || _sim.World.GetSettler(sid)?.Soldier is not { } soldier) return;
        _squadIndex = Math.Max(0, _sim.World.Squads.Keys.ToList().IndexOf(soldier.Squad));
        if (!_militaryPanel.Visible) TogglePanel(_militaryPanel);
        else RefreshMilitary();
    }

    private void RefreshMilitary()
    {
        var w = _sim.World;
        var text = new StringBuilder();
        var barracks = w.Buildings.Count(b => w.Defs.Building(b.DefId).Barracks is not null && w.IsComplete(b.Id));
        var soldiers = w.Settlers.Count(s => s.IsSoldier);
        text.AppendLine($"Казарм: {barracks}, солдатів: {soldiers} з {w.SettlerCount} мешканців");
        if (w.Squads.Count == 0) text.AppendLine("Загонів немає. Виберіть збудовану казарму, щоб навчити солдатів.");
        _squadIndex = Math.Clamp(_squadIndex, 0, Math.Max(0, w.Squads.Count - 1));
        var i = 0;
        foreach (var squad in w.Squads.Values)
        {
            var members = squad.Members.Select(w.GetSettler).OfType<Settler>().ToList();
            var units = string.Join(", ", members.GroupBy(m => m.Soldier!.Unit).Select(g => $"{w.Defs.Unit(g.Key).Name} ×{g.Count()}"));
            var hp = members.Count == 0 ? 0 : members.Average(m => m.Health);
            text.AppendLine($"{(i == _squadIndex ? ">" : "  ")} {squad.Name}: {units}; здоров'я {hp * 100:0}%; наказ: {Units.Describe(squad.Order.Kind)}");
            i++;
        }
        if (SelectedSquad is { } selected)
        {
            var fighting = selected.Members.Select(w.GetSettler).OfType<Settler>().Count(m => m.Activity == SettlerActivity.Fighting);
            if (fighting > 0) text.AppendLine($"У бою: {fighting}");
        }
        text.AppendLine("Накази: Рух/Охорона — клацніть місце; Атака — ворога; У вежу — вежу.");
        var levyUnit = w.Defs.Military.LevyUnit;
        if (levyUnit.Length > 0)
        {
            var levies = w.Settlers.Count(s => s.Soldier?.Unit == levyUnit);
            var gear = string.Join(", ", w.Defs.Unit(levyUnit).Equipment.Select(kv => $"{w.Defs.Resource(kv.Key).Name.ToLowerInvariant()}: {w.StockTotal(kv.Key)}"));
            text.AppendLine($"Ополчення: {levies} (на складах {gear}). «До зброї!» — у біді озброїти всіх, «Відбій» — повернути до роботи.");
            Buttons["levy_disarm"].Disabled = levies == 0;
        }
        _militaryBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
        foreach (var key in new[] { "order_move", "order_guard", "order_attack", "order_hold", "order_retreat", "order_garrison", "order_none" })
            Buttons[key].Disabled = w.Squads.Count == 0;
    }

    private string CauseName(string cause)
    {
        var defs = _sim.World.Defs;
        if (cause == BuildingDestroyed.Fire) return "пожежа";
        if (cause == BuildingDestroyed.Decay) return "занепад";
        if (cause == BuildingDestroyed.Storm) return "буря";
        if (cause == DebugWreckBuildingCommand.Cause) return "налагодження";
        if (cause == ChangeConditionCommand.Cause) return "творчий інструмент";
        if (defs.Threats.Enemies.FirstOrDefault(e => e.Id == cause) is { } enemy) return enemy.Name.ToLowerInvariant();
        if (defs.Threats.Diseases.FirstOrDefault(d => d.Id == cause) is { } disease) return disease.Name.ToLowerInvariant();
        if (defs.TryGetNeedIndex(cause, out var need)) return "брак: " + defs.Needs[need].Name.ToLowerInvariant();
        return cause;
    }

    private string EventName(string id) => _sim.World.Defs.Threats.Events.FirstOrDefault(e => e.Id == id)?.Name ?? id;

    private PanelContainer SidePanel(string name)
    {
        var panel = new PanelContainer { Name = name, Visible = false };
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        panel.OffsetTop = 145;
        panel.OffsetLeft = 10;
        panel.OffsetRight = 470;
        AddChild(panel);
        _sidePanels.Add(panel);
        return panel;
    }

    // ---------- Weather (stage R10f) ----------

    private void RefreshWeather()
    {
        var w = _sim.World;
        Buttons["weather"].Text = WeatherReport.Short(w);
        _windArrow.Show(w.Climate.WindVector);
        if (!_weatherPanel.Visible) return;
        _weatherArrow.Show(w.Climate.WindVector);
        var effects = WeatherReport.Effects(w);
        _weatherNow.Text = string.Join("\n", WeatherReport.Now(w));
        _weatherEffects.Text = effects.Count > 0 ? string.Join("\n", effects) : "Погода зараз нічого не змінює.";
    }

    // ---------- Research ----------

    private void RefreshResearch()
    {
        var w = _sim.World;
        var r = w.Research;
        var schools = w.Buildings.Count(b => w.Defs.Building(b.DefId).Research is not null && w.IsComplete(b.Id));
        var text = new StringBuilder();
        text.AppendLine(schools == 0 ? "Немає школи — дослідження стоять." : $"Шкіл: {schools}");
        text.AppendLine(r.Current is { } cur
            ? $"Досліджується: {w.Defs.Tech(cur).Name} ({r.ProgressOf(cur):0}/{w.Defs.Tech(cur).Cost:0})"
            : "Нічого не досліджується — виберіть технологію.");
        _researchBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();

        foreach (var tech in w.Defs.Techs)
        {
            var key = "tech:" + tech.Id;
            if (!Buttons.TryGetValue(key, out var button))
            {
                var id = tech.Id;
                AddButton(_techButtons, key, "", () => { _sim.Enqueue(new SetResearchCommand(id)); _infoRefresh = 0; });
                button = Buttons[key];
                button.Alignment = HorizontalAlignment.Left;
            }
            var done = r.IsDone(tech.Id);
            var state = done ? "досліджено"
                : r.Current == tech.Id ? $"{r.ProgressOf(tech.Id):0}/{tech.Cost:0} — зараз"
                : w.CanResearch(tech.Id) ? $"{r.ProgressOf(tech.Id):0}/{tech.Cost:0}"
                : "потрібно: " + string.Join(", ", tech.Requires.Select(q => w.Defs.Tech(q).Name));
            button.Text = $"{tech.Name} [{state}]: {tech.Description}";
            button.Disabled = done || !w.CanResearch(tech.Id) || r.Current == tech.Id;
        }
    }

    // ---------- Trade ----------

    private List<ResourceDef> TradeGoods() => _sim.World.Defs.Resources.Where(r => r.Price > 0).ToList();

    /// <summary>Sets the order of the selected resource: a new mode and/or a changed amount.</summary>
    private void Order(TradeMode? mode, int amountDelta)
    {
        if (TradeResource is not { } res) return;
        var w = _sim.World;
        var current = w.TradeOrders.GetValueOrDefault(res);
        var newMode = mode ?? current?.Mode ?? TradeMode.None;
        if (newMode == TradeMode.None) { _sim.Enqueue(new SetTradeOrderCommand(res, TradeMode.None, 0)); return; }
        // A new order starts at today's stock: sell what comes on top of it, or buy a bit more.
        var amount = current is not null && mode is null ? current.Amount : current?.Amount ?? w.StockTotal(res);
        if (current is null && newMode == TradeMode.Buy) amount += TradeAmountStep;
        _sim.Enqueue(new SetTradeOrderCommand(res, newMode, Math.Max(0, amount + amountDelta)));
    }

    private void RefreshTrade()
    {
        var w = _sim.World;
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
        text.AppendLine("Товар: наказ · ми продаємо / купуємо за");
        var goods = TradeGoods();
        _tradeIndex = Math.Clamp(_tradeIndex, 0, goods.Count - 1);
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
            var buy = r.Price * trade.Markup * w.Market.Buy(r.Id);
            text.AppendLine($"{(i == _tradeIndex ? ">" : "  ")} {r.Name} ({w.StockTotal(r.Id)}): {order} · {sell:0.0} / {buy:0.0}");
        }
        _tradeBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
    }

    private void RefreshStats()
    {
        var w = _sim.World;
        var stats = w.Stats;
        var text = new StringBuilder();
        text.AppendLine($"Днів минуло: {w.Day}. Прибуло: {stats.TotalArrivals}, померло: {stats.TotalDeaths}");
        var last = stats.History.Count > 0 ? stats.History[^1] : null;
        if (last is not null)
            text.AppendLine($"Учора: населення {last.Population}, настрій {last.AverageMood * 100:0}%, здоров'я {last.AverageHealth * 100:0}%");
        text.AppendLine($"Ресурс: сьогодні +/−  ·  середнє за день +/− ({stats.History.Count} дн.)");
        foreach (var r in w.Defs.Resources)
        {
            var pt = stats.ProducedToday.GetValueOrDefault(r.Id);
            var ct = stats.ConsumedToday.GetValueOrDefault(r.Id);
            var pa = stats.AveragePerDay(r.Id, produced: true);
            var ca = stats.AveragePerDay(r.Id, produced: false);
            if (pt + ct == 0 && pa + ca == 0) continue;
            text.AppendLine($"  {r.Name}: +{pt} / −{ct}  ·  +{pa:0.#} / −{ca:0.#}");
        }
        _statsBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
    }

    // Rows shown by the last refresh: decided first, applied once at the end, so a row is never
    // hidden and shown again within a refresh (hiding a button drops a click being made on it).
    private bool _showRuinRow, _showRepairRow, _showConditionRow;

    private void RefreshInfo()
    {
        _showRuinRow = _showRepairRow = _showConditionRow = false;
        RefreshInfoPanel();
        _ruinButtons.Visible = _showRuinRow;
        _repairButtons.Visible = _showRepairRow;
        _conditionButtons.Visible = _showConditionRow;
        RefreshInside();
        var rooms = _tools.RoomsLikeSelected();
        _roomNav.Visible = rooms.Count > 1;
        if (_tools.Selected is { } room && _roomNav.Visible)
            _roomNavLabel.Text = $"{rooms.ToList().IndexOf(room) + 1} з {rooms.Count}";
    }

    private void RefreshInside()
    {
        var w = _sim.World;
        _inside.Clear();
        if (_tools.Selected is { } id && w.GetBuilding(id) is not null) _inside.AddRange(_tools.PeopleInside(id));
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

    private void RefreshInfoPanel()
    {
        var w = _sim.World;
        var defs = w.Defs;
        if (_tools.SelectedSettler is { } sid && w.GetSettler(sid) is { } s)
        {
            _infoTitle.Text = s.Name;
            var text = new StringBuilder();
            text.AppendLine($"Раса: {defs.Race(s.RaceId).Name}");
            text.AppendLine($"Зараз: {Units.Describe(s.Activity)}");
            if (BuildingName(_tools.InsideOf(sid)) is { } within) text.AppendLine($"Усередині: {within}");
            text.AppendLine($"Житло: {BuildingName(s.Home) ?? "немає"}");
            text.AppendLine($"Робота: {BuildingName(s.Workplace) ?? "різнороб (будівництво)"}");
            text.AppendLine($"Несе: {(s.HasCargo ? $"{defs.Resource(s.CargoResource!).Name} × {s.CargoAmount}" : "нічого")}");
            text.AppendLine($"Настрій: {s.Mood * 100:0}%   Здоров'я: {s.Health * 100:0}%   Працездатність: {s.Efficiency * 100:0}%");
            text.AppendLine($"Інструменти: {(s.HasTools ? $"є ({s.ToolLife / defs.Population.ToolLifetime * 100:0}%)" : "немає")}");
            if (s.Soldier is { } soldier)
            {
                var unit = defs.Unit(soldier.Unit);
                var squad = w.Squads.GetValueOrDefault(soldier.Squad);
                text.AppendLine($"Солдат: {unit.Name} (атака {unit.Attack:0}, захист {unit.Defense:0}, дальність {unit.Range:0.#} м)");
                text.AppendLine($"Загін: {squad?.Name ?? "—"}, наказ: {Units.Describe(squad?.Order.Kind ?? OrderKind.None)}");
            }
            text.AppendLine($"Сили: {s.Health * w.MaxHpOf(s):0}/{w.MaxHpOf(s):0}");
            if (s.Disease is { } disease) text.AppendLine($"Хворіє: {defs.Disease(disease).Name} (ще ≈{s.DiseaseLeft:0.#} дн.)");
            text.AppendLine("Потреби:");
            for (var i = 0; i < defs.Needs.Count; i++)
                text.AppendLine($"  {defs.Needs[i].Name}: {s.Needs[i] * 100:0}%{(s.Needs[i] <= 0 ? " !" : "")}");
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            ShowButtons(move: false, demolish: false, labour: false);
            Buttons["upgrade"].Visible = false;
            Buttons["crop_next"].Visible = false;
            _trainButtons.Visible = false;
            _soldierButtons.Visible = s.IsSoldier;
            _infoPanel.Visible = true;
            return;
        }

        if (_tools.SelectedParty is { } pid && w.Diplomacy.Parties.FirstOrDefault(p => p.Id == pid) is { } party)
        {
            var fdef = defs.Factions.First(x => x.Id == party.Faction);
            _infoTitle.Text = Units.PartyCaption(w, party);
            var text = new StringBuilder();
            text.AppendLine($"Фракція: {fdef.Name} ({(w.Diplomacy.Get(party.Faction)?.Stance == Settlement.Simulation.Diplomacy.Stance.War ? "війна" : "мир")})");
            text.AppendLine($"Раса: {defs.Race(fdef.Race).Name}");
            text.AppendLine($"Мета: {Units.PartyGoal(w, party)}");
            var unit = defs.Enemy(defs.Diplomacy.WarEnemy);
            text.AppendLine($"Склад: {party.Members.Count} × {unit.Name.ToLowerInvariant()} (втрачено {party.Lost})");
            text.AppendLine($"Сили: {party.Members.Sum(m => m.Hp):0}/{PartyRules.MaxHp(w, party.Faction) * party.Members.Count:0}");
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            ShowButtons(move: false, demolish: false, labour: false);
            Buttons["upgrade"].Visible = false;
            Buttons["crop_next"].Visible = false;
            _trainButtons.Visible = false;
            _soldierButtons.Visible = false;
            _infoPanel.Visible = true;
            return;
        }

        if (_tools.SelectedEnemy is { } eid && w.GetEnemy(eid) is { } enemy)
        {
            var def = defs.Enemy(enemy.DefId);
            _infoTitle.Text = def.Name;
            var text = new StringBuilder();
            text.AppendLine($"Сили: {enemy.Hp:0}/{w.EnemyMaxHp(enemy):0}");
            text.AppendLine($"Атака {w.EnemyAttack(enemy):0}, захист {def.Defense:0}");
            text.AppendLine(enemy.Leaving ? "Тікає з карти" : enemy.TargetSettler is not null ? "Нападає на мешканця"
                : enemy.TargetBuilding is { } tb ? $"Ціль: {BuildingName(tb)}" : "Шукає здобич");
            if (enemy.LootResource is { } loot && enemy.LootAmount > 0) text.AppendLine($"Несе: {defs.Resource(loot).Name} × {enemy.LootAmount}");
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            ShowButtons(move: false, demolish: false, labour: false);
            Buttons["upgrade"].Visible = false;
            Buttons["crop_next"].Visible = false;
            _trainButtons.Visible = false;
            _soldierButtons.Visible = false;
            _infoPanel.Visible = true;
            return;
        }

        if (_tools.Selected is { } ruinId && w.GetRuin(ruinId) is { } ruin)
        {
            DescribeRuin(ruin);
            return;
        }
        if (_tools.Selected is { } id && w.GetBuilding(id) is { } b && w.GetState(id) is { } state)
        {
            var def = defs.Building(b.DefId);
            string category = def.Category;
            foreach (var c in defs.Categories) if (c.Id == def.Category) category = c.Name;
            _infoTitle.Text = def.Name;
            var text = new StringBuilder();
            text.AppendLine($"Категорія: {category}");
            text.AppendLine($"Розмір: {def.Width:0.#} × {def.Depth:0.#} м, поворот {Mathf.RadToDeg(b.Rotation):0}°");

            if (state.Site is { } site)
            {
                text.AppendLine($"Будується: {site.Progress * 100:0}%");
                foreach (var (res, need) in site.Required)
                    text.AppendLine($"  {defs.Resource(res).Name}: {site.DeliveredAmount(res)}/{need}");
                text.AppendLine($"  Робота: {site.WorkDone:0}/{site.WorkRequired:0} с");
                if (state.Unreachable) text.AppendLine("Мешканці не можуть дійти до входу!");
            }
            else
            {
                DescribeLevel(text, b, def, state);
                if (state.Field is { } field) DescribeField(text, field);
                if (w.WorkersOf(id) > 0) DescribeWork(text, def, state);
                if (def.Farming is { } farming)
                {
                    var fields = w.Buildings.Where(o => w.GetState(o.Id)?.Field is not null && o.Position.DistanceTo(b.Position) <= farming.Radius).ToList();
                    text.AppendLine($"Полів у радіусі {farming.Radius:0} м: {fields.Count}" + (fields.Count == 0 ? " — поставте поля поруч!" : ""));
                }
                if (def.Research is { } research)
                    text.AppendLine($"Дослідження: {(w.Research.Current is { } t ? defs.Tech(t).Name : "не вибрано")} · {research.PointsPerCycle:0.#} оч. за {research.WorkTime:0} с роботи");
                if (def.TradePost) text.AppendLine("Сюди приходять каравани (панель «Торгівля»).");
                DescribeCondition(text, def, id, state);
                DescribeThreats(text, def, id, state);
                DescribeCombos(text, b, id);
                if (w.BedsOf(id) > 0)
                {
                    text.AppendLine($"Мешканці: {state.Residents.Count}/{w.BedsOf(id)}");
                    foreach (var rid in state.Residents) text.AppendLine($"  {w.GetSettler(rid)?.Name}");
                }
                foreach (var (need, value) in def.Services)
                    text.AppendLine($"Задовольняє: {NeedName(need)} +{value * 100:0}% за {def.ServiceTime:0} с");
                if (def.CoverageNeed is { } cov)
                    text.AppendLine($"Дає {NeedName(cov)} житлам у радіусі {def.CoverageRadius:0} м");
                if (state.Storage is { } storage)
                {
                    text.AppendLine($"Склад: {storage.Total}/{storage.Capacity}");
                    foreach (var r in defs.Resources)
                        if (storage.Amount(r.Id) > 0) text.AppendLine($"  {r.Name}: {storage.Amount(r.Id)}");
                }
            }
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            ShowButtons(move: state.Site is not null, demolish: true, labour: state.Site is null && w.WorkersOf(id) > 0);
            var upgrade = w.CheckUpgrade(id);
            Buttons["upgrade"].Visible = upgrade is UpgradeError.None or UpgradeError.Locked;
            Buttons["upgrade"].Disabled = upgrade != UpgradeError.None;
            Buttons["upgrade"].Text = $"Покращити до рів. {state.Level + 1}";
            Buttons["crop_next"].Visible = state.Field is not null && defs.Crops.Count > 1;
            Buttons["pause_building"].Text = state.Paused ? "Відновити" : "Пауза";
            _soldierButtons.Visible = false;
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
            _infoPanel.Visible = true;
            return;
        }
        _infoPanel.Visible = false;
    }

    /// <summary>Panel of a ruin (stage R9d): what it was, why it fell, clearing and restoring.</summary>
    private void DescribeRuin(Ruin ruin)
    {
        var w = _sim.World;
        var defs = w.Defs;
        var def = defs.Building(ruin.DefId);
        _infoTitle.Text = $"Руїна: {def.Name}";
        var text = new StringBuilder();
        if (def.Levels.Count > 0) text.AppendLine($"Рівень: {ruin.Level}");
        text.AppendLine($"Зруйновано на день {ruin.Day + 1}: {CauseName(ruin.Cause)}");
        text.AppendLine($"Прохідна, але рух через неї в {defs.Condition.RuinMoveCost:0.#} раза повільніший; будувати тут не можна.");
        var (full, work) = Settlement.Simulation.World.GameWorld.CostUpToLevel(def, ruin.Level);
        var salvage = string.Join(", ", full.Select(kv => (defs.Resource(kv.Key).Name, (int)Math.Floor(kv.Value * defs.Condition.ClearSalvageShare + 1e-9)))
            .Where(x => x.Item2 > 0).Select(x => $"{x.Name} {x.Item2}"));
        if (ruin.Clearing is { } clearing)
            text.AppendLine($"Розчищається: {clearing.WorkDone:0}/{clearing.WorkRequired:0} с роботи будівельників");
        else
            text.AppendLine($"Розчистити: {defs.Condition.ClearWorkShare * work:0} с роботи; повернеться {(salvage.Length > 0 ? salvage : "нічого")}");
        var (restore, restoreWork) = w.RestoreCostOf(ruin);
        text.AppendLine($"Відновити: {string.Join(", ", restore.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value}"))}, {restoreWork:0} с роботи " +
                        $"(нова коштувала б {string.Join(", ", full.Select(kv => $"{defs.Resource(kv.Key).Name} {kv.Value}"))})");
        _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
        ShowButtons(move: false, demolish: false, labour: false);
        foreach (var key in new[] { "upgrade", "crop_next" }) Buttons[key].Visible = false;
        _trainButtons.Visible = false;
        _soldierButtons.Visible = false;
        _showRuinRow = true;
        Buttons["ruin_clear"].Text = ruin.Clearing is null ? "Розчистити" : "Не розчищати";
        _infoPanel.Visible = true;
    }

    /// <summary>Condition, wear, soot and repair (stage R9e), all as the simulation has them.</summary>
    private void DescribeCondition(StringBuilder text, BuildingDef def, BuildingId id, BuildingState state)
    {
        var w = _sim.World;
        var settings = w.Defs.Condition;
        var condition = w.ConditionOf(id);
        var wears = w.Defs.WearDaysOf(def) > 0;
        var line = $"Стан: {Units.Describe(condition)}";
        if (wears) line += $", знос {state.Wear * 100:0}%";
        if (state.Scorch > 0) line += $", кіптява {state.Scorch * 100:0}%";
        text.AppendLine(line);
        if (condition == BuildingCondition.Damaged)
            text.AppendLine($"  Працює на {settings.DamagedWorkPenalty * 100:0}% повільніше й не бере участі в комбінаціях");
        if (wears && state.Wear >= 1 - 1e-9)
            text.AppendLine($"  Цілком зношена: занепадає ({settings.DecayPerDay * 100:0.#}% міцності на добу)");
        if (state.Repair is { } repair)
        {
            var started = repair.WorkDone > 0 || repair.Delivered.Values.Any(v => v > 0);
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}): {repair.Progress * 100:0}%" + (started ? "" : " — чекає будівельників"));
            foreach (var (res, need) in repair.Required)
                text.AppendLine($"  {w.Defs.Resource(res).Name}: {repair.DeliveredAmount(res)}/{need}");
            text.AppendLine($"  Робота: {repair.WorkDone:0}/{repair.WorkRequired:0} с");
        }
        else if (state.RepairPriority == RepairPriority.Off)
            text.AppendLine("Ремонт вимкнено: будівля старітиме й зрештою стане руїною");
        else if (wears || def.Hp > 0)
            text.AppendLine($"Ремонт ({Units.Describe(state.RepairPriority)}) почнеться при зносі {settings.RepairAtWear * 100:0}%"
                + (def.Hp > 0 ? $" або міцності нижче {settings.RepairBelowHp * 100:0}%" : ""));
    }

    private void DescribeThreats(StringBuilder text, BuildingDef def, BuildingId id, BuildingState state)
    {
        var w = _sim.World;
        if (state.Hp < def.Hp) text.AppendLine($"Міцність: {state.Hp:0}/{def.Hp:0}");
        if (state.Burning) text.AppendLine($"ГОРИТЬ! Сила вогню {state.Fire * 100:0}%");
        if (def.Defense is { } defense)
        {
            text.AppendLine($"Гарнізон: {state.Garrison.Count}/{defense.Garrison}, дальність {defense.Range:0} м, " +
                            $"шкода {defense.Damage:0} за постріл на кожного солдата");
            foreach (var sid in state.Garrison) text.AppendLine($"  {w.GetSettler(sid)?.Name}");
        }
        if (def.Barracks is not null)
        {
            var squads = w.Squads.Values.Where(q => q.Home == id).ToList();
            text.AppendLine(squads.Count == 0 ? "Солдатів ще немає. Навчити:" : "Загони: " + string.Join(", ", squads.Select(q => $"{q.Name} ({q.Members.Count})")) + ". Навчити:");
            foreach (var unit in w.Defs.Units.Where(u => def.Barracks.Units.Contains(u.Id)))
            {
                var equipment = unit.Equipment.Count == 0 ? "без спорядження"
                    : string.Join(", ", unit.Equipment.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value} (є {w.StockTotal(kv.Key)})"));
                text.AppendLine($"  {unit.Name}: {equipment}");
            }
        }
        if (def.Healing is not null)
        {
            var sick = w.Settlers.Count(s => s.Disease is not null);
            text.AppendLine(state.Workers.Count > 0 ? $"Лікує хворих (хворих зараз: {sick})" : "Немає травниці — ніхто не лікує");
        }
        if (def.Wall) text.AppendLine("Вороги не пройдуть, доки не зруйнують.");
        if (def.Gate) text.AppendLine("Мешканці проходять, вороги — ні.");
    }

    private void DescribeLevel(StringBuilder text, Building b, BuildingDef def, BuildingState state)
    {
        var w = _sim.World;
        if (def.Levels.Count == 0) return;
        text.AppendLine($"Рівень: {state.Level} з {def.Levels.Count + 1}" + (w.WorkSpeedOf(b.Id) > 1 ? $" (швидкість роботи ×{w.WorkSpeedOf(b.Id):0.##})" : ""));
        if (state.Upgrade is { } up)
        {
            text.AppendLine($"Покращення будується: {up.Progress * 100:0}%");
            foreach (var (res, need) in up.Required)
                text.AppendLine($"  {w.Defs.Resource(res).Name}: {up.DeliveredAmount(res)}/{need}");
        }
        else if (w.NextLevel(b.DefId, state.Level) is { } next)
        {
            var cost = string.Join(", ", next.Cost.Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}"));
            var gain = new List<string>();
            if (next.Beds is { } beds) gain.Add($"місць {beds}");
            if (next.Workers is { } workers) gain.Add($"робітників {workers}");
            if (next.StorageCapacity is { } cap) gain.Add($"склад {cap}");
            if (next.WorkSpeed > 1) gain.Add($"швидкість ×{next.WorkSpeed:0.##}");
            text.AppendLine($"Рівень {state.Level + 1}: {string.Join(", ", gain)}; ціна: {cost}");
            if (!w.Research.IsDone(next.RequiresTech)) text.AppendLine($"  Потрібна технологія: {w.Defs.Tech(next.RequiresTech!).Name}");
        }
    }

    private void DescribeField(StringBuilder text, FieldState field)
    {
        var defs = _sim.World.Defs;
        text.AppendLine($"Культура: {defs.Crop(field.Crop).Name} (сіють: {string.Join(", ", defs.Crop(field.Crop).SowSeasons.Select(s => defs.Seasons.First(x => x.Id == s).Name.ToLowerInvariant()))})");
        text.AppendLine($"Стан: {Units.Describe(field.Stage)}" + (field.Growing is { } g && g != field.Crop ? $" ({defs.Crop(g).Name})" : ""));
        text.AppendLine($"Родючість ґрунту: {field.Fertility * 100:0}%");
        if (field.Stage == FieldStage.Growing)
        {
            var crop = defs.Crop(field.Growing!);
            text.AppendLine($"Ріст: {field.Growth * 100:0}%   Здоров'я посівів: {field.Health * 100:0}%");
            text.AppendLine($"Очікуваний урожай: {field.ExpectedYield(crop.YieldPer100M2)} {defs.Resource(crop.Resource).Name}");
        }
        if (field.Stage == FieldStage.Ripe) text.AppendLine($"Залишилось зібрати: {field.Remaining} (здоров'я {field.Health * 100:0}%)");
        if (_sim.World.CropDamagePerDay > 0 && field.Stage != FieldStage.Fallow)
            text.AppendLine($"Погода шкодить посівам: −{_sim.World.CropDamagePerDay * 100:0}% за день");
    }

    private void NextCrop()
    {
        if (_tools.Selected is not { } id || _sim.World.GetState(id)?.Field is not { } field) return;
        var crops = _sim.World.Defs.Crops;
        var i = crops.ToList().FindIndex(c => c.Id == field.Crop);
        _sim.Enqueue(new SetFieldCropCommand(id, crops[(i + 1) % crops.Count].Id));
        _infoRefresh = 0;
    }

    private void DescribeWork(StringBuilder text, BuildingDef def, BuildingState state)
    {
        var w = _sim.World;
        var defs = w.Defs;
        text.AppendLine($"Працівники: {state.Workers.Count}/{state.WorkerLimit} (місць {w.WorkersOf(_tools.Selected!.Value)})");
        foreach (var wid in state.Workers) text.AppendLine($"  {w.GetSettler(wid)?.Name}");
        text.AppendLine($"Стан: {Units.Describe(state.Status)}");
        text.AppendLine($"Пріоритет: {state.Priority}/{BuildingState.MaxPriority}");
        if (def.Harvest is { } h)
            text.AppendLine($"Видобуток: {defs.Resource(h.Resource).Name}, радіус {h.Radius:0} м");
        if (defs.RecipeFor(def.Id) is { } recipe)
        {
            var inputs = recipe.Inputs.Count == 0 ? "—" : string.Join(" + ", recipe.Inputs.Select(kv => $"{kv.Value} {defs.Resource(kv.Key).Name}"));
            var outputs = string.Join(" + ", recipe.Outputs.Select(kv => $"{kv.Value} {defs.Resource(kv.Key).Name}"));
            text.AppendLine($"Рецепт: {inputs} → {outputs} ({recipe.WorkTime:0} с)");
            if (state.Input is { } input) text.AppendLine($"  Сировина: {Contents(input)}");
            if (state.Output is { } output) text.AppendLine($"  Вироби: {Contents(output)}");
        }
        if (def.ToolsRequired) text.AppendLine("Потрібні інструменти");
        var products = string.Join(", ", w.ProductsOf(def).Select(r => $"{defs.Resource(r).Name} {w.StockTotal(r)}"));
        text.AppendLine($"Ліміт запасу: {(state.StockLimit is { } l ? l.ToString() : "без ліміту")} (на складах: {products})");
        if (state.Paused) text.AppendLine("ПРИЗУПИНЕНО");
    }

    private string Contents(Settlement.Simulation.Resources.Stockpile pile)
    {
        var items = pile.Contents.Select(kv => $"{_sim.World.Defs.Resource(kv.Key).Name} {kv.Value}").ToList();
        return items.Count == 0 ? "порожньо" : string.Join(", ", items);
    }

    private string NeedName(string needId)
    {
        var defs = _sim.World.Defs;
        return defs.TryGetNeedIndex(needId, out var i) ? defs.Needs[i].Name.ToLowerInvariant() : needId;
    }

    private void ShowButtons(bool move, bool demolish, bool labour)
    {
        Buttons["move"].Visible = move; // only unfinished sites can be moved
        Buttons["demolish_selected"].Visible = demolish;
        foreach (var key in new[] { "prio_down", "prio_up", "workers_down", "workers_up", "limit_down", "limit_up", "pause_building" })
            Buttons[key].Visible = labour;
    }

    private string? BuildingName(BuildingId? id) =>
        id is { } v && _sim.World.GetBuilding(v) is { } b ? _sim.World.Defs.Building(b.DefId).Name : null;

    private static Label AddLabel(Container parent, string text, float minWidth)
    {
        var label = new Label { Text = text, CustomMinimumSize = new Vector2(minWidth, 0), VerticalAlignment = VerticalAlignment.Center };
        parent.AddChild(label);
        return label;
    }

    private void AddButton(Container parent, string key, string text, Action onPressed)
    {
        var button = new Button { Text = text, Name = key.Replace(':', '_'), FocusMode = Control.FocusModeEnum.None };
        if (key.StartsWith("cat:")) button.ToggleMode = true;
        button.Pressed += onPressed;
        parent.AddChild(button);
        Buttons[key] = button;
    }
}
