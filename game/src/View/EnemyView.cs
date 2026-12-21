using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Placeholder enemy: a disc of the enemy's colour with a red rim, its letter and a health bar.</summary>
public partial class EnemyView : Node2D
{
    private static readonly Color Rim = new(0.9f, 0.15f, 0.1f);
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private Color _colour;
    private string _label = "";
    private string _name = "";
    private float _radius;
    private float _hp = 1f;
    private Color? _loot;
    private bool _selected;
    private Marks? _marks;

    /// <summary>Bigger enemies (more hit points) are drawn bigger.</summary>
    public static EnemyView Create(Color colour, string label, string name, double maxHp) =>
        new() { _colour = colour, _label = label, _name = name, _radius = Units.ToPixels(Mathf.Clamp(0.6 + maxHp / 400.0, 0.8, 1.8)) };

    /// <summary>Share of hit points left, 0..1.</summary>
    public float HpShare
    {
        get => _hp;
        set { if (Mathf.IsEqualApprox(_hp, value, 0.01f)) return; _hp = value; QueueRedraw(); }
    }

    /// <summary>Colour of stolen goods carried, null when empty-handed.</summary>
    public Color? Loot
    {
        get => _loot;
        set { if (_loot == value) return; _loot = value; QueueRedraw(); }
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; QueueRedraw(); }
    }

    public override void _Draw()
    {
        var r = _radius;
        DrawCircle(Vector2.Zero, r, _colour);
        DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 20, Rim, 2f);
        var font = ThemeDB.FallbackFont;
        var size = (int)Mathf.Clamp(r * 1.3f, 8, 20);
        var w = font.GetStringSize(_label, HorizontalAlignment.Left, -1, size).X;
        DrawString(font, new Vector2(-w / 2, size * 0.35f), _label, HorizontalAlignment.Left, -1, size, Colors.White);

        if (_loot is { } loot)
        {
            var s = r * 0.8f;
            var sack = new Rect2(r * 0.4f, -r * 1.3f, s, s);
            DrawRect(sack, loot);
            DrawRect(sack, loot.Darkened(0.5f), filled: false, width: 1f);
        }

        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>Health bar, selection and name: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        var r = _radius;
        var font = ThemeDB.FallbackFont;
        if (_hp < 0.999f)
        {
            var bar = new Rect2(-r, -r - 6, 2 * r, 3);
            m.DrawRect(bar, new Color(0, 0, 0, 0.7f));
            m.DrawRect(bar with { Size = new Vector2(2 * r * Mathf.Clamp(_hp, 0, 1), 3) }, new Color(0.9f, 0.2f, 0.15f));
        }

        if (_selected)
        {
            m.DrawArc(Vector2.Zero, r + 3, 0, Mathf.Tau, 24, SelectionColour, 2f);
            var nw = font.GetStringSize(_name, HorizontalAlignment.Left, -1, 12).X;
            m.DrawString(font, new Vector2(-nw / 2, -r - 10), _name, HorizontalAlignment.Left, -1, 12, Colors.White);
        }
    }
}
