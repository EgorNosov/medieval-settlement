using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>
/// Placeholder settler: a coloured disc, with a small box when carrying goods. Soldiers wear a
/// steel rim and their unit's letter; the sick get a green cross; a health bar shows when hurt.
/// </summary>
public partial class SettlerView : Node2D
{
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);
    private static readonly Color SoldierRim = new(0.75f, 0.8f, 0.9f);
    private static readonly Color SickColour = new(0.3f, 0.85f, 0.3f);

    private Color _colour;
    private Color? _cargo;
    private bool _selected;
    private string _name = "";
    private string? _soldier;
    private bool _sick;
    private float _health = 1f;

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

    /// <summary>Letter of the soldier's unit, null for a civilian.</summary>
    public string? Soldier
    {
        get => _soldier;
        set { if (_soldier == value) return; _soldier = value; QueueRedraw(); }
    }

    public bool Sick
    {
        get => _sick;
        set { if (_sick == value) return; _sick = value; QueueRedraw(); }
    }

    /// <summary>Health 0..1; a bar is drawn below full health.</summary>
    public float Health
    {
        get => _health;
        set { if (Mathf.IsEqualApprox(_health, value, 0.01f)) return; _health = value; QueueRedraw(); }
    }

    public override void _Draw()
    {
        var r = Units.ToPixels(0.7);
        var font = ThemeDB.FallbackFont;
        DrawCircle(Vector2.Zero, r, _colour);
        if (_soldier is { } letter)
        {
            DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 16, SoldierRim, 2.5f);
            var lw = font.GetStringSize(letter, HorizontalAlignment.Left, -1, 9).X;
            DrawString(font, new Vector2(-lw / 2, 3), letter, HorizontalAlignment.Left, -1, 9, Colors.Black);
        }
        else DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 16, _colour.Darkened(0.6f), 1f);
        if (_sick)
        {
            var c = new Vector2(-r * 1.1f, -r * 1.1f);
            DrawLine(c + new Vector2(-3, 0), c + new Vector2(3, 0), SickColour, 2f);
            DrawLine(c + new Vector2(0, -3), c + new Vector2(0, 3), SickColour, 2f);
        }
        if (_cargo is { } cargo)
        {
            var s = r * 1.1f;
            var box = new Rect2(r * 0.3f, -r * 1.4f, s, s);
            DrawRect(box, cargo);
            DrawRect(box, cargo.Darkened(0.5f), filled: false, width: 1f);
        }
        if (_health < 0.999f)
        {
            var bar = new Rect2(-r, r + 2, 2 * r, 2.5f);
            DrawRect(bar, new Color(0, 0, 0, 0.7f));
            DrawRect(bar with { Size = new Vector2(2 * r * Mathf.Clamp(_health, 0, 1), 2.5f) },
                new Color(1 - _health, 0.3f + 0.6f * _health, 0.2f));
        }
        if (_selected)
        {
            DrawArc(Vector2.Zero, r + 3, 0, Mathf.Tau, 24, SelectionColour, 2f);
            var width = font.GetStringSize(_name, HorizontalAlignment.Left, -1, 12).X;
            DrawString(font, new Vector2(-width / 2, -r - 8), _name, HorizontalAlignment.Left, -1, 12, Colors.White);
        }
    }
}
