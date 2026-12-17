using Godot;

namespace Settlement.Game.Controls;

/// <summary>Input actions are registered in code so key bindings live in one place.</summary>
public static class InputActions
{
    public const string CameraLeft = "camera_left";
    public const string CameraRight = "camera_right";
    public const string CameraUp = "camera_up";
    public const string CameraDown = "camera_down";
    public const string RotateLeft = "rotate_left";
    public const string RotateRight = "rotate_right";
    public const string Cancel = "cancel";
    public const string TogglePause = "toggle_pause";
    public const string Speed1 = "speed_1";
    public const string Speed2 = "speed_2";
    public const string Speed3 = "speed_3";
    public const string Demolish = "tool_demolish";
    public const string Road = "tool_road";
    public const string DebugPanel = "debug_panel";
    public const string GameMenu = "game_menu";

    public static void Register()
    {
        Add(CameraLeft, Key.A, Key.Left);
        Add(CameraRight, Key.D, Key.Right);
        Add(CameraUp, Key.W, Key.Up);
        Add(CameraDown, Key.S, Key.Down);
        Add(RotateLeft, Key.Q);
        Add(RotateRight, Key.E);
        Add(Cancel, Key.Escape);
        Add(TogglePause, Key.Space);
        Add(Speed1, Key.Key1);
        Add(Speed2, Key.Key2);
        Add(Speed3, Key.Key3);
        Add(Demolish, Key.X);
        Add(Road, Key.R);
        Add(DebugPanel, Key.F9);
        Add(GameMenu, Key.F10);
    }

    private static void Add(string action, params Key[] keys)
    {
        if (InputMap.HasAction(action)) return;
        InputMap.AddAction(action);
        foreach (var key in keys)
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
    }
}
