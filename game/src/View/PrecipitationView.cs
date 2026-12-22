using System;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Presentation.Weather;

namespace Settlement.Game.View;

/// <summary>
/// Falling rain or snow (stage R10d): one draw of a few thousand small quads in screen space, moved
/// by precipitation.gdshader. Three depth layers fall at their own speeds and pass by the camera as
/// it moves; how far each has come is added up here, so a change of the wind bends the fall without
/// jumps. Hidden (costs nothing) when nothing falls.
/// </summary>
public partial class PrecipitationView : Node2D
{
    private const float Margin = 80;
    private const int Layers = 3;

    private readonly bool _snow;
    private readonly ShaderMaterial _material = new() { Shader = GD.Load<Shader>("res://shaders/precipitation.gdshader") };
    private readonly QuadBatch _batch = new();
    private readonly double[] _x = new double[Layers];
    private readonly double[] _y = new double[Layers];
    private readonly Vector2[] _shift = new Vector2[Layers];
    private FallLook _look;
    private Vector2 _screen;
    private double _clock;

    public PrecipitationView() : this(false) { }

    public PrecipitationView(bool snow)
    {
        _snow = snow;
        Material = _material;
        Visible = false;
        _material.SetShaderParameter("snow", snow);
        _material.SetShaderParameter("margin", Margin);
    }

    /// <summary>How thick it falls now, 0..1 (for the automated test).</summary>
    public double Amount { get; private set; }
    /// <summary>Drops or flakes there are for a full-strength fall on this screen.</summary>
    public int Count { get; private set; }
    /// <summary>How far the nearest layer has come, pixels (wrapped).</summary>
    public Vector2 Shift => _shift[Layers - 1];

    public void SetLook(FallLook look)
    {
        _look = look;
        var c = Units.ToColor(look.Colour);
        c.A = (float)look.Opacity;
        _material.SetShaderParameter("colour", c);
        _screen = default;
    }

    /// <summary>Keeps the opened room dry (stage R11b): its rectangle on the screen and how far it is open.</summary>
    public void SetRoom(Rect2 room, float open)
    {
        _material.SetShaderParameter("room_open", open);
        if (open <= 0) return;
        var c = room.GetCenter();
        _material.SetShaderParameter("room", new Vector4(c.X, c.Y, Math.Max(1, room.Size.X / 2), Math.Max(1, room.Size.Y / 2)));
    }

    /// <param name="passed">Seconds of play gone by (0 on pause).</param>
    /// <param name="camera">How far the camera moved this frame, in screen pixels.</param>
    public void Advance(double amount, Core.Geometry.Vec2 screenWind, double passed, Vector2 camera, float zoom, Vector2 screen)
    {
        Amount = amount;
        Visible = amount > 0.005;
        if (!Visible) return;
        if (screen != _screen)
        {
            _screen = screen;
            QueueRedraw();
        }
        var scale = Math.Clamp(Math.Sqrt(zoom), 0.7, 1.7);
        var dir = _look.Direction(screenWind);
        var box = screen + new Vector2(2 * Margin, 2 * Margin);
        _clock = (_clock + passed) % 3600;
        for (var i = 0; i < Layers; i++)
        {
            var near = 0.6 + 0.25 * i;
            _x[i] = Wrap(_x[i] + dir.X * _look.Speed * scale * near * passed - camera.X * near, box.X);
            _y[i] = Wrap(_y[i] + dir.Y * _look.Speed * scale * near * passed - camera.Y * near, box.Y);
            _shift[i] = new Vector2((float)_x[i], (float)_y[i]);
        }
        _material.SetShaderParameter("shift", _shift);
        _material.SetShaderParameter("box", box);
        _material.SetShaderParameter("fall", new Vector2((float)dir.X, (float)dir.Y).Normalized());
        _material.SetShaderParameter("amount", (float)Math.Min(1.0, amount));
        _material.SetShaderParameter("size", (float)(_look.Size * scale));
        _material.SetShaderParameter("stretch", (float)Math.Clamp(Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y) * 0.8, 1, 4));
        _material.SetShaderParameter("clock", (float)_clock);
    }

    private static double Wrap(double v, double size) => ((v % size) + size) % size;

    public override void _Draw()
    {
        // As dense on any screen, within reason on very large ones.
        Count = (int)(_look.Count * Math.Clamp(_screen.X * _screen.Y / (1600.0 * 900), 0.25, 3));
        _batch.Clear();
        for (var i = 0; i < Count; i++)
        {
            float H(int salt) => (float)LightningShape.Hash(0x5241494E, i, salt);
            var at = new Vector2(H(1), H(2));
            _batch.Add(at, at, at, at, new Color(i % Layers / (float)(Layers - 1), (i + 0.5f) / Count, H(3)),
                new(-1, -1), new(1, -1), new(1, 1), new(-1, 1));
        }
        _batch.Draw(this);
    }
}
