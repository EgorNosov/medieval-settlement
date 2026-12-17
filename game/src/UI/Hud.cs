using System;
using System.Collections.Generic;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Game.Controls;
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
    private double _statusTimeLeft;

    public event Action? NewMapRequested;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();

    public Label StatusLabel => _status;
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
        _infoPanel.OffsetLeft = -260;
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
            ToolMode.Select => "Режим: вибір. Клацніть на будівлю, щоб побачити інформацію.",
            ToolMode.PlaceBuilding => $"Будівництво: {defs.Building(_tools.BuildingDefId!).Name}. ЛКМ — поставити, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.MoveBuilding => "Переміщення: ЛКМ — нове місце, Q/E — повернути, ПКМ — скасувати.",
            ToolMode.Road => "Дорога: ЛКМ — початок, ЛКМ — кінець (можна продовжувати). ПКМ — обірвати.",
            ToolMode.Demolish => "Знесення: ЛКМ по будівлі або дорозі.",
            _ => "",
        };

        if (_tools.Selected is { } id && _sim.World.GetBuilding(id) is { } b)
        {
            var def = defs.Building(b.DefId);
            string category = def.Category;
            foreach (var c in defs.Categories) if (c.Id == def.Category) category = c.Name;
            _infoTitle.Text = def.Name;
            _infoBody.Text =
                $"Категорія: {category}\n" +
                $"Розмір: {def.Width:0.#} × {def.Depth:0.#} м\n" +
                $"Позиція: {b.Position.X:0.#}, {b.Position.Y:0.#} м\n" +
                $"Поворот: {Mathf.RadToDeg(b.Rotation):0}°\n" +
                $"ID: {b.Id}";
            _infoPanel.Visible = true;
        }
        else _infoPanel.Visible = false;
    }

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
