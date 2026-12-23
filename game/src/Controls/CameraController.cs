using Godot;
using Settlement.Core.Geometry;
using Settlement.Game.Bridge;

namespace Settlement.Game.Controls;

/// <summary>
/// Isometric map camera: WASD/arrows to pan, middle mouse drag, wheel zoom towards the cursor.
/// Camera motion is presentation only, so it uses real frame time (unaffected by game pause).
/// </summary>
public partial class CameraController : Camera2D
{
    [Export] public float PanSpeed = 900f;      // screen pixels per second
    [Export] public float MinZoom = 0.2f;
    [Export] public float MaxZoom = 4f;
    [Export] public float ZoomStep = 1.15f;

    /// <summary>Off while a menu is open: there the keys are typed, not steered with.</summary>
    public bool KeysEnabled { get; set; } = true;

    private double _mapWidth;
    private double _mapHeight;

    /// <summary>Map size in world metres: the ground under the screen centre stays on the map (a diamond on screen).</summary>
    public void SetMapBounds(double worldWidth, double worldHeight)
    {
        _mapWidth = worldWidth;
        _mapHeight = worldHeight;
    }

    private Vector2? _glide;

    /// <summary>Moves to a place softly; any camera key, drag or zoom of the player stops it.</summary>
    public void GlideTo(Vector2 pixels) => _glide = pixels;
    public bool Gliding => _glide is not null;

    // The show leads the camera: it follows softly, speeding up and slowing down.
    private (Vector2 At, float Zoom, float Smooth)? _led;
    private Vector2 _speed;
    private float _zoomSpeed;

    public bool Led => _led is not null;

    /// <summary>
    /// Goes softly after a place and a zoom, call after call (the place may move); a far one is
    /// reached from higher up. Null lets the camera go.
    /// </summary>
    public void Lead((Vector2 At, float Zoom, float Smooth)? target)
    {
        if (_led is null || target is null) (_speed, _zoomSpeed) = (Vector2.Zero, 0);
        _led = target;
        _glide = null;
    }

    private void FollowLead(Vector2 at, float zoom, float smooth, float dt)
    {
        var far = Position.DistanceTo(at);
        var high = Mathf.Min(zoom, Mathf.Max(0.5f, GetViewportRect().Size.X / Mathf.Max(1, far)));
        Position = new Vector2(Damp(Position.X, at.X, ref _speed.X, smooth, dt), Damp(Position.Y, at.Y, ref _speed.Y, smooth, dt));
        var z = Mathf.Exp(Damp(Mathf.Log(Zoom.X), Mathf.Log(high), ref _zoomSpeed, smooth, dt));
        Zoom = Vector2.One * Mathf.Clamp(z, MinZoom, MaxZoom);
        ClampPosition();
    }

    /// <summary>A critically damped spring, exact for any step.</summary>
    private static float Damp(float x, float goal, ref float speed, float smooth, float dt)
    {
        var w = 2 / smooth;
        var fade = Mathf.Exp(-w * dt);
        var off = x - goal;
        var push = (speed + w * off) * dt;
        speed = (speed - w * push) * fade;
        return goal + (off + push) * fade;
    }

    public void CenterOn(Vector2 pixels)
    {
        _glide = null;
        Position = pixels;
        ClampPosition();
    }

    public override void _Process(double delta)
    {
        if (_led is { } led)
        {
            FollowLead(led.At, led.Zoom, led.Smooth, (float)delta);
            return;
        }
        var dir = KeysEnabled ? Input.GetVector(InputActions.CameraLeft, InputActions.CameraRight, InputActions.CameraUp, InputActions.CameraDown) : Vector2.Zero;
        if (dir != Vector2.Zero) _glide = null;
        if (_glide is { } target)
        {
            Position = Position.Lerp(target, 1 - Mathf.Exp(-5f * (float)delta));
            if (Position.DistanceTo(target) * Zoom.X < 2) _glide = null;
            ClampPosition();
        }
        if (dir == Vector2.Zero) return;
        Position += dir * PanSpeed * (float)delta / Zoom.X;
        ClampPosition();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } wheelUp:
                ZoomAt(wheelUp.Position, ZoomStep);
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } wheelDown:
                ZoomAt(wheelDown.Position, 1f / ZoomStep);
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Middle) != 0:
                _glide = null;
                Position -= motion.Relative / Zoom.X;
                ClampPosition();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    /// <summary>Zooms keeping the world point under <paramref name="screenPos"/> fixed.</summary>
    public void ZoomAt(Vector2 screenPos, float factor)
    {
        _glide = null;
        var half = GetViewportRect().Size / 2;
        var before = Position + (screenPos - half) / Zoom.X;
        var z = Mathf.Clamp(Zoom.X * factor, MinZoom, MaxZoom);
        Zoom = new Vector2(z, z);
        Position = before - (screenPos - half) / z;
        ClampPosition();
    }

    private void ClampPosition()
    {
        if (_mapWidth <= 0) return;
        var p = Units.Iso.ClampToMap(new Vec2(Position.X, Position.Y), _mapWidth, _mapHeight);
        Position = Units.ToGodot(p);
    }
}
