using Godot;
using Settlement.Game.Controls;
using Settlement.Game.UI.Panels;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;

namespace Settlement.Game.UI;

/// <summary>
/// The game's interface: owns the panels (UI/Panels), binds them to each new game, refreshes them a
/// few times a second and passes requests between them. Panels read the state and act through the
/// tools, the clock or simulation commands.
/// </summary>
public partial class Hud : CanvasLayer
{
    private const double RefreshEvery = 0.2;

    private HudShell _shell = null!;
    private readonly List<HudPanel> _panels = [];
    /// <summary>The panels on the left by the key of their button; one is open at a time.</summary>
    private readonly Dictionary<string, SidePanel> _side = new();
    private readonly List<IDisposable> _subscriptions = [];

    private TopBar _top = null!;
    private BuildBar _build = null!;
    private ConfirmPanel _confirm = null!;
    private SelectionPanel _selection = null!;
    private StatsPanel _stats = null!;
    private ResearchPanel _research = null!;
    private TradePanel _trade = null!;
    private MilitaryPanel _military = null!;
    private LogPanel _log = null!;
    private CombosPanel _combos = null!;
    private WeatherPanel _weather = null!;
    private CreativePanel _creative = null!;
    private DiplomacyPanel _diplomacy = null!;
    private HelpPanel _help = null!;
    private DebugPanel _debug = null!;
    private Label _status = null!;
    private double _statusTimeLeft;
    private double _refreshIn;
    private float _night = -1;

    /// <summary>Theme and icons; set before the HUD enters the tree.</summary>
    public required UiArt Art { get; init; }
    /// <summary>How deep the night is, 0..1: the light panels darken a little with it.</summary>
    public Func<double> Night { get; set; } = () => 0;
    /// <summary>Brightness of the panels now (1 = by day).</summary>
    public float PanelLight => _top.Modulate.G;

    public event Action? NewMapRequested;
    public event Action? MenuRequested;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons => _shell.Buttons;

    // What the automated test reads.
    public Label StatusLabel => _status;
    public PanelContainer TopBar => _top;
    public PanelContainer BuildBar => _build;
    public PanelContainer HelpPanel => _help;
    public Label StoreLabel => _top.Store;
    /// <summary>The number shown at a resource's icon, its hint, and whether it is marked as running out.</summary>
    public (string Text, string Hint, bool Scarce) Stock(string resource) => _top.Stock(resource);
    public Label SummaryLabel => _top.Summary;
    public Label TimeLabel => _top.Time;
    public Label AlertLabel => _top.Alert;
    public WindArrow WindArrow => _top.WindArrow;
    public string? OpenCategory => _build.OpenCategory;
    /// <summary>The line under the building buttons.</summary>
    public string ModeText => _build.ModeText;
    public PanelContainer InfoPanel => _selection;
    public Label InfoTitle => _selection.TitleLabel;
    public Label InfoBody => _selection.Body;
    public string InfoText => _selection.Body.Text;
    public PanelContainer StatsPanel => _stats;
    public Label StatsBody => _stats.Body;
    public PanelContainer ResearchPanel => _research;
    public Label ResearchBody => _research.Body;
    public PanelContainer TradePanel => _trade;
    public Label TradeBody => _trade.Body;
    public string? TradeResource => _trade.Resource;
    public PanelContainer MilitaryPanel => _military;
    public Label MilitaryBody => _military.Body;
    public Squad? SelectedSquad => _military.Selected;
    public PanelContainer LogPanel => _log;
    public Label LogBody => _log.Body;
    public PanelContainer CombosPanel => _combos;
    public string CombosText => _combos.Body.Text;
    public PanelContainer WeatherPanel => _weather;
    public string WeatherText => _weather.Text;
    public PanelContainer CreativePanel => _creative;
    public Label CreativeBody => _creative.Body;
    public string CreativeResource => _creative.Resource;
    public PanelContainer DiplomacyPanel => _diplomacy;
    public Label DiplomacyBody => _diplomacy.Body;
    public Label AppealsBody => _diplomacy.AppealsBody;
    public Faction? SelectedFaction => _diplomacy.Selected;
    public string? GiftResource => _diplomacy.GiftResource;
    public IReadOnlyList<(int Id, bool IsOffer)> Appeals => _diplomacy.Appeals;
    public PanelContainer ConfirmPanel => _confirm;
    public Label ConfirmText => _confirm.Text;
    public PanelContainer DebugPanel => _debug;

