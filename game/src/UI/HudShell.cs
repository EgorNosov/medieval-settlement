using Godot;
using Settlement.Game.Controls;
using Settlement.Simulation.Engine;

namespace Settlement.Game.UI;

/// <summary>
/// What the panels of the HUD share: the running game, the tools, the named buttons and requests to
/// the HUD itself. A panel reads the state and sends commands; it does not know the other panels.
/// </summary>
public sealed class HudShell(UiArt art)
{
    /// <summary>Theme, colours and icons.</summary>
    public UiArt Art => art;
    public GameSimulation Sim { get; private set; } = null!;
    public ToolController Tools { get; private set; } = null!;

    /// <summary>Named buttons, so the automated UI test can click them like a player.</summary>
    public Dictionary<string, Button> Buttons { get; } = new();

    /// <summary>A short message above the build bar: text and seconds.</summary>
    public event Action<string, double>? Message;
    /// <summary>Show the result of an action as soon as its command is applied.</summary>
    public event Action? RefreshRequested;

    public void Bind(GameSimulation sim, ToolController tools) => (Sim, Tools) = (sim, tools);
    public void ShowMessage(string text, double seconds = 3) => Message?.Invoke(text, seconds);
    public void RequestRefresh() => RefreshRequested?.Invoke();
}
