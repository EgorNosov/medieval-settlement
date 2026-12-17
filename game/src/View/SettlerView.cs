using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Placeholder settler: a coloured disc, with a small box when carrying goods.</summary>
public partial class SettlerView : Node2D
{
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private Color _colour;
    private Color? _cargo;
    private bool _selected;
    private string _name = "";

    public static SettlerView Create(Color colour, string name) => new() { _colour = colour, _name = name };

    public Color? Cargo
    {
        get => _cargo;
        set { if (_cargo == value) return; _cargo = value; QueueRedraw(); }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; QueueRedraw(); }
    }

    public override void _Draw()
    {
        var r = Units.ToPixels(0.7);
        DrawCircle(Vector2.Zero, r, _colour);
        DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 16, _colour.Darkened(0.6f), 1f);
        if (_cargo is { } c)
        {
            var s = r * 1.1f;
            var box = new Rect2(r * 0.3f, -r * 1.4f, s, s);
            DrawRect(box, c);
            DrawRect(box, c.Darkened(0.5f), filled: false, width: 1f);
        }
        if (_selected)
        {
            DrawArc(Vector2.Zero, r + 3, 0, Mathf.Tau, 24, SelectionColour, 2f);
            var font = ThemeDB.FallbackFont;
            var width = font.GetStringSize(_name, HorizontalAlignment.Left, -1, 12).X;
            DrawString(font, new Vector2(-width / 2, -r - 8), _name, HorizontalAlignment.Left, -1, 12, Colors.White);
        }
    }
}