    public override void _Ready()
    {
        Layer = 2; // over the rain and snow (WeatherView, layer 1)
        _shell = new HudShell(Art);
        _shell.Message += ShowMessage;
        _shell.RefreshRequested += () => _refreshIn = 0;

        _top = Add(new TopBar());
        _top.PanelRequested += key => Toggle(_side[key]);
        _top.NewMapRequested += () => NewMapRequested?.Invoke();
        _top.MenuRequested += () => MenuRequested?.Invoke();
        _build = Add(new BuildBar());
        AddStatusLine();
        _build.Resized += PlaceStatusLine;
        PlaceStatusLine();
        _confirm = Add(new ConfirmPanel());
        _selection = Add(new SelectionPanel());
        _selection.SquadRequested += ShowSquad;
        _stats = AddSide("stats", new StatsPanel());
        _research = AddSide("research", new ResearchPanel());
        _trade = AddSide("trade", new TradePanel());
        _military = AddSide("military", new MilitaryPanel());
        _log = AddSide("log", new LogPanel());
        _combos = AddSide("combos", new CombosPanel());
        _weather = AddSide("weather", new WeatherPanel());
        _creative = AddSide("creative", new CreativePanel());
        _diplomacy = AddSide("diplomacy", new DiplomacyPanel());
        _help = AddSide("help", new HelpPanel());
        _debug = Add(new DebugPanel());
        _top.Resized += PlaceUnderTopBar;
        PlaceUnderTopBar();
    }

    private T Add<T>(T panel) where T : HudPanel
    {
        panel.Attach(_shell);
        AddChild(panel);
        _panels.Add(panel);
        return panel;
    }

    private T AddSide<T>(string key, T panel) where T : SidePanel
    {
        _side[key] = panel;
        return Add(panel);
    }

