using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Controls;
using Settlement.Game.UI.Panels;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Military;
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
    /// <summary>The side panel the player has open; hidden while there is no room for it.</summary>
    private SidePanel? _open;
    /// <summary>The side panel was opened after the present selection was made.</summary>
    private bool _sideNewer;
    private object? _selected;
    private readonly List<IDisposable> _subscriptions = [];

    private TopBar _top = null!;
    private BuildBar _build = null!;
    private ConfirmPanel _confirm = null!;
    private SelectionPanel _selection = null!;
    private PinnedPanel _pinned = null!;
    private FeedPanel _feed = null!;
    private MapPanel _map = null!;
    private HistoryReader? _history;
    private AlarmCamera _alarms = null!;
    private ThreatArrows _arrows = null!;
    private ResourcePanel _resource = null!;
    private StatsPanel _stats = null!;
    private ResearchPanel _research = null!;
    private TradePanel _trade = null!;
    private MilitaryPanel _military = null!;
    private LogPanel _log = null!;
    private YearPanel _years = null!;
    /// <summary>The year it was when last looked.</summary>
    private int _year;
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
    /// <summary>The player wants the small map shown or hidden.</summary>
    public event Action? MinimapToggled;
    /// <summary>A raid or a fire the camera should turn to (only with <see cref="FollowAlarms"/>).</summary>
    public event Action<Vec2>? AlarmRaised;
    /// <summary>A line the player should not miss came into the messages.</summary>
    public event Action? ImportantNews;

    public bool FollowAlarms { get; set; }
    public bool MinimapShown
    {
        get => _map.MapShown;
        set => _map.MapShown = value;
    }
    public MapPanel Map => _map;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons => _shell.Buttons;

    // What the automated test reads.
    public ThreatArrows ThreatArrows => _arrows;
    public Label StatusLabel => _status;
    public PanelContainer TopBar => _top;
    public PanelContainer BuildBar => _build;
    public PanelContainer HelpPanel => _help;
    public Label StoreLabel => _top.Store;
    /// <summary>The number shown at a resource's icon, its hint, and whether it is marked as running out.</summary>
    public (string Text, string Hint, bool Scarce, int Trend) Stock(string resource) => _top.Stock(resource);
    public Label SummaryLabel => _top.Summary;
    public Label TimeLabel => _top.Time;
    public Label AlertLabel => _top.Alert;
    public WindArrow WindArrow => _top.WindArrow;
    public string? OpenCategory => _build.OpenCategory;
    /// <summary>The line under the building buttons.</summary>
    public string ModeText => _build.ModeText;
    public PanelContainer InfoPanel => _selection;
    public Label InfoTitle => _selection.TitleLabel;
    /// <summary>All words of the selection panel, folded sections too.</summary>
    public string InfoText => _selection.Info?.AllText ?? "";
    /// <summary>Height of all words of the selection panel, scrolled out of sight or not.</summary>
    public float InfoWordsHeight => _selection.WordsHeight;
    public PinnedPanel Pinned => _pinned;
    public FeedPanel Feed => _feed;
    public ResourcePanel ResourcePanel => _resource;
    public string FeedText => string.Join("\n", _feed.Feed.Items.Select(m => m.Text));
    public IEnumerable<Control> OpenPanels => _panels.Where(p => p.Visible && p is SidePanel or SelectionPanel or PinnedPanel or FeedPanel or MapPanel or Panels.TopBar or Panels.BuildBar);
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
    public string LogText => _log.Text;
    public IReadOnlyList<LogEntry?> LogShown => _log.Shown;
    public YearPanel YearPanel => _years;
    public PanelContainer CombosPanel => _combos;
    public string CombosText => _combos.Body.Text;
    public PanelContainer WeatherPanel => _weather;
    public string WeatherText => _weather.Text;
    public PanelContainer CreativePanel => _creative;
    public Label CreativeBody => _creative.Body;
    public string CreativeResource => _creative.Resource;
    public PanelContainer DiplomacyPanel => _diplomacy;
    public DiplomacyPanel Diplomacy => _diplomacy;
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

        // Under the panels: they are never covered by an arrow.
        _arrows = new ThreatArrows();
        _arrows.Clicked += at => AlarmRaised?.Invoke(at);
        AddChild(_arrows);
        _top = Add(new TopBar());
        _top.PanelRequested += key => Toggle(_side[key]);
        _top.ResourceRequested += ShowResource;
        _top.NewMapRequested += () => NewMapRequested?.Invoke();
        _top.MenuRequested += () => MenuRequested?.Invoke();
        _build = Add(new BuildBar());
        AddStatusLine();
        _build.Resized += PlaceStatusLine;
        PlaceStatusLine();
        _confirm = Add(new ConfirmPanel());
        _selection = Add(new SelectionPanel());
        _selection.SquadRequested += ShowSquad;
        _pinned = Add(new PinnedPanel());
        _selection.PinRequested += (building, settler) =>
        {
            var same = _pinned.Building == building && _pinned.Settler == settler;
            _pinned.Pin(same ? null : building, same ? null : settler);
        };
        _feed = Add(new FeedPanel());
        _map = Add(new MapPanel());
        _map.Toggled += () => MinimapToggled?.Invoke();
        _map.Resized += Arrange;
        _alarms = new AlarmCamera(Art.Look.AlarmSeconds);
        _resource = AddSide("resource", new ResourcePanel());
        _stats = AddSide("stats", new StatsPanel());
        _research = AddSide("research", new ResearchPanel());
        _trade = AddSide("trade", new TradePanel());
        _military = AddSide("military", new MilitaryPanel());
        _log = AddSide("log", new LogPanel());
        _years = AddSide("years", new YearPanel());
        _log.YearsRequested += () => ShowYear(YearBook.YearOf(_shell.Sim.World.Defs, _shell.Sim.World.Day));
        _feed.YearRequested += () => ShowYear(_year - 1);
        _combos = AddSide("combos", new CombosPanel());
        _weather = AddSide("weather", new WeatherPanel());
        _creative = AddSide("creative", new CreativePanel());
        _diplomacy = AddSide("diplomacy", new DiplomacyPanel());
        _diplomacy.CloseRequested += () => OpenSide(null);
        _help = AddSide("help", new HelpPanel());
        _debug = Add(new DebugPanel());
        _top.Resized += Arrange;
        _build.Resized += Arrange;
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
        _status = new Label { Name = "Status", ZIndex = 1, HorizontalAlignment = HorizontalAlignment.Center };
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
            old.PartyAttackRequested -= _confirm.Ask;
        }
        _shell.Bind(sim, tools);
        tools.StateChanged += RefreshTools;
        tools.Message += ShowMessage;
        tools.PartyAttackRequested += _confirm.Ask;
        SubscribeMessages(sim);
        foreach (var panel in _panels) panel.Bind();
        _open = null;
        _selected = null;
        RefreshTools();
    }

    /// <summary>News goes to the feed, answers to the player's own actions to the status line.</summary>
    private void SubscribeMessages(GameSimulation sim)
    {
        foreach (var sub in _subscriptions) sub.Dispose();
        _subscriptions.Clear();
        _history = new HistoryReader(sim.World);
        _year = YearBook.YearOf(sim.World.Defs, sim.World.Day);
        _subscriptions.Add(sim.Events.Subscribe<LevyChanged>(e =>
            ShowMessage(e.Count > 0 ? $"До зброї! Озброєно мешканців: {e.Count}" : "Відбій: ополченці повернули списи на склад", 4)));
        _subscriptions.Add(sim.Events.Subscribe<ThreatImpossible>(e => ShowMessage($"Подія «{Names.Event(sim.World, e.EventId)}» зараз неможлива", 4)));
        _subscriptions.Add(sim.Events.Subscribe<SettlerRemoved>(_ => _refreshIn = 0));
        _subscriptions.Add(sim.Events.Subscribe<Settlement.Simulation.Diplomacy.SettlerDeparted>(_ => _refreshIn = 0));
        _subscriptions.Add(sim.Events.Subscribe<DiplomacyChanged>(_ => _refreshIn = 0));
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
        if (_shell.Sim is null) return;
        if (_open is { Whole: true } && @event.IsActionPressed(InputActions.Cancel))
        {
            OpenSide(null);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!@event.IsActionPressed(InputActions.DebugPanel)) return;
        _debug.Visible = !_debug.Visible;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_shell.Sim is null) return;
        DarkenByNight();
        TellNews(delta);
        _arrows.Refresh(_shell.Sim.World, _panels.Where(p => p.Visible));
        _refreshIn -= delta;
        if (_refreshIn <= 0)
        {
            _refreshIn = RefreshEvery;
            _top.Refresh();
            _selection.Refresh();
            _pinned.Refresh();
            RefreshSide();
            _build.Refresh();
            _map.Refresh();
            Arrange();
        }

        if (_statusTimeLeft > 0)
        {
            _statusTimeLeft -= delta;
            if (_statusTimeLeft <= 0) _status.Text = "";
        }
    }

    private void TellNews(double delta)
    {
        var w = _shell.Sim.World;
        var news = _history!.News();
        foreach (var line in news) _feed.Feed.Add(line);
        if (news.Any(line => line.Major)) ImportantNews?.Invoke();
        if (YearBook.YearOf(w.Defs, w.Day) is var year && year != _year)
        {
            _year = year;
            _feed.Feed.Add(FeedPanel.YearKey, $"Минув рік {year - 1}, «{_years.NameOf(year - 1)}»: літопис готовий");
            // The page opens by itself, but never in place of what the player is looking at or doing.
            if (_open is null && !_selection.HasTarget && _shell.Tools.Mode == ToolMode.Select) ShowYear(year - 1);
        }
        // Not while the player is placing something: the ground would slip from under the mouse.
        if (_alarms.Next(w, FollowAlarms && _shell.Tools.Mode == ToolMode.Select ? news : [], delta) is { } place) AlarmRaised?.Invoke(place.Now(w));
    }

    /// <summary>
    /// Shows the panels there is room for (<see cref="PanelLayout"/>), under the top bar and above
    /// the building bar and the messages; what is too high scrolls.
    /// </summary>
    private void Arrange()
    {
        if (_shell.Sim is null) return;
        const float gap = 8;
        var width = GetViewport().GetVisibleRect().Size.X;
        var top = _top.Size.Y + gap;
        // The small map stands in the lower right corner, the building bar beside it.
        _build.OffsetRight = -_map.GetCombinedMinimumSize().X;
        var bottom = _build.Position.Y - gap;
        var right = Math.Min(bottom, _map.Position.Y - gap);
        var selected = (object?)_shell.Tools.Selected ?? (object?)_shell.Tools.SelectedSettler ?? (object?)_shell.Tools.SelectedEnemy ?? _shell.Tools.SelectedParty;
        if (selected is not null && !Equals(selected, _selected)) _sideNewer = false;
        _selected = selected;

        static float Wide(Control panel) => Math.Max(panel.GetCombinedMinimumSize().X, panel is SidePanel side ? side.Width : 0);
        var selection = Wide(_selection);
        var shown = PanelLayout.Fit(width, _open is null ? null : Wide(_open), _pinned.HasTarget ? Wide(_pinned) : null, _selection.HasTarget ? selection : null, _sideNewer, 10);
        // A window of its own takes the place of everything but the top bar.
        var whole = _open is { Whole: true };
        if (whole) shown = new(true, false, false);
        _build.Visible = _map.Visible = !whole;
        _feed.Covered = whole;
        if (whole) _feed.Visible = false;
        foreach (var panel in _side.Values) panel.Visible = shown.Side && panel == _open;
        if (whole)
        {
            _open!.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            (_open.OffsetLeft, _open.OffsetRight, _open.OffsetTop, _open.OffsetBottom) = (6, -6, top, -6);
        }
        _selection.Visible = shown.Selection;
        _pinned.Visible = shown.Pinned;

        _feed.OffsetTop = _feed.OffsetBottom = -(_build.Size.Y + gap);
        var overFeed = bottom - (_feed.Visible ? _feed.GetCombinedMinimumSize().Y + gap : 0);
        if (_open is not null && !whole) Place(_open, overFeed);
        Place(_selection, right);
        // Beside the selection, whether something is selected or not: the pinned panel stays put.
        _pinned.OffsetLeft = _pinned.OffsetRight = -(10 + selection + 10);
        // On a narrow screen it hangs over the message feed: then it ends above the feed.
        var pinnedLeft = width - 10 - selection - 10 - Wide(_pinned);
        Place(_pinned, pinnedLeft < 10 + FeedPanel.FeedWidth + gap ? Math.Min(right, overFeed) : right);

        void Place(HudPanel panel, float end)
        {
            panel.OffsetTop = panel.OffsetBottom = top;
            panel.LimitHeight(end - top);
        }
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
        Arrange();
    }

    private void RefreshSide()
    {
        _open?.Refresh();
    }

    /// <summary>Opens or closes a side panel; the others close.</summary>
    private void Toggle(SidePanel panel)
    {
        _open = panel.Visible ? null : panel;
        _sideNewer = true;
        RefreshSide();
        Arrange();
    }

    /// <summary>Opens a side panel by its key, null closes the open one (for the automated test).</summary>
    public void OpenSide(string? key)
    {
        if (key == "resource") _resource.Choose(_shell.Sim.World.Defs.Resources[0].Id);
        _open = key is null ? null : _side[key];
        _sideNewer = true;
        RefreshSide();
        Arrange();
    }

    public string SideName(string key) => _side[key].Name;

    private void Open(SidePanel panel)
    {
        if (!panel.Visible) Toggle(panel);
        else panel.Refresh();
    }

    /// <summary>Opens the panel of a resource; a second click on the same one closes it.</summary>
    private void ShowResource(string id)
    {
        var same = _resource.Resource == id;
        _resource.Choose(id);
        if (same) Toggle(_resource);
        else Open(_resource);
    }

    /// <summary>Opens the chronicle at a year.</summary>
    private void ShowYear(int year)
    {
        _years.Choose(year);
        Open(_years);
    }

    /// <summary>Opens the army panel on a squad.</summary>
    private void ShowSquad(int squad)
    {
        _military.Select(squad);
        Open(_military);
    }
}
