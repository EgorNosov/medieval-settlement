using Godot;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Threats;
using Settlement.Core.Defs;
using Settlement.Game.Controls;
using Settlement.Simulation.Engine;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// One part of the HUD. Built once by <see cref="Attach"/>, bound to every new game by <see cref="Bind"/>,
/// refreshed by the HUD a few times a second while visible.
/// </summary>
public abstract partial class HudPanel : PanelContainer
{
    protected HudShell Shell { get; private set; } = null!;
    protected GameSimulation Sim => Shell.Sim;
    protected GameWorld World => Shell.Sim.World;
    protected DefDatabase Defs => Shell.Sim.World.Defs;
    protected ToolController Tools => Shell.Tools;
    protected Dictionary<string, Button> Buttons => Shell.Buttons;

    public void Attach(HudShell shell)
    {
        Shell = shell;
        Name = GetType().Name;
        Theme = shell.Art.Theme;
        Build();
    }

    /// <summary>Creates the controls (no game yet).</summary>
    protected abstract void Build();

    /// <summary>A new game has started: rebuild what depends on its data, forget choices.</summary>
    public virtual void Bind() { }

    public abstract void Refresh();

    /// <summary>The part that scrolls when the panel would be too high; null = the panel is always small.</summary>
    protected FitScroll? Scroll { get; set; }

    /// <summary>Keeps the whole panel within a height: what does not fit scrolls.</summary>
    public virtual void LimitHeight(float height)
    {
        if (Scroll is null) return;
        var rest = GetCombinedMinimumSize().Y - Scroll.CustomMinimumSize.Y;
        Scroll.Limit = Math.Max(60, height - rest);
    }

    /// <summary>Turns the camera to where something happened and selects whom or what it was about.</summary>
    protected void ShowPlace(EventPlace place)
    {
        Tools.LookAt(place.Now(World));
        if (place.Settler is { } s && World.GetSettler(s) is not null) Tools.SelectSettler(s);
        else if (place.Building is { } b && (World.GetBuilding(b) is not null || World.GetRuin(b) is not null)) Tools.ShowBuilding(b);
    }

    protected void RequestRefresh() => Shell.RequestRefresh();

    protected static Label AddLabel(Container parent, string text, float minWidth = 0)
    {
        var label = new Label { Text = text, CustomMinimumSize = new Vector2(minWidth, 0), VerticalAlignment = VerticalAlignment.Center };
        parent.AddChild(label);
        return label;
    }

    protected static Label AddBody(Container parent, int size = 13, bool wrap = false)
    {
        var label = AddLabel(parent, "");
        label.AddThemeFontSizeOverride("font_size", size);
        if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    protected static HBoxContainer AddRow(Container parent, string? name = null)
    {
        var row = new HBoxContainer();
        if (name is not null) row.Name = name;
        parent.AddChild(row);
        return row;
    }

    /// <summary>A row that goes on in the next line when the window is too narrow for it.</summary>
    protected static HFlowContainer AddFlow(Container parent, int gap = 6, int lineGap = 2)
    {
        var flow = new HFlowContainer();
        flow.AddThemeConstantOverride("h_separation", gap);
        flow.AddThemeConstantOverride("v_separation", lineGap);
        parent.AddChild(flow);
        return flow;
    }

    protected Button AddButton(Container parent, string key, string text, Action onPressed, string tooltip = "")
    {
        var button = new Button
        {
            Text = text, Name = key.Replace(':', '_'), FocusMode = FocusModeEnum.None,
            ToggleMode = key.StartsWith("cat:"), TooltipText = tooltip,
        };
        button.Pressed += onPressed;
        parent.AddChild(button);
        Buttons[key] = button;
        return button;
    }

    /// <summary>Removes the buttons of a container that depend on the game's data, by the prefix of their keys.</summary>
    protected void ClearButtons(Container container, params string[] prefixes)
    {
        foreach (var child in container.GetChildren())
        {
            container.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var key in Buttons.Keys.Where(k => prefixes.Any(k.StartsWith)).ToList()) Buttons.Remove(key);
    }
}