    private void AddStatusLine()
    {
        _status = new Label { Name = "Status", HorizontalAlignment = HorizontalAlignment.Center };
        _status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        _status.GrowHorizontal = Control.GrowDirection.Both;
        _status.AddThemeColorOverride("font_color", Art.Accent.Lightened(0.3f));
        _status.AddThemeColorOverride("font_outline_color", Colors.Black);
        _status.AddThemeConstantOverride("outline_size", 4);
        _status.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_status);
    }

    public void Bind(GameSimulation sim, ToolController tools)
    {
        if (_shell.Tools is { } old)
        {
            old.StateChanged -= RefreshTools;
            old.Message -= ShowMessage;
            old.OutpostClicked -= ShowFaction;
            old.PartyAttackRequested -= _confirm.Ask;
        }
        _shell.Bind(sim, tools);
        tools.StateChanged += RefreshTools;
        tools.Message += ShowMessage;
        tools.OutpostClicked += ShowFaction;
        tools.PartyAttackRequested += _confirm.Ask;
        SubscribeMessages(sim);
        foreach (var panel in _panels) panel.Bind();
        foreach (var panel in _side.Values) panel.Visible = false;
        RefreshTools();
    }

    /// <summary>Events of the simulation told in the status line.</summary>
    private void SubscribeMessages(GameSimulation sim)
    {
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _subscriptions.Add(sim.Events.Subscribe<ThreatStarted>(e => ShowMessage(e.Text, 6)));
        _subscriptions.Add(sim.Events.Subscribe<RaidEnded>(_ => ShowMessage(sim.World.EventLog.LastOrDefault()?.Text ?? "", 6)));
        _subscriptions.Add(sim.Events.Subscribe<BuildingDestroyed>(e =>
            ShowMessage($"Знищено: {sim.World.Defs.Building(e.DefId).Name} ({Names.Cause(sim.World, e.Cause)})", 5)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerDied>(e => ShowMessage($"Помер(ла) {e.Name}: {Names.Cause(sim.World, e.Cause)}", 5)));
        _subscriptions.Add(sim.Events.Subscribe<LevyChanged>(e =>
            ShowMessage(e.Count > 0 ? $"До зброї! Озброєно мешканців: {e.Count}" : "Відбій: ополченці повернули списи на склад", 4)));
        _subscriptions.Add(sim.Events.Subscribe<ThreatImpossible>(e => ShowMessage($"Подія «{Names.Event(sim.World, e.EventId)}» зараз неможлива", 4)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerRemoved>(_ => _refreshIn = 0));
        _subscriptions.Add(sim.Events.Subscribe<DiplomacyChanged>(_ => _refreshIn = 0));
        _subscriptions.Add(sim.Events.Subscribe<WarDeclared>(e =>
            ShowMessage(e.ByPlayer ? $"Війну оголошено: {Names.Faction(sim.World, e.Faction)}" : $"{Names.Faction(sim.World, e.Faction)} оголошує вам війну!", 6)));
        _subscriptions.Add(sim.Events.Subscribe<PeaceMade>(e => ShowMessage($"Мир: {Names.Faction(sim.World, e.Faction)}", 5)));
        _subscriptions.Add(sim.Events.Subscribe<RequestReceived>(_ => ShowMessage("Нове звернення (Дипломатія)", 4)));
        _subscriptions.Add(sim.Events.Subscribe<OfferReceived>(_ => ShowMessage("Нова пропозиція (Дипломатія)", 4)));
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
        if (_shell.Sim is null || !@event.IsActionPressed(InputActions.DebugPanel)) return;
        _debug.Visible = !_debug.Visible;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_shell.Sim is null) return;
        DarkenByNight();
        _refreshIn -= delta;
        if (_refreshIn <= 0)
        {
            _refreshIn = RefreshEvery;
            _top.Refresh();
            _selection.Refresh();
            RefreshSide();
            _build.Refresh();
        }

        if (_statusTimeLeft > 0)
        {
            _statusTimeLeft -= delta;
            if (_statusTimeLeft <= 0) _status.Text = "";
        }
    }

    /// <summary>The top bar grows when the window is narrow: the panels start below it.</summary>
    private void PlaceUnderTopBar()
    {
        var y = _top.Size.Y + 8;
        foreach (var panel in _side.Values) panel.OffsetTop = y;
        _selection.OffsetTop = y;
    }

    /// <summary>Messages stand just above the building bar, whatever its height.</summary>
    private void PlaceStatusLine()
    {
        var y = -_build.Size.Y - 8;
        _status.OffsetTop = y - 30;
        _status.OffsetBottom = y;
    }

    private void DarkenByNight()
    {
        var night = (float)Math.Clamp(Night(), 0, 1);
        if (Mathf.Abs(night - _night) < 0.01f) return;
        _night = night;
        var k = Mathf.Lerp(1, (float)Art.Look.Night, night);
        foreach (var panel in _panels) panel.Modulate = new Color(k, k, k);
    }

    private void RefreshTools()
    {
        _build.ShowMode();
        _selection.Refresh();
    }

    private void RefreshSide()
    {
        foreach (var panel in _side.Values)
            if (panel.Visible) panel.Refresh();
    }

    /// <summary>Opens or closes a side panel; the others close.</summary>
    private void Toggle(SidePanel panel)
    {
        var open = !panel.Visible;
        foreach (var p in _side.Values) p.Visible = false;
        panel.Visible = open;
        RefreshSide();
    }

    private void Open(SidePanel panel)
    {
        if (!panel.Visible) Toggle(panel);
        else panel.Refresh();
    }

    /// <summary>Opens the diplomacy panel on a faction (a click on its camp).</summary>
    private void ShowFaction(string factionId)
    {
        if (_diplomacy.Select(factionId)) Open(_diplomacy);
    }

    /// <summary>Opens the army panel on a squad.</summary>
    private void ShowSquad(int squad)
    {
        _military.Select(squad);
        Open(_military);
    }
}
