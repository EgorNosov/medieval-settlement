using Godot;

namespace Settlement.Game.UI;

/// <summary>A few words over the bare world for a moment, while the interface is hidden (stage R12e).</summary>
public sealed partial class ScreenHint : CanvasLayer
{
    private const double Seconds = 2.5;
    private readonly Label _label = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private double _left;

    /// <summary>The words stay until others come (the show).</summary>
    public bool Stays { get; set; }

    public string Text => _label.Text;

    public override void _Ready()
    {
        Layer = 3;
        _label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom, Control.LayoutPresetMode.Minsize, 40);
        _label.GrowHorizontal = Control.GrowDirection.Both;
        _label.GrowVertical = Control.GrowDirection.Begin;
        _label.AddThemeColorOverride("font_outline_color", Colors.Black);
        _label.AddThemeConstantOverride("outline_size", 5);
        _label.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_label);
    }

    public void Say(string text)
    {
        _label.Text = text;
        _left = Seconds;
    }

    public override void _Process(double delta)
    {
        if (_label.Text.Length == 0 || Stays) return;
        _left -= delta;
        if (_left <= 0) _label.Text = "";
    }
}
