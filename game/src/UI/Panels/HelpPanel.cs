using Godot;
using Settlement.Game.Controls;

namespace Settlement.Game.UI.Panels;

/// <summary>Keys and mouse (the "?" button).</summary>
public sealed partial class HelpPanel : SidePanel
{
    /// <summary>The keys are read when the panel opens: the player may change them.</summary>
    private static readonly (Func<string> Keys, string What)[] Lines =
    [
        (() => "", "Камера"),
        (() => $"{Key(InputActions.CameraUp)}, {Key(InputActions.CameraLeft)}, {Key(InputActions.CameraDown)}, {Key(InputActions.CameraRight)}, стрілки, середня кнопка", "рухати"),
        (() => "Коліщатко", "ближче й далі"),
        (() => "Клік по мінікарті", "перенести камеру"),
        (() => "Ctrl+1…5", "запам'ятати місце"),
        (() => "Shift+1…5", "повернутися до нього"),
        (() => "", "Дії"),
        (() => "Ліва кнопка", "вибрати, поставити"),
        (() => "Права кнопка, Esc", "скасувати"),
        (() => $"{Key(InputActions.RotateLeft)}, {Key(InputActions.RotateRight)}", "повернути будівлю"),
        (() => Key(InputActions.Road), "дорога"),
        (() => Key(InputActions.Demolish), "знесення"),
        (() => "", "Час"),
        (() => Key(InputActions.TogglePause), "пауза"),
        (() => $"{Key(InputActions.Speed1)}, {Key(InputActions.Speed2)}, {Key(InputActions.Speed3)}", "швидкість"),
        (() => "", "Інше"),
        (() => $"Esc, {Key(InputActions.GameMenu)}", "меню"),
        (() => Key(InputActions.HideInterface), "сховати інтерфейс"),
        (() => Key(InputActions.ShowMode), "режим показу: камера гуляє сама"),
        (() => "F9", "викликати подію (налагодження)"),
    ];

    private readonly List<(Label Label, Func<string> Keys)> _keys = [];

    protected override string Title => "Керування";

    private static string Key(string action) => InputActions.Text(action);

    protected override void Fill(VBoxContainer column)
    {
        GridContainer? grid = null;
        foreach (var (keys, what) in Lines)
        {
            if (keys().Length == 0)
            {
                AddBody(column, size: 15).Text = what;
                grid = new GridContainer { Columns = 2 };
                grid.AddThemeConstantOverride("h_separation", 16);
                column.AddChild(grid);
                continue;
            }
            var label = AddLabel(grid!, keys(), 256);
            label.AddThemeColorOverride("font_color", Shell.Art.Faint);
            _keys.Add((label, keys));
            AddLabel(grid!, what);
        }
    }

    public override void Refresh()
    {
        foreach (var (label, keys) in _keys) label.Text = keys();
    }
}
