using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>A faction's banner on the map edge where its road leaves for its settlement (stage 7).</summary>
public partial class FactionMarkerView : Node2D
{
    private Color _colour = Colors.White;
    private string _label = "";
    private bool _war;

    public string Label => _label;
    public bool AtWar => _war;

    public static FactionMarkerView Create(Color colour, string settlement)
    {
        return new FactionMarkerView { _colour = colour, _label = settlement };
    }

    public void SetWar(bool war)
    {
        if (war == _war) return;
        _war = war;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var s = Units.PixelsPerMetre;
        if (_war) DrawCircle(Vector2.Zero, 3.2f * s, new Color(0.9f, 0.15f, 0.1f, 0.35f));
        DrawLine(new Vector2(0, 1.5f * s), new Vector2(0, -3f * s), new Color(0.3f, 0.2f, 0.1f), 2f);
        DrawRect(new Rect2(0, -3f * s, 2.4f * s, 1.5f * s), _colour);
        DrawRect(new Rect2(0, -3f * s, 2.4f * s, 1.5f * s), Colors.Black, filled: false, width: 1f);
        var font = ThemeDB.FallbackFont;
        var text = _war ? _label + " (війна)" : "→ " + _label;
        var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, 13).X;
        DrawString(font, new Vector2(-width / 2, 3f * s), text, HorizontalAlignment.Left, -1, 13, _war ? new Color(1f, 0.5f, 0.4f) : Colors.White);
    }
}
