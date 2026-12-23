using Godot;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Threats;

namespace Settlement.Game.UI.Panels;

/// <summary>The chronicle of the settlement, a year on a page: what came of it and its main events (a click shows the place).</summary>
public sealed partial class YearPanel : SidePanel
{
    private readonly List<Button> _lines = [];
    private IReadOnlyList<LogEntry> _shown = [];
    private Label _pageLabel = null!;
    private Label _summary = null!;
    private Label _note = null!;
    private int _year = 1;

    public int Year => _year;
    /// <summary>What people call a year that is over.</summary>
    public string NameOf(int year) => YearBook.NameOf(World, year, Shell.Art.Look.YearNames, Shell.Art.Look.QuietYear);
    public string PageTitle => _pageLabel.Text;
    public string Text => _summary.Text + "\n" + string.Join("\n", _lines.Where(b => b.Visible).Select(b => b.Text));
    public IReadOnlyList<LogEntry> Shown => _shown;

    protected override string Title => "Літопис поселення";

    protected override void Fill(VBoxContainer column)
    {
        var pages = AddRow(column);
        AddButton(pages, "year:older", "<", () => Turn(-1), "Попередній рік");
        _pageLabel = AddLabel(pages, "", 230);
        _pageLabel.HorizontalAlignment = HorizontalAlignment.Center;
        AddButton(pages, "year:newer", ">", () => Turn(1), "Наступний рік");
        _summary = AddBody(column, wrap: true);
        AddLabel(column, "Головні події");
        for (var i = 0; i < YearBook.MainEvents; i++)
        {
            var slot = i;
            var line = AddButton(column, $"year:{i}", "", () => { if (slot < _shown.Count && _shown[slot].Place is { } place) ShowPlace(place); });
            line.ThemeTypeVariation = "SectionHeader";
            line.Alignment = HorizontalAlignment.Left;
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _lines.Add(line);
        }
        _note = AddBody(column, wrap: true);
    }

    public override void Bind() => _year = YearBook.YearOf(Defs, World.Day);

    /// <summary>Opens the book at a year.</summary>
    public void Choose(int year) => _year = year;

    private void Turn(int step)
    {
        _year += step;
        Refresh();
    }

    public override void Refresh()
    {
        var (first, last) = (YearBook.First(World), YearBook.YearOf(Defs, World.Day));
        _year = Math.Clamp(_year, first, last);
        var page = YearBook.Of(World, _year);
        _pageLabel.Text = page.Over ? $"Рік {_year}: {NameOf(_year)}" : $"Рік {_year} (триває)";
        Buttons["year:older"].Disabled = _year == first;
        Buttons["year:newer"].Disabled = _year == last;
        _summary.Text = string.Join("\n", page.Summary);
        _shown = page.Events;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            line.Visible = i < _shown.Count;
            if (!line.Visible) continue;
            var e = _shown[i];
            line.Text = $"День {e.Day + 1}: {e.Text}" + (e.Count > 1 ? $"  ×{e.Count}" : "");
            line.TooltipText = e.Place is null ? "" : "Показати на карті";
            line.MouseDefaultCursorShape = e.Place is null ? CursorShape.Arrow : CursorShape.PointingHand;
            var colour = e.Bad ? Shell.Art.Bad : Shell.Art.Ink;
            foreach (var state in new[] { "font_color", "font_hover_color" }) line.AddThemeColorOverride(state, colour);
        }
        _note.Text = _shown.Count == 0 ? "Рік минає спокійно." : page.Whole ? "" : "Початку року журнал уже не пам'ятає.";
        _note.Visible = _note.Text.Length > 0;
    }
}
