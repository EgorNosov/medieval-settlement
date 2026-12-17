using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Engine;

namespace Settlement.Game.UI;

/// <summary>
/// Placeholder interface built in code: top bar (time, speed, new map), build bar,
/// selected-building panel and a status line. Reads state; acts via ToolController or the clock.
/// </summary>
public partial class Hud : CanvasLayer
{
    private GameSimulation _sim = null!;
    private ToolController _tools = null!;

    private Label _time = null!;
    private Label _speed = null!;
    private Label _seed = null!;
    private Label _mode = null!;
    private Label _status = null!;
    private PanelContainer _infoPanel = null!;
    private Label _infoTitle = null!;
    private Label _infoBody = null!;
    private HBoxContainer _buildButtons = null!;
    private Label _resources = null!;
    private double _statusTimeLeft;
    private double _infoRefresh;

    public event Action? NewMapRequested;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();

    public Label StatusLabel => _status;
    public Label ResourcesLabel => _resources;
    public Label InfoBody => _infoBody;
    public PanelContainer InfoPanel => _infoPanel;

    public override void _Ready()
    {
        // ----- Top bar -----
        var top = new PanelContainer { Name = "TopBar" };
        top.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        AddChild(top);
        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 12);
        top.AddChild(topRow);

        _time = AddLabel(topRow, "", 200);
        _speed = AddLabel(topRow, "", 110);
        AddButton(topRow, "pause", "Пауза", () => _sim.Clock.TogglePause());
        AddButton(topRow, "speed1", "×1", () => SetSpeed(1));
        AddButton(topRow, "speed2", "×2", () => SetSpeed(2));
        AddButton(topRow, "speed3", "×3", () => SetSpeed(3));
        topRow.AddChild(new VSeparator());
        _resources = AddLabel(topRow, "", 0);
        _resources.Name = "Resources";
        topRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        _seed = AddLabel(topRow, "", 0);
        AddButton(topRow, "newmap", "Нова карта", () => NewMapRequested?.Invoke());

        // ----- Bottom bar -----
        var bottom = new PanelContainer { Name = "BuildBar" };
        bottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        bottom.GrowVertical = Control.GrowDirection.Begin;
        AddChild(bottom);
        var bottomCol = new VBoxContainer();
        bottom.AddChild(bottomCol);
        _buildButtons = new HBoxContainer();
        _buildButtons.AddThemeConstantOverride("separation", 6);
        bottomCol.AddChild(_buildButtons);
        _mode = AddLabel(bottomCol, "", 0);
        _mode.AddThemeColorOverride("font_color", new Color(0.85f, 0.85f, 0.85f));

