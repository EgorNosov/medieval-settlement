using System.Linq;
using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>
/// A faction's camp on its map edge (stage 8): a palisade square with tents and the faction's banner.
/// Its road leaves from here for the faction's settlement.
/// </summary>
public partial class FactionMarkerView : Node2D
{
    private Marks? _marks;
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

    private bool _far;
    /// <summary>Seen from afar: the name is written by <see cref="FarMarksView"/>, over the woods.</summary>
    public bool Far
    {
        get => _far;
        set { if (_far == value) return; _far = value; _marks?.QueueRedraw(); }
    }

    /// <summary>The name with the war, and its colour.</summary>
    public string Caption => _war ? _label + " (війна)" : _label;
    public Color CaptionColour => _war ? new Color(1f, 0.5f, 0.4f) : Colors.White;

    public void SetWar(bool war)
    {
        if (war == _war) return;
        _war = war;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // The camp square lies on the ground: draw its projected diamond, then tents and banner standing up.
        var half = _size / 2.0;
        Vector2 At(double x, double y, double z = 0) => Units.ScreenOffset(new Vec2(x, y), z);
        var area = new[] { At(-half, -half), At(half, -half), At(half, half), At(-half, half) };
        DrawColoredPolygon(area, new Color(0.55f, 0.45f, 0.3f, 0.45f));
        DrawPolyline([.. area, area[0]], _war ? new Color(0.9f, 0.2f, 0.1f) : new Color(0.4f, 0.28f, 0.15f), 3f, true);

        // Tents in the faction's colour around the banner, back ones first.
        var tents = new[] { (-0.28, -0.25), (0.28, -0.2), (-0.22, 0.27), (0.3, 0.3) }
            .Select(t => (X: t.Item1 * _size, Y: t.Item2 * _size)).OrderBy(t => t.X + t.Y);
        foreach (var (x, y) in tents)
        {
            const double r = 1.4;
            var left = At(x - r, y + r);
            var right = At(x + r, y - r);
            var front = At(x + r, y + r);
            var apex = At(x, y, 2.2);
            DrawColoredPolygon([left, front, apex], _colour.Darkened(0.05f));
            DrawColoredPolygon([front, right, apex], _colour.Darkened(0.35f));
            DrawPolyline([left, front, right, apex, left], Colors.Black, 1f, true);
        }

        var pole = At(0, 0, 4.5);
        DrawLine(Vector2.Zero, pole, new Color(0.3f, 0.2f, 0.1f), 2f);
        var s = Units.PixelsPerMetre;
        DrawRect(new Rect2(pole, new Vector2(2.4f * s, 1.5f * s)), _colour);
        DrawRect(new Rect2(pole, new Vector2(2.4f * s, 1.5f * s)), Colors.Black, filled: false, width: 1f);
        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>The camp's name: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        if (_far) return;
        var half = _size / 2.0;
        var font = ThemeDB.FallbackFont;
        var width = font.GetStringSize(Caption, HorizontalAlignment.Left, -1, 13).X;
        m.DrawString(font, new Vector2(-width / 2, Units.ScreenOffset(new Vec2(half, half)).Y + 14), Caption, HorizontalAlignment.Left, -1, 13, CaptionColour);
    }
}
