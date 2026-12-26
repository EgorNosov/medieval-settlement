using Godot;
using Settlement.Presentation.Interface;
using Settlement.Presentation.Weather;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>The bar at the top: date, speed, the settlement in short, the stock, warnings and buttons of the side panels.</summary>
public sealed partial class TopBar : HudPanel
{
    private Label _time = null!;
    private static readonly int[] Speeds = [1, 2, 3];

    private Label _summary = null!;
    private HFlowContainer _stock = null!;
    private Label _store = null!;
    /// <summary>A resource: the box behind it, its number, whether it is marked.</summary>
    private readonly Dictionary<string, Chip> _chips = new();
    private Label _alert = null!;
    private Label _seed = null!;
    private WindArrow _windArrow = null!;

    /// <summary>A side panel to open or close: the key of its button.</summary>
    public event Action<string>? PanelRequested;
    public event Action? NewMapRequested;
    /// <summary>A click on a resource.</summary>
    public event Action<string>? ResourceRequested;
    public event Action? MenuRequested;

    public Label Time => _time;
    public Label Summary => _summary;
    /// <summary>Room taken in the stores.</summary>
    public Label Store => _store;
    public (string Text, string Hint, bool Scarce, int Trend) Stock(string resource) =>
        _chips.TryGetValue(resource, out var c) ? (c.Number.Text, c.Number.TooltipText, c.Scarce, c.Arrow.Trend) : ("", "", false, 0);
    public Label Alert => _alert;
    public WindArrow WindArrow => _windArrow;

    protected override void Build()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        var topCol = new VBoxContainer();
        topCol.AddThemeConstantOverride("separation", 0);
        AddChild(topCol);
        var topRow = AddRow(topCol);
        topRow.AddThemeConstantOverride("separation", 6);

        // First line: date, speed, the settlement in short; the weather and the menu on the right.
        _time = AddLabel(topRow, "", 236);
        AddButton(topRow, "pause", "Пауза", () => Sim.Clock.TogglePause()).ToggleMode = true;
        foreach (var speed in Speeds)
        {
            var s = speed;
            AddButton(topRow, "speed" + s, "×" + s, () => SetSpeed(s)).ToggleMode = true;
        }
        topRow.AddChild(new VSeparator());
        _summary = AddLabel(topRow, "");
        _summary.Name = "Summary";
        // In a narrow window its end gives way to dots; the hint has all of it.
        _summary.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _summary.ClipText = true;
        _summary.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _windArrow = new WindArrow(22) { Name = "WindArrow", TooltipText = "Куди дме вітер" };
        topRow.AddChild(_windArrow);
        AddButton(topRow, "weather", "Погода", () => PanelRequested?.Invoke("weather"), "Погода, вітер і їхній вплив");
        AddButton(topRow, "help", "?", () => PanelRequested?.Invoke("help"), "Клавіші й мишка");
        AddButton(topRow, "menu", "Меню", () => MenuRequested?.Invoke());

        // Second line: the stock as icons with numbers; wraps in a narrow window.
        _stock = AddFlow(topCol, lineGap: 1);

        // Third line: the side panels, then threat warnings; the map's seed at the end.
        var alertRow = AddFlow(topCol);
        foreach (var (key, text) in new[] { ("research", "Дослідження"), ("trade", "Торгівля"), ("military", "Військо"), ("diplomacy", "Дипломатія"),
                     ("log", "Журнал"), ("stats", "Статистика"), ("combos", "Комбінації"), ("creative", "Творчість") })
            AddButton(alertRow, key, text, () => PanelRequested?.Invoke(key));
        AddButton(alertRow, "newmap", "Нова карта", () => NewMapRequested?.Invoke());
        AddButton(alertRow, "idle:people", "", () => ShowIdle(ref _lastPerson, IdleWatch.People(World), Tools.ShowSettler), "Люди без роботи: клік показує наступного");
        AddButton(alertRow, "idle:buildings", "", () => ShowIdle(ref _lastBuilding, IdleWatch.Buildings(World), Tools.ShowBuilding), "Майстерні, що стоять: клік показує наступну");
        _alert = AddLabel(alertRow, "");
        _alert.Name = "Alert";
        _alert.AddThemeColorOverride("font_color", Shell.Art.Bad);
        _alert.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _seed = AddBody(alertRow);
        _seed.AddThemeColorOverride("font_color", Shell.Art.Faint);
        _seed.SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    private SettlerId? _lastPerson;
    private BuildingId? _lastBuilding;

