using Godot;

namespace Settlement.Game.UI.Panels;

/// <summary>Keys and mouse (the "?" button).</summary>
public sealed partial class HelpPanel : SidePanel
{
    private static readonly (string Keys, string What)[] Lines =
    [
        ("Камера", ""),
        ("WASD, стрілки, середня кнопка", "рухати"),
        ("Коліщатко", "ближче й далі"),
        ("Клік по мінікарті", "перенести камеру"),
        ("Дії", ""),
        ("Ліва кнопка", "вибрати, поставити"),
        ("Права кнопка, Esc", "скасувати"),
        ("Q, E", "повернути будівлю"),
        ("R", "дорога"),
        ("X", "знесення"),
        ("Час", ""),
        ("Пробіл", "пауза"),
        ("1, 2, 3", "швидкість"),
        ("Інше", ""),
        ("Esc, F10", "меню"),
        ("F9", "викликати подію (налагодження)"),
    ];

    protected override string Title => "Керування";

    protected override void Fill(VBoxContainer column)
    {
        GridContainer? grid = null;
        foreach (var (keys, what) in Lines)
        {
            if (what.Length == 0)
            {
                var head = AddBody(column, size: 15);
                head.Text = keys;
                grid = new GridContainer { Columns = 2 };
                grid.AddThemeConstantOverride("h_separation", 16);
                column.AddChild(grid);
                continue;
            }
            AddLabel(grid!, keys, 256).AddThemeColorOverride("font_color", Shell.Art.Faint);
            AddLabel(grid!, what);
        }
    }

    public override void Refresh() { }
}
