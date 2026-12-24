using System.Collections.Generic;
using System.Linq;
using Godot;
using Settlement.Core.Defs;

namespace Settlement.Game.UI;

/// <summary>Which factions the next new game has (factions stage Ф1): all of them unless the player leaves some out.</summary>
public sealed partial class FactionPicker : VBoxContainer
{
    private readonly Dictionary<string, CheckButton> _boxes = new();
    private IReadOnlyList<FactionDef> _factions = [];

    /// <summary>Fired when the choice changes.</summary>
    public event System.Action? Changed;

    /// <summary>Ids of the chosen factions, in data order.</summary>
    public IReadOnlyList<string> Chosen => [.. _factions.Where(f => _boxes[f.Id].ButtonPressed).Select(f => f.Id)];
    public string Summary => Chosen.Count == _factions.Count ? $"усі ({_factions.Count})" : Chosen.Count == 0 ? "жодної" : $"{Chosen.Count} з {_factions.Count}";

    /// <summary>Lists the factions, all chosen; the boxes join <paramref name="buttons"/> as "faction:id".</summary>
    public void Bind(IReadOnlyList<FactionDef> factions, Dictionary<string, Button> buttons)
    {
        foreach (var child in GetChildren()) { RemoveChild(child); child.QueueFree(); }
        _boxes.Clear();
        _factions = factions;
        foreach (var f in factions)
        {
            var box = new CheckButton { Text = f.Name, Name = "faction_" + f.Id, ButtonPressed = true, FocusMode = FocusModeEnum.None };
            box.Toggled += _ => Changed?.Invoke();
            AddChild(box);
            _boxes[f.Id] = box;
            buttons["faction:" + f.Id] = box;
            var info = new Label { Text = f.Description, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(560, 0) };
            info.AddThemeFontSizeOverride("font_size", 13);
            AddChild(info);
        }
        Changed?.Invoke();
    }
}
