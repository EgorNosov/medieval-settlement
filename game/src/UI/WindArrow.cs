using Godot;
using Settlement.Core.Geometry;
using Settlement.Presentation.Weather;

namespace Settlement.Game.UI;

/// <summary>Which way the wind blows on the screen (stage R10f): longer and thicker in a stronger wind, a dot in a calm.</summary>
public partial class WindArrow : Control
{
    private Vec2 _wind;

    public WindArrow(float size)
    {
        CustomMinimumSize = new Vector2(size, size);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Pass;
    }

    public WindArrow() : this(24) { }

    /// <summary>Direction shown now (screen, y down; its length is the strength).</summary>
    public Vector2 Shown { get; private set; }

    public void Show(Vec2 wind)
    {
        if (wind == _wind && Shown != Vector2.Zero) return;
        _wind = wind;
        var s = WeatherLook.OnScreen(wind);
        Shown = new Vector2((float)s.X, (float)s.Y);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var centre = Size / 2;
        var strength = Shown.Length();
        var colour = GetThemeColor("font_color", "Label");
        if (strength < 0.05f)
        {
            DrawCircle(centre, 2.5f, colour);
            return;
        }
        var dir = Shown / strength;
        var half = Size.X * (0.32f + 0.18f * Mathf.Min(1, strength));
        var tip = centre + dir * half;
        var head = Size.X * 0.34f;
        DrawLine(centre - dir * half, tip - dir * head * 0.7f, colour, 1.6f + 2f * strength, true);
        var side = new Vector2(-dir.Y, dir.X) * head * 0.6f;
        DrawColoredPolygon([tip, tip - dir * head + side, tip - dir * head - side], colour);
    }
}
