using Godot;

namespace Settlement.Game.Controls;

/// <summary>
/// Top-down camera: WASD/arrows to pan, middle mouse drag, wheel zoom towards the cursor.
/// Camera motion is presentation only, so it uses real frame time (unaffected by game pause).
/// </summary>
public partial class CameraController : Camera2D
{
    [Export] public float PanSpeed = 900f;      // screen pixels per second
    [Export] public float MinZoom = 0.2f;
    [Export] public float MaxZoom = 4f;
    [Export] public float ZoomStep = 1.15f;

    private Vector2 _mapSize;

    public void SetMapBounds(Vector2 sizePixels) => _mapSize = sizePixels;

    public void CenterOn(Vector2 pixels)
    {
        Position = pixels;
        ClampPosition();
    }

    public override void _Process(double delta)
    {
        var dir = Input.GetVector(InputActions.CameraLeft, InputActions.CameraRight, InputActions.CameraUp, InputActions.CameraDown);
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
                Position -= motion.Relative / Zoom.X;
                ClampPosition();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    /// <summary>Zooms keeping the world point under <paramref name="screenPos"/> fixed.</summary>
    public void ZoomAt(Vector2 screenPos, float factor)
    {
        var half = GetViewportRect().Size / 2;
        var before = Position + (screenPos - half) / Zoom.X;
        var z = Mathf.Clamp(Zoom.X * factor, MinZoom, MaxZoom);
        Zoom = new Vector2(z, z);
        Position = before - (screenPos - half) / z;
        ClampPosition();
    }

    private void ClampPosition()
    {
        if (_mapSize == Vector2.Zero) return;
        Position = new Vector2(Mathf.Clamp(Position.X, 0, _mapSize.X), Mathf.Clamp(Position.Y, 0, _mapSize.Y));
    }
}
