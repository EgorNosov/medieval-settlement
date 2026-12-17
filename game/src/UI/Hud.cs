using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Settlement.Core.Defs;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>
/// Placeholder interface built in code: top bar (date, speed, settlement summary, stock),
/// build bar with category tabs, selected-object panel, statistics panel and a status line.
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
    private Label _infoTitle = null!;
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
    private string? _category;
    private double _statusTimeLeft;
    private double _infoRefresh;

    public event Action? NewMapRequested;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();

    public Label StatusLabel => _status;
    public Label ResourcesLabel => _resources;
    public Label SummaryLabel => _summary;
    public Label TimeLabel => _time;
    public Label InfoBody => _infoBody;
    public PanelContainer InfoPanel => _infoPanel;
    public PanelContainer StatsPanel => _statsPanel;
    public Label StatsBody => _statsBody;
    public PanelContainer ResearchPanel => _researchPanel;
    public Label ResearchBody => _researchBody;
    public PanelContainer TradePanel => _tradePanel;
    public Label TradeBody => _tradeBody;
    /// <summary>Resource the trade panel's order buttons act on.</summary>
    public string? TradeResource => TradeGoods().ElementAtOrDefault(_tradeIndex)?.Id;
    /// <summary>Category whose building buttons are shown.</summary>
    public string? OpenCategory => _category;

    public override void _Ready()
    {
        // ----- Top bar: controls and summary, then the stock line -----
        var top = new PanelContainer { Name = "TopBar" };
        top.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        AddChild(top);
        var topCol = new VBoxContainer();
        topCol.AddThemeConstantOverride("separation", 0);
        top.AddChild(topCol);
        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 12);
        topCol.AddChild(topRow);

        _time = AddLabel(topRow, "", 380);
        _speed = AddLabel(topRow, "", 110);
        AddButton(topRow, "pause", "Пауза", () => _sim.Clock.TogglePause());
        AddButton(topRow, "speed1", "×1", () => SetSpeed(1));
        AddButton(topRow, "speed2", "×2", () => SetSpeed(2));
        AddButton(topRow, "speed3", "×3", () => SetSpeed(3));
        topRow.AddChild(new VSeparator());
        _summary = AddLabel(topRow, "", 0);
        _summary.Name = "Summary";
        topRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        _seed = AddLabel(topRow, "", 0);
        AddButton(topRow, "research", "Дослідження", () => TogglePanel(_researchPanel));
        AddButton(topRow, "trade", "Торгівля", () => TogglePanel(_tradePanel));
        AddButton(topRow, "stats", "Статистика", ToggleStats);
        AddButton(topRow, "newmap", "Нова карта", () => NewMapRequested?.Invoke());

        _resources = AddLabel(topCol, "", 0);
        _resources.Name = "Resources";
        _resources.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _resources.AddThemeFontSizeOverride("font_size", 13);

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

        // ----- Selected object panel -----
        _infoPanel = new PanelContainer { Name = "InfoPanel", Visible = false };
        _infoPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _infoPanel.OffsetTop = 80;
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

        // ----- Statistics panel -----
        _statsPanel = new PanelContainer { Name = "StatsPanel", Visible = false };
        _statsPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        _statsPanel.OffsetTop = 120;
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

        // ----- Controls help -----
        var help = new Label
        {
            Name = "Help",
            Text = "WASD/стрілки, середня кнопка — камера · коліщатко — масштаб · Q/E — поворот\n" +
                   "ЛКМ — дія · ПКМ/Esc — скасувати · R — дорога · X — знесення · Пробіл — пауза · 1/2/3 — швидкість",
        };
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        help.OffsetTop = 74;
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
        }
        _sim = sim;
        _tools = tools;
        _tools.StateChanged += RefreshTools;
        _tools.Message += ShowMessage;

        foreach (var child in _categoryTabs.GetChildren()) child.QueueFree();
        foreach (var child in _techButtons.GetChildren()) child.QueueFree();
        foreach (var key in Buttons.Keys.ToList())
            if (key.StartsWith("cat:") || key.StartsWith("tool:") || key.StartsWith("tech:")) Buttons.Remove(key);
        _tradeIndex = 0;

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
        _seed.Text = $"Seed: {sim.World.Seed}";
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
            AddButton(_buildButtons, "build:" + id, def.Name, () => _tools.BeginPlacing(id));
        }
        foreach (var (key, button) in Buttons)
            if (key.StartsWith("cat:")) button.ButtonPressed = key == "cat:" + categoryId;
        RefreshBuildLocks();
    }

    public void ShowMessage(string text)
    {
        _status.Text = text;
        _statusTimeLeft = 3.0;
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

    /// <summary>"Рік 1, Весна, день 3/12, 14:20 · Дощ": the clock is the share of the day mapped onto 24 hours.</summary>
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
        return $"Рік {day / cal.DaysPerYear + 1}, {season.Name}, день {dayOfYear - seasonStart + 1}/{season.Days}, " +
               $"{minutes / 60:00}:{minutes % 60:00} · {_sim.World.Weather.Name}";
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

    /// <summary>Opens one of the left-side panels (statistics, research, trade) and closes the others.</summary>
    private void TogglePanel(PanelContainer panel)
    {
        var open = !panel.Visible;
        foreach (var p in new[] { _statsPanel, _researchPanel, _tradePanel }) p.Visible = false;
        panel.Visible = open;
        if (open) RefreshPanels();
    }

    private void RefreshPanels()
    {
        if (_statsPanel.Visible) RefreshStats();
        if (_researchPanel.Visible) RefreshResearch();
        if (_tradePanel.Visible) RefreshTrade();
    }

    private PanelContainer SidePanel(string name)
    {
        var panel = new PanelContainer { Name = name, Visible = false };
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        panel.OffsetTop = 120;
        panel.OffsetLeft = 10;
        panel.OffsetRight = 470;
        AddChild(panel);
        return panel;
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

    private void RefreshInfo()
    {
        var w = _sim.World;
        var defs = w.Defs;
        if (_tools.SelectedSettler is { } sid && w.GetSettler(sid) is { } s)
        {
            _infoTitle.Text = s.Name;
            var text = new StringBuilder();
            text.AppendLine($"Раса: {defs.Race(s.RaceId).Name}");
            text.AppendLine($"Зараз: {Units.Describe(s.Activity)}");
            text.AppendLine($"Житло: {BuildingName(s.Home) ?? "немає"}");
            text.AppendLine($"Робота: {BuildingName(s.Workplace) ?? "різнороб (будівництво)"}");
            text.AppendLine($"Несе: {(s.HasCargo ? $"{defs.Resource(s.CargoResource!).Name} × {s.CargoAmount}" : "нічого")}");
            text.AppendLine($"Настрій: {s.Mood * 100:0}%   Здоров'я: {s.Health * 100:0}%   Працездатність: {s.Efficiency * 100:0}%");
            text.AppendLine($"Інструменти: {(s.HasTools ? $"є ({s.ToolLife / defs.Population.ToolLifetime * 100:0}%)" : "немає")}");
            text.AppendLine("Потреби:");
            for (var i = 0; i < defs.Needs.Count; i++)
                text.AppendLine($"  {defs.Needs[i].Name}: {s.Needs[i] * 100:0}%{(s.Needs[i] <= 0 ? " !" : "")}");
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            ShowButtons(move: false, demolish: false, labour: false);
            Buttons["upgrade"].Visible = false;
            Buttons["crop_next"].Visible = false;
            _infoPanel.Visible = true;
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
            _infoPanel.Visible = true;
            return;
        }
        _infoPanel.Visible = false;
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
