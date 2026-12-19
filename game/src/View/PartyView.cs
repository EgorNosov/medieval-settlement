using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>
/// A faction's party on the map (stage 8): its people in the faction's colour around a small banner,
/// with a caption (kind and faction) and a health bar.
/// </summary>
public partial class PartyView : Node2D
{
    private static readonly Color SelectionColour = new(1f, 0.85f, 0.2f);

    private Color _colour;
    private string _caption = "";
    private int _count;
    private float _hp = 1f;
    private bool _selected;
    private bool _fighting;

    public string Caption => _caption;
    public int Count => _count;

    public static PartyView Create(Color colour) => new() { _colour = colour };

    /// <summary>Updates what is drawn; redraws only on a change.</summary>
    public void Show(string caption, int count, float hpShare, bool fighting)
    {
        if (caption == _caption && count == _count && Mathf.IsEqualApprox(hpShare, _hp, 0.01f) && fighting == _fighting) return;
        (_caption, _count, _hp, _fighting) = (caption, count, hpShare, fighting);
        QueueRedraw();
    }

    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; QueueRedraw(); }
    }

    public override void _Draw()
    {
        var s = Units.PixelsPerMetre;
        var spread = 2f * s;
        var r = 0.9f * s;
        for (var i = 0; i < _count; i++)
        {
            // A small column: two abreast.
            var p = new Vector2((i % 2 - 0.5f) * spread, (i / 2 - (_count - 1) / 4f) * spread);
            DrawCircle(p, r, _colour);
            DrawArc(p, r, 0, Mathf.Tau, 12, Colors.Black, 1f);
        }
        var top = -((_count + 1) / 2 * spread / 2 + 2.2f * s);
        DrawLine(new Vector2(0, top + 2f * s), new Vector2(0, top), new Color(0.3f, 0.2f, 0.1f), 1.5f);
        DrawRect(new Rect2(0, top, 2f * s, 1.3f * s), _colour);
        DrawRect(new Rect2(0, top, 2f * s, 1.3f * s), Colors.Black, filled: false, width: 1f);
        if (_selected) DrawArc(Vector2.Zero, (_count / 2 + 2) * spread, 0, Mathf.Tau, 28, SelectionColour, 2f);
        if (_fighting) DrawArc(Vector2.Zero, (_count / 2 + 1.5f) * spread, 0, Mathf.Tau, 28, new Color(0.9f, 0.2f, 0.1f, 0.8f), 1.5f);

        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(_caption, HorizontalAlignment.Left, -1, 12).X;
        var y = (_count + 1) / 2 * spread / 2 + 1.4f * s;
        DrawString(font, new Vector2(-width / 2, y + 10), _caption, HorizontalAlignment.Left, -1, 12, Colors.White);
        var bar = new Rect2(-width / 4, y + 13, width / 2, 3);
        DrawRect(bar, new Color(0.2f, 0.2f, 0.2f));
        DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * _hp, bar.Size.Y)), new Color(0.3f, 0.85f, 0.3f));
    }
}
