using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>
/// A faction's camp on its map edge (stage 8): a palisade square with tents and the faction's banner.
/// Its road leaves from here for the faction's settlement.
/// </summary>
public partial class FactionMarkerView : Node2D
{
    private Color _colour = Colors.White;
    private string _label = "";
    private float _size = 14;
    private bool _war;

    public string Label => _label;
    public bool AtWar => _war;
    /// <summary>Side of the camp, metres.</summary>
    public float Size => _size;

    public static FactionMarkerView Create(Color colour, string settlement, float size)
    {
        return new FactionMarkerView { _colour = colour, _label = settlement, _size = size };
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
        var half = _size / 2 * s;
        var area = new Rect2(-half, -half, 2 * half, 2 * half);
        DrawRect(area, new Color(0.55f, 0.45f, 0.3f, 0.45f));
        DrawRect(area, _war ? new Color(0.9f, 0.2f, 0.1f) : new Color(0.4f, 0.28f, 0.15f), filled: false, width: 3f);

        // Tents in the faction's colour around the banner.
        foreach (var (x, y) in new[] { (-0.28f, -0.25f), (0.28f, -0.2f), (-0.22f, 0.27f), (0.3f, 0.3f) })
        {
            var c = new Vector2(x * 2 * half, y * 2 * half);
            var t = 1.4f * s;
            var tent = new[] { c + new Vector2(0, -t), c + new Vector2(t, t * 0.8f), c + new Vector2(-t, t * 0.8f) };
            DrawColoredPolygon(tent, _colour.Darkened(0.15f));
            DrawPolyline([.. tent, tent[0]], Colors.Black, 1f);
        }

        DrawLine(new Vector2(0, 1.5f * s), new Vector2(0, -3f * s), new Color(0.3f, 0.2f, 0.1f), 2f);
        DrawRect(new Rect2(0, -3f * s, 2.4f * s, 1.5f * s), _colour);
        DrawRect(new Rect2(0, -3f * s, 2.4f * s, 1.5f * s), Colors.Black, filled: false, width: 1f);
        var font = ThemeDB.FallbackFont;
        var text = _war ? _label + " (війна)" : _label;
        var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, 13).X;
        DrawString(font, new Vector2(-width / 2, half + 14), text, HorizontalAlignment.Left, -1, 13, _war ? new Color(1f, 0.5f, 0.4f) : Colors.White);
    }
}
