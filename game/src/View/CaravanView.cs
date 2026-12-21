using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>Placeholder merchant caravan: a covered cart with two wheels and a pack animal.</summary>
public partial class CaravanView : Node2D
{
    private Marks? _marks;
    /// <summary>Whose merchants these are, shown under the word "Каравана".</summary>
    public string Merchant { get; set; } = "";

    public override void _Draw()
    {
        var s = Units.PixelsPerMetre;
        var cart = new Rect2(-1.6f * s, -1f * s, 3.2f * s, 2f * s);
        DrawRect(cart, new Color(0.55f, 0.36f, 0.2f));
        DrawRect(cart.Grow(-0.3f * s), new Color(0.9f, 0.85f, 0.7f)); // canvas cover
        DrawRect(cart, new Color(0.2f, 0.12f, 0.05f), filled: false, width: 1.5f);
        DrawCircle(new Vector2(-1f * s, 1.1f * s), 0.45f * s, new Color(0.25f, 0.15f, 0.08f));
        DrawCircle(new Vector2(1f * s, 1.1f * s), 0.45f * s, new Color(0.25f, 0.15f, 0.08f));
        DrawCircle(new Vector2(2.4f * s, 0), 0.7f * s, new Color(0.45f, 0.3f, 0.2f)); // the ox
        if (_marks is null)
        {
            _marks = new Marks(DrawMarks);
            AddChild(_marks);
        }
        _marks.QueueRedraw();
    }

    /// <summary>The caravan's caption: not darkened by the scene light.</summary>
    private void DrawMarks(Marks m)
    {
        var s = Units.PixelsPerMetre;
        var font = ThemeDB.FallbackFont;
        var label = Merchant.Length > 0 ? "Каравана · " + Merchant : "Каравана";
        var width = font.GetStringSize(label, HorizontalAlignment.Left, -1, 12).X;
        m.DrawString(font, new Vector2(-width / 2, -1.4f * s), label, HorizontalAlignment.Left, -1, 12, Colors.White);
    }
}
