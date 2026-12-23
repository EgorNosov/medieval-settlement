using Godot;
using Settlement.Presentation.Interface;

namespace Settlement.Game.Controls;

/// <summary>Input actions are registered in code so key bindings live in one place. The player may give the actions of <see cref="Keys"/> other keys (stage R12e).</summary>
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
    public const string HideInterface = "hide_interface";
    public const string ShowMode = "show_mode";
    public const string DebugPanel = "debug_panel";
    public const string GameMenu = "game_menu";

    private static readonly KeyAction[] Changeable =
    [
        new(CameraUp, "Камера вгору", nameof(Key.W)),
        new(CameraDown, "Камера вниз", nameof(Key.S)),
        new(CameraLeft, "Камера ліворуч", nameof(Key.A)),
        new(CameraRight, "Камера праворуч", nameof(Key.D)),
        new(RotateLeft, "Повернути ліворуч", nameof(Key.Q)),
        new(RotateRight, "Повернути праворуч", nameof(Key.E)),
        new(TogglePause, "Пауза", nameof(Key.Space)),
        new(GameMenu, "Меню", nameof(Key.F10)),
        new(Speed1, "Швидкість 1", nameof(Key.Key1)),
        new(Speed2, "Швидкість 2", nameof(Key.Key2)),
        new(Speed3, "Швидкість 3", nameof(Key.Key3)),
        new(Road, "Дорога", nameof(Key.R)),
        new(Demolish, "Знесення", nameof(Key.X)),
        new(HideInterface, "Сховати інтерфейс", nameof(Key.H)),
        new(ShowMode, "Режим показу", nameof(Key.C)),
    ];

    /// <summary>Keys that always do the same, besides the ones the player chose.</summary>
    private static readonly (string Action, Key Key)[] Fixed =
    [
        (CameraLeft, Key.Left), (CameraRight, Key.Right), (CameraUp, Key.Up), (CameraDown, Key.Down), (Cancel, Key.Escape), (DebugPanel, Key.F9),
    ];

    /// <summary>A new set of keys, as at first.</summary>
    public static KeyMap Keys() => new(Changeable, Fixed.Select(f => f.Key.ToString()));

    public static bool IsKey(string name) => System.Enum.TryParse<Key>(name, out var key) && key != Key.None && key.ToString() == name;

    /// <summary>Puts the keys to work.</summary>
    public static void Apply(KeyMap keys)
    {
        foreach (var action in keys.Actions.Select(a => a.Id).Concat(Fixed.Select(f => f.Action)).Distinct())
        {
            if (InputMap.HasAction(action)) InputMap.ActionEraseEvents(action);
            else InputMap.AddAction(action);
        }
        foreach (var a in keys.Actions) Add(a.Id, System.Enum.Parse<Key>(keys[a.Id]));
        foreach (var (action, key) in Fixed) Add(action, key);

        static void Add(string action, Key key) => InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = key });
    }

    /// <summary>The key of an action in words, by its place on the keyboard (Latin letters).</summary>
    public static string Text(string action) =>
        InputMap.ActionGetEvents(action).OfType<InputEventKey>().FirstOrDefault() is { } e ? KeyText(e.PhysicalKeycode) : "";

    public static string KeyText(Key key) => key switch
    {
        Key.Space => "Пробіл",
        Key.Escape => "Esc",
        _ => OS.GetKeycodeString(key),
    };
}