    private static void ShowIdle<T>(ref T? last, List<T> idle, Action<T> show) where T : struct
    {
        last = IdleWatch.Next(idle, last);
        if (last is { } next) show(next);
    }

    private void RefreshIdle()
    {
        Count("idle:people", "Без діла", IdleWatch.People(World).Count);
        Count("idle:buildings", "Стоять", IdleWatch.Buildings(World).Count);

        void Count(string key, string words, int count)
        {
            Buttons[key].Text = $"{words}: {count}";
            Buttons[key].Visible = count > 0;
        }
    }

    public override void Bind()
    {
        _lastPerson = null;
        _lastBuilding = null;
        BuildStock();
        _seed.Text = World.Creative.Enabled ? $"Творчість · Seed: {World.Seed}" : $"Seed: {World.Seed}";
        Buttons["creative"].Visible = World.Creative.Enabled;
        Buttons["diplomacy"].Visible = World.Diplomacy.Factions.Count > 0;
    }

    public override void _Process(double delta)
    {
        if (Sim is null) return;
        _time.Text = DateText();
        Buttons["pause"].SetPressedNoSignal(Sim.Clock.IsPaused);
        foreach (var s in Speeds) Buttons["speed" + s].SetPressedNoSignal(!Sim.Clock.IsPaused && Math.Abs(Sim.Clock.Speed - s) < 1e-6);
    }

    public override void Refresh()
    {
        RefreshEconomy();
        RefreshAlert();
        RefreshIdle();
        Buttons["weather"].Text = WeatherReport.Short(World);
        _windArrow.Show(World.Climate.WindVector);
    }

    /// <summary>"Рік 1, Весна, день 3/12, 14:20": the clock tells the time of day the light shows (a new day begins at dawn).</summary>
    private string DateText()
    {
        var cal = Defs.Calendar;
        var day = World.Day;
        var minutes = (int)(World.DayPosition(Sim.GameSeconds) * 24 * 60);
        // Day within the season, e.g. "Весна, день 3/12".
        var dayOfYear = (int)(day % cal.DaysPerYear);
        var seasonIndex = Defs.SeasonIndexOfDay(day);
        var seasonStart = Defs.Seasons.Take(seasonIndex).Sum(s => s.Days);
        var season = Defs.Seasons[seasonIndex];
        // Creative mode can fix another season: show the one in effect, the day count stays the calendar's.
        var shown = World.Creative.Season is not null ? $"{World.Season.Name} (обрано)" : season.Name;
        return $"Рік {day / cal.DaysPerYear + 1}, {shown}, день {dayOfYear - seasonStart + 1}/{season.Days}, " +
               $"{minutes / 60:00}:{minutes % 60:00}";
    }

    private void SetSpeed(double speed)
    {
        Sim.Clock.SetSpeed(speed);
        Sim.Clock.Resume();
    }

    private sealed class Chip(PanelContainer box, Button number, TrendArrow arrow)
    {
        public PanelContainer Box { get; } = box;
        public Button Number { get; } = number;
        public TrendArrow Arrow { get; } = arrow;
        public bool Scarce { get; set; }
    }

    /// <summary>An icon and a number per resource, and the room in the stores.</summary>
    private void BuildStock()
    {
        ClearButtons(_stock, "res:");
        _chips.Clear();
        foreach (var r in Defs.Resources)
        {
            var box = new PanelContainer { Name = r.Id };
            box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
            _stock.AddChild(box);
            var row = AddRow(box);
            row.MouseFilter = MouseFilterEnum.Ignore;
            row.AddThemeConstantOverride("separation", 0);
            var id = r.Id;
            var number = AddButton(row, "res:" + id, "", () => ResourceRequested?.Invoke(id));
            number.ThemeTypeVariation = "Chip";
            number.Icon = Shell.Art.Resource(r);
            number.AddThemeConstantOverride("icon_max_width", Shell.Art.Look.ResourceIcon);
            number.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            var arrow = new TrendArrow(Shell.Art);
            row.AddChild(arrow);
            _chips[r.Id] = new Chip(box, number, arrow);
        }
        _store = AddLabel(_stock, "");
    }

    /// <summary>Behind a stock that is running out.</summary>
    private StyleBoxFlat ScarceBox()
    {
        var style = new StyleBoxFlat { BgColor = Shell.Art.Scarce };
        style.SetCornerRadiusAll(4);
        return style;
    }

