using System;
using Godot;
using Settlement.Game.Bridge;

namespace Settlement.Game.View;

/// <summary>The bell under a belfry's roof: hangs still, swings while it tolls (looks only).</summary>
public partial class BellView : Node2D
{
    private const double Metres = 1.05;       // height of the bell
    private const double SwingSeconds = 1.6;  // there and back
    private const float MostAngle = 0.55f;    // radians
    private static readonly Color Bronze = new(0.62f, 0.46f, 0.2f), Light = new(0.85f, 0.68f, 0.35f), Dark = new(0.33f, 0.23f, 0.1f);

    private float _angle;
    /// <summary>It tolls now (for the autotest and the sound).</summary>
    public bool Tolling { get; private set; }
    public float Angle => _angle;
    /// <summary>How often the clapper has struck, counted from the beginning of time: once at each end of the swing.</summary>
    public long Strokes { get; private set; }

    public void Swing(bool tolls, double gameTime)
    {
        Tolling = tolls;
        Strokes = (long)Math.Floor(gameTime / SwingSeconds * 2 + 0.5);
        var angle = tolls ? MostAngle * (float)Mathf.Sin(gameTime * Mathf.Tau / SwingSeconds) : 0;
        if (Mathf.Abs(angle - _angle) < 0.01f && (angle != 0 || _angle == 0)) return;
        _angle = angle;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var h = Units.ToPixels(Metres * Units.Iso.HeightScale);
        var r = h * 0.42f;
        DrawLine(new Vector2(-r * 1.6f, 0), new Vector2(r * 1.6f, 0), Dark, h * 0.12f); // the beam it hangs from
        DrawSetTransform(Vector2.Zero, _angle, Vector2.One);
        DrawLine(new Vector2(0, h * 0.7f), new Vector2(0, h * 1.02f), Dark, h * 0.09f); // the clapper
        DrawCircle(new Vector2(0, h * 1.02f), h * 0.08f, Dark, true, -1, true);
        Vector2[] body = [new(-r * 0.35f, h * 0.05f), new(r * 0.35f, h * 0.05f), new(r * 0.55f, h * 0.25f), new(r * 0.62f, h * 0.65f), new(r, h * 0.9f), new(-r, h * 0.9f), new(-r * 0.62f, h * 0.65f), new(-r * 0.55f, h * 0.25f)];
        DrawColoredPolygon(body, Bronze);
        DrawColoredPolygon([new(-r * 0.28f, h * 0.08f), new(0, h * 0.08f), new(-r * 0.1f, h * 0.88f), new(-r * 0.6f, h * 0.88f), new(-r * 0.4f, h * 0.62f)], Light);
        DrawLine(new Vector2(-r, h * 0.9f), new Vector2(r, h * 0.9f), Dark, h * 0.06f);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }
}
