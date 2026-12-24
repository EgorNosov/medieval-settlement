using Godot;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI.Panels;

/// <summary>
/// The latest events at the lower left (stage R12c): a click brings the place into view and takes
/// the line away. The words are the history's (<see cref="HistoryReader"/>).
/// </summary>
public sealed partial class FeedPanel : HudPanel
{
    public const float FeedWidth = 460;

    private readonly List<Button> _lines = [];

    /// <summary>Key of the line that a year is over.</summary>
    public const string YearKey = "year-over";
    /// <summary>The player clicked that line.</summary>
    public event Action? YearRequested;

    public MessageFeed Feed { get; private set; } = null!;

    /// <summary>A window lies over the feed: the messages wait until it is closed.</summary>
    public bool Covered { get; set; }

    protected override void Build()
    {
        Feed = new MessageFeed(Shell.Art.Look.FeedLines, Shell.Art.Look.FeedSeconds);
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        GrowVertical = GrowDirection.Begin;
        OffsetLeft = 10;
        OffsetRight = 10 + FeedWidth;
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 3);
        AddChild(column);
        for (var i = 0; i < Shell.Art.Look.FeedLines; i++)
        {
            var slot = i;
            var line = AddButton(column, $"feed:{i}", "", () => Open(slot));
            line.ThemeTypeVariation = "FeedLine";
            line.Alignment = HorizontalAlignment.Left;
            line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            line.Visible = false;
            _lines.Add(line);
        }
    }

    /// <summary>The mouse is over a line.</summary>
    public bool Held => _lines.Any(b => b.IsVisibleInTree() && b.IsHovered());

    public override void Bind() => Feed.Clear();

    public override void _Process(double delta)
    {
        if (Sim is null) return;
        // Under the mouse the lines stay: none goes away or moves up just as it is clicked.
        if (!Held && !Covered) Feed.Advance(delta);
        Refresh();
    }

    public override void Refresh()
    {
        var items = Feed.Items;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            line.Visible = i < items.Count;
            if (i >= items.Count) continue;
            var m = items[i];
            var text = m.Count > 1 ? $"{m.Text}  ×{m.Count}" : m.Text;
            if (line.Text != text)
            {
                line.Text = text;
                line.TooltipText = m.Key == YearKey ? "Відкрити літопис" : m.Place is null ? "Прибрати" : "Показати на карті";
                var colour = m.Bad ? Shell.Art.Bad : Shell.Art.Ink;
                foreach (var state in new[] { "font_color", "font_hover_color" }) line.AddThemeColorOverride(state, colour);
            }
            line.Modulate = new Color(1, 1, 1, (float)Math.Clamp(m.SecondsLeft, 0, 1)); // the last second fades
        }
        Visible = items.Count > 0 && !Covered;
    }

    private void Open(int slot)
    {
        if (slot >= Feed.Items.Count) return;
        var m = Feed.Items[slot];
        if (m.Key == YearKey) YearRequested?.Invoke();
        if (m.Place is { } place) ShowPlace(place);
        Feed.Remove(m.Id);
        Refresh();
    }
}