    private void RefreshEconomy()
    {
        var w = World;
        var scarce = StockWatch.Scarce(w, Shell.Art.Look);
        foreach (var r in w.Defs.Resources)
        {
            var chip = _chips[r.Id];
            var need = scarce.FirstOrDefault(x => x.Resources.Contains(r.Id));
            chip.Number.Text = w.StockTotal(r.Id).ToString();
            chip.Number.TooltipText = ResourceText.Stock(w, r, Shell.Art.Look) + "\nКлік — звідки й куди";
            chip.Arrow.Show(StockTrend.Of(w.Stats.History, r.Id, Shell.Art.Look.TrendDays));
            if (chip.Scarce == need is not null) continue;
            chip.Scarce = need is not null;
            chip.Box.AddThemeStyleboxOverride("panel", chip.Scarce ? ScarceBox() : new StyleBoxEmpty());
        }
        _store.Text = $"Склад: {w.StorageUsedTotal}/{w.StorageCapacityTotal}";
        var noRoom = FoodWatch.NoRoom(w);
        _store.TooltipText = noRoom.Length > 0 ? noRoom : "Зайнято й усього місця на складах";
        _store.MouseFilter = MouseFilterEnum.Pass;
        _store.AddThemeColorOverride("font_color", noRoom.Length > 0 ? Shell.Art.Bad : Shell.Art.Ink);

        var homeless = w.Settlers.Count(s => s.Home is null);
        var working = w.Settlers.Count(s => s.Workplace is not null);
        var food = w.Defs.NeedSettings.FoodNeed;
        var days = w.SettlerCount > 0 ? StockWatch.DaysLeft(w, food) : 0;
        var outlook = FoodOutlookRules.Of(w);
        var lasts = w.Creative.Enabled ? "" : FoodWatch.Short(w, outlook);
        var mood = w.SettlerCount > 0 ? w.Settlers.Average(s => s.Mood) : 0;
        _summary.Text = $"Мешканці: {w.SettlerCount}{(w.AwayCount > 0 ? $" (+{w.AwayCount} у дорозі)" : "")}   Їжа: {w.StockValueFor(food):0} (≈{days:0.#} дн.{(lasts.Length > 0 ? ", " + lasts : "")})   Настрій: {mood * 100:0}%{(CampaignRules.Feasts(w, Sim.GameSeconds / w.Defs.Calendar.SecondsPerDay) ? " (свято)" : "")}"
                        + (w.Famine ? "   ГОЛОД!" : "");
        _summary.TooltipText = $"{_summary.Text}\nПрацюють: {working}\nБез житла: {homeless}\n\n{FoodWatch.Explain(w, outlook)}".TrimEnd();
        _summary.MouseFilter = MouseFilterEnum.Pass;
        _summary.AddThemeColorOverride("font_color", w.Famine || lasts.Length > 0 && FoodWatch.IsPressing(outlook) ? Shell.Art.Bad : Shell.Art.Ink);
    }

    /// <summary>Top-bar warning: enemies, fires, the sick and wounded, the dead not buried, the forest running out.</summary>
    private void RefreshAlert()
    {
        var w = World;
        var parts = new List<string>();
        if (w.EnemyCount > 0)
            parts.Add("Вороги: " + string.Join(", ", w.Enemies.GroupBy(e => e.DefId).Select(g => $"{w.Defs.Enemy(g.Key).Name} ×{g.Count()}")));
        if (AlarmRules.Tolling(w).Count > 0) parts.Add("Дзвін б'є на сполох");
        var fires = w.Buildings.Count(b => w.GetState(b.Id)!.Burning);
        if (fires > 0) parts.Add($"Пожежі: {fires}");
        var sick = w.Settlers.Count(s => s.Disease is not null);
        if (sick > 0) parts.Add($"Хворих: {sick}");
        var wounded = w.Settlers.Count(s => s.Wound is not null);
        if (wounded > 0) parts.Add($"Поранених: {wounded}");
        var unburied = BurialRules.Unburied(w);
        if (unburied > 0) parts.Add($"Не поховано: {unburied}" + (BurialRules.HasRoom(w) ? "" : " (потрібен цвинтар)"));
        if (!w.Creative.Enabled && ForestRules.RunsOutIn(w) is { } days) parts.Add($"Ліс закінчується: ≈{days:0} дн.");
        _alert.Text = string.Join("   ", parts);
    }

}
