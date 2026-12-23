using Godot;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Threats;

namespace Settlement.Game.UI.Panels;

/// <summary>The settlement's history, newest first (stage R12d): a click on a line shows its place on the map.</summary>
public sealed partial class LogPanel : SidePanel
{
    private const int PageLines = 14;

    private static readonly (HistoryKind Kind, string Key, string Text)[] Kinds =
    [
        (HistoryKind.All, "logf:all", "Усе"), (HistoryKind.Trouble, "logf:trouble", "Біди"),
        (HistoryKind.Building, "logf:building", "Будівництво"), (HistoryKind.Diplomacy, "logf:diplomacy", "Дипломатія"),
    ];

    private HistoryKind _kind;
    private readonly List<Button> _lines = [];
    private readonly LogEntry?[] _shown = new LogEntry?[PageLines];
    private Label _note = null!;
    private Label _pageLabel = null!;
    private int _page;

    /// <summary>The words of the page.</summary>
    public string Text => string.Join("\n", _lines.Where(b => b.Visible).Select(b => b.Text));
    public int Page => _page;
    public IReadOnlyList<LogEntry?> Shown => _shown;

    /// <summary>The player wants the chronicle by years.</summary>
    public event Action? YearsRequested;

    protected override string Title => "Журнал подій";

    protected override void Fill(VBoxContainer column)
    {
        var kinds = AddFlow(column);
        foreach (var (kind, key, text) in Kinds) AddButton(kinds, key, text, () => { _kind = kind; _page = 0; Refresh(); }).ToggleMode = true;
        var pages = AddRow(column);
        AddButton(pages, "log:newer", "<", () => Turn(-1), "Новіші");
        _pageLabel = AddLabel(pages, "", 90);
        _pageLabel.HorizontalAlignment = HorizontalAlignment.Center;
        AddButton(pages, "log:older", ">", () => Turn(1), "Давніші");
        AddButton(pages, "log:years", "Літопис років", () => YearsRequested?.Invoke(), "Головні події кожного року на одній сторінці");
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

    public HistoryKind Kind => _kind;

    public override void Bind() => (_page, _kind) = (0, HistoryKind.All);

    private void Turn(int step)
    {
        _page += step;
        Refresh();
    }

    public override void Refresh()
    {
        var log = _kind == HistoryKind.All ? World.EventLog : World.EventLog.Where(e => HistoryFilter.Shows(Defs, e, _kind)).ToList();
        foreach (var (kind, key, _) in Kinds) Buttons[key].SetPressedNoSignal(kind == _kind);
        var pages = Math.Max(1, (log.Count + PageLines - 1) / PageLines);
        _page = Math.Clamp(_page, 0, pages - 1);
        _pageLabel.Text = $"{_page + 1} з {pages}";
        Buttons["log:newer"].Disabled = _page == 0;
        Buttons["log:older"].Disabled = _page == pages - 1;
        _note.Text = log.Count == 0 ? _kind == HistoryKind.All ? "Поки що нічого не сталося." : "Такого ще не було." : World.ThreatsEnabled ? "" : "Напади й біди вимкнено.";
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
