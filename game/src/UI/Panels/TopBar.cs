using System.Text;
using Godot;
using Settlement.Presentation.Weather;

namespace Settlement.Game.UI.Panels;

/// <summary>The bar at the top: date, speed, the settlement in short, the stock, warnings and buttons of the side panels.</summary>
public sealed partial class TopBar : HudPanel
{
    private Label _time = null!;
    private Label _speed = null!;
    private Label _summary = null!;
    private Label _resources = null!;
    private Label _alert = null!;
    private Label _seed = null!;
    private WindArrow _windArrow = null!;

    /// <summary>A side panel to open or close: the key of its button.</summary>
    public event Action<string>? PanelRequested;
    public event Action? NewMapRequested;
    public event Action? MenuRequested;

    public Label Time => _time;
    public Label Summary => _summary;
    public Label Resources => _resources;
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

        _time = AddLabel(topRow, "", 295);
        _speed = AddLabel(topRow, "", 100);
        AddButton(topRow, "pause", "Пауза", () => Sim.Clock.TogglePause());
        AddButton(topRow, "speed1", "×1", () => SetSpeed(1));
        AddButton(topRow, "speed2", "×2", () => SetSpeed(2));
        AddButton(topRow, "speed3", "×3", () => SetSpeed(3));
        topRow.AddChild(new VSeparator());
        _summary = AddLabel(topRow, "", 0);
        _summary.Name = "Summary";
        topRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        AddButton(topRow, "research", "Дослідження", () => PanelRequested?.Invoke("research"));
        AddButton(topRow, "trade", "Торгівля", () => PanelRequested?.Invoke("trade"));
        AddButton(topRow, "military", "Військо", () => PanelRequested?.Invoke("military"));
        AddButton(topRow, "diplomacy", "Дипломатія", () => PanelRequested?.Invoke("diplomacy"));
        AddButton(topRow, "log", "Журнал", () => PanelRequested?.Invoke("log"));
        AddButton(topRow, "stats", "Статистика", () => PanelRequested?.Invoke("stats"));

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
        AddButton(alertRow, "weather", "Погода", () => PanelRequested?.Invoke("weather"));
        Buttons["weather"].TooltipText = "Погода, вітер і їхній вплив";
        AddButton(alertRow, "combos", "Комбінації", () => PanelRequested?.Invoke("combos"));
        AddButton(alertRow, "creative", "Творчість", () => PanelRequested?.Invoke("creative"));
        AddButton(alertRow, "newmap", "Нова карта", () => NewMapRequested?.Invoke());
        AddButton(alertRow, "menu", "Меню", () => MenuRequested?.Invoke());
    }

    public override void Bind()
    {
        _seed.Text = World.Creative.Enabled ? $"Творчість · Seed: {World.Seed}" : $"Seed: {World.Seed}";
        Buttons["creative"].Visible = World.Creative.Enabled;
        Buttons["diplomacy"].Visible = World.Diplomacy.Factions.Count > 0;
    }

    public override void _Process(double delta)
    {
        if (Sim is null) return;
        _time.Text = DateText();
        _speed.Text = Sim.Clock.IsPaused ? "ПАУЗА" : $"Швидкість ×{Sim.Clock.Speed:0}";
    }

    public override void Refresh()
    {
        RefreshEconomy();
        RefreshAlert();
        Buttons["weather"].Text = WeatherReport.Short(World);
        _windArrow.Show(World.Climate.WindVector);
    }

    /// <summary>"Рік 1, Весна, день 3/12, 14:20": the clock is the share of the day mapped onto 24 hours.</summary>
    private string DateText()
    {
        var cal = Defs.Calendar;
        var day = World.Day;
        var dayShare = Sim.GameSeconds % cal.SecondsPerDay / cal.SecondsPerDay;
        var minutes = (int)(dayShare * 24 * 60);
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

    private void RefreshEconomy()
    {
        var w = World;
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

    /// <summary>Top-bar warning: enemies, fires and the sick.</summary>
    private void RefreshAlert()
    {
        var w = World;
        var parts = new List<string>();
        if (w.EnemyCount > 0)
            parts.Add("Вороги: " + string.Join(", ", w.Enemies.GroupBy(e => e.DefId).Select(g => $"{w.Defs.Enemy(g.Key).Name} ×{g.Count()}")));
        var fires = w.Buildings.Count(b => w.GetState(b.Id)!.Burning);
        if (fires > 0) parts.Add($"Пожежі: {fires}");
        var sick = w.Settlers.Count(s => s.Disease is not null);
        if (sick > 0) parts.Add($"Хворих: {sick}");
        _alert.Text = string.Join("   ", parts);
    }

}