        // ----- Status line (above the build bar) -----
        _status = new Label { Name = "Status", HorizontalAlignment = HorizontalAlignment.Center };
        _status.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
        _status.OffsetTop = -110;
        _status.OffsetBottom = -80;
        _status.GrowHorizontal = Control.GrowDirection.Both;
        _status.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.4f));
        _status.AddThemeColorOverride("font_outline_color", Colors.Black);
        _status.AddThemeConstantOverride("outline_size", 4);
        _status.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_status);

        // ----- Selected building panel -----
        _infoPanel = new PanelContainer { Name = "InfoPanel", Visible = false };
        _infoPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        _infoPanel.OffsetTop = 50;
        _infoPanel.OffsetLeft = -300;
        _infoPanel.OffsetRight = -10;
        _infoPanel.GrowHorizontal = Control.GrowDirection.Begin;
        AddChild(_infoPanel);
        var info = new VBoxContainer();
        _infoPanel.AddChild(info);
        _infoTitle = AddLabel(info, "", 0);
        _infoTitle.AddThemeFontSizeOverride("font_size", 18);
        _infoBody = AddLabel(info, "", 0);
        var infoButtons = new HBoxContainer();
        info.AddChild(infoButtons);
        AddButton(infoButtons, "move", "Перемістити", () => _tools.BeginMovingSelected());
        AddButton(infoButtons, "demolish_selected", "Знести", () => _tools.DemolishSelected());

        // ----- Controls help -----
        var help = new Label
        {
            Name = "Help",
            Text = "WASD/стрілки, середня кнопка — камера · коліщатко — масштаб · Q/E — поворот\n" +
                   "ЛКМ — дія · ПКМ/Esc — скасувати · R — дорога · X — знесення · Пробіл — пауза · 1/2/3 — швидкість",
        };
        help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        help.OffsetTop = 44;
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

        foreach (var child in _buildButtons.GetChildren()) child.QueueFree();
        foreach (var key in new List<string>(Buttons.Keys))
            if (key.StartsWith("build:") || key.StartsWith("tool:")) Buttons.Remove(key);

        foreach (var def in sim.World.Defs.Buildings)
        {
            var id = def.Id;
            AddButton(_buildButtons, "build:" + id, def.Name, () => _tools.BeginPlacing(id));
        }
        _buildButtons.AddChild(new VSeparator());
        AddButton(_buildButtons, "tool:road", sim.World.Defs.Roads[0].Name, () => _tools.SetMode(ToolMode.Road));
        AddButton(_buildButtons, "tool:demolish", "Знесення", () => _tools.SetMode(ToolMode.Demolish));
        AddButton(_buildButtons, "tool:select", "Вибір", () => _tools.SetMode(ToolMode.Select));

        _seed.Text = $"Seed: {sim.World.Seed}";
        RefreshTools();
    }

    public void ShowMessage(string text)
    {
        _status.Text = text;
        _statusTimeLeft = 3.0;
    }

    public override void _Process(double delta)
    {
        if (_sim is null) return;
        var t = TimeSpan.FromSeconds(_sim.GameSeconds);
        _time.Text = $"Час: {(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        _speed.Text = _sim.Clock.IsPaused ? "ПАУЗА" : $"Швидкість ×{_sim.Clock.Speed:0}";

        _infoRefresh -= delta;
        if (_infoRefresh <= 0)
        {
            _infoRefresh = 0.2;
            RefreshEconomy();
            RefreshInfo();
        }

        if (_statusTimeLeft > 0)
        {
            _statusTimeLeft -= delta;
            if (_statusTimeLeft <= 0) _status.Text = "";
        }
    }

    private void SetSpeed(double speed)
    {
        _sim.Clock.SetSpeed(speed);
        _sim.Clock.Resume();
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
            text.Append($"Несе: {(s.HasCargo ? $"{defs.Resource(s.CargoResource!).Name} × {s.CargoAmount}" : "нічого")}");
            _infoBody.Text = text.ToString().Replace("\r\n", "\n");
            Buttons["move"].Visible = false;
            Buttons["demolish_selected"].Visible = false;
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
                if (def.Workers > 0)
                {
                    text.AppendLine($"Працівники: {state.Workers.Count}/{def.Workers}");
                    foreach (var wid in state.Workers) text.AppendLine($"  {w.GetSettler(wid)?.Name}");
                    if (def.Harvest is { } h)
                        text.AppendLine($"Стан: {Units.Describe(state.Status)} ({defs.Resource(h.Resource).Name}, радіус {h.Radius:0} м)");
                }
                if (def.Beds > 0)
                {
                    text.AppendLine($"Мешканці: {state.Residents.Count}/{def.Beds}");
                    foreach (var rid in state.Residents) text.AppendLine($"  {w.GetSettler(rid)?.Name}");
                }
                if (state.Storage is { } storage)
                {
                    text.AppendLine($"Склад: {storage.Total}/{storage.Capacity}");
                    foreach (var r in defs.Resources)
                        if (storage.Amount(r.Id) > 0) text.AppendLine($"  {r.Name}: {storage.Amount(r.Id)}");
                }
            }
            _infoBody.Text = text.ToString().Replace("\r\n", "\n").TrimEnd();
            Buttons["move"].Visible = state.Site is not null; // only unfinished sites can be moved
            Buttons["demolish_selected"].Visible = true;
            _infoPanel.Visible = true;
            return;
        }
        _infoPanel.Visible = false;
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
        button.Pressed += onPressed;
        parent.AddChild(button);
        Buttons[key] = button;
    }
}
