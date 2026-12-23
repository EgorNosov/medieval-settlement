using Godot;
using Settlement.Simulation.Threats;

namespace Settlement.Game.UI.Panels;

/// <summary>The settlement's history, newest first (stage R12d): a click on a line shows its place on the map.</summary>
public sealed partial class LogPanel : SidePanel
{
    private const int PageLines = 14;

    private readonly List<Button> _lines = [];
    private readonly LogEntry?[] _shown = new LogEntry?[PageLines];
    private Label _note = null!;
    private Label _pageLabel = null!;
    private int _page;

    /// <summary>The words of the page.</summary>
    public string Text => string.Join("\n", _lines.Where(b => b.Visible).Select(b => b.Text));
    public int Page => _page;
    public IReadOnlyList<LogEntry?> Shown => _shown;

    protected override string Title => "Журнал подій";

    protected override void Fill(VBoxContainer column)
    {
        var pages = AddRow(column);
        AddButton(pages, "log:newer", "<", () => Turn(-1), "Новіші");
        _pageLabel = AddLabel(pages, "", 90);
        _pageLabel.HorizontalAlignment = HorizontalAlignment.Center;
        AddButton(pages, "log:older", ">", () => Turn(1), "Давніші");
        _note = AddBody(column, wrap: true);
        for (var i = 0; i < PageLines; i++)
        {
            var slot = i;
            var line = AddButton(column, $"log:{i}", "", () => { if (_shown[slot]?.Place is { } place) ShowPlace(place); });
            line.ThemeTypeVariation = "SectionHeader";
            line.Alignment = HorizontalAlignment.Left;
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _lines.Add(line);
        }
    }

    public override void Bind() => _page = 0;

    private void Turn(int step)
    {
        _page += step;
        Refresh();
    }

    public override void Refresh()
    {
        var log = World.EventLog;
        var pages = Math.Max(1, (log.Count + PageLines - 1) / PageLines);
        _page = Math.Clamp(_page, 0, pages - 1);
        _pageLabel.Text = $"{_page + 1} з {pages}";
        Buttons["log:newer"].Disabled = _page == 0;
        Buttons["log:older"].Disabled = _page == pages - 1;
        _note.Text = log.Count == 0 ? "Поки що нічого не сталося." : World.ThreatsEnabled ? "" : "Напади й біди вимкнено.";
        _note.Visible = _note.Text.Length > 0;
        for (var i = 0; i < PageLines; i++)
        {
            var at = log.Count - 1 - _page * PageLines - i;
            var line = _lines[i];
            line.Visible = at >= 0;
            var entry = at >= 0 ? log[at] : null;
            if (entry is null || entry == _shown[i]) { _shown[i] = entry; continue; }
            _shown[i] = entry;
            line.Text = $"День {entry.Day + 1}: {entry.Text}" + (entry.Count > 1 ? $"  ×{entry.Count}" : "");
            line.TooltipText = entry.Place is null ? "" : "Показати на карті";
            line.MouseDefaultCursorShape = entry.Place is null ? CursorShape.Arrow : CursorShape.PointingHand;
            var colour = entry.Bad ? Shell.Art.Bad : Shell.Art.Ink;
            foreach (var state in new[] { "font_color", "font_hover_color" }) line.AddThemeColorOverride(state, colour);
        }
    }
}
