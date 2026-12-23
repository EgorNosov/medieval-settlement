using Godot;

namespace Settlement.Game.UI;

/// <summary>A horizontal bar, 0..1.</summary>
public sealed partial class Meter : Control
{
    private double _share = -1;
    private Color _fill;
    private readonly UiArt _art;

    public Meter() : this(null!) { }

    public Meter(UiArt art)
    {
        _art = art;
        CustomMinimumSize = new Vector2(60, 10);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void Show(double share, Color fill)
    {
        share = Math.Clamp(share, 0, 1);
        if (Math.Abs(share - _share) < 1e-3 && fill == _fill) return;
        (_share, _fill) = (share, fill);
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(_art.Ink, 0.75f));
        var inner = new Rect2(1, 1, Size.X - 2, Size.Y - 2);
        DrawRect(inner, new Color(_art.Faint, 1).Lightened(0.45f));
        DrawRect(inner with { Size = new Vector2(inner.Size.X * (float)Math.Max(0, _share), inner.Size.Y) }, _fill);
    }
}

/// <summary>Rows "words, bar, value"; rows are kept and reused, so nothing flickers.</summary>
public sealed partial class BarList : GridContainer
{
    private readonly UiArt _art;
    private readonly List<(Label Name, Meter Meter, Label Value)> _rows = [];

    public BarList() : this(null!) { }

    public BarList(UiArt art)
    {
        _art = art;
        Columns = 3;
        AddThemeConstantOverride("h_separation", 8);
        AddThemeConstantOverride("v_separation", 1);
    }

    public void Show(IReadOnlyList<InfoBar> bars)
    {
        while (_rows.Count < bars.Count)
        {
            var row = (Text(130), new Meter(_art), Text(78));
            AddChild(row.Item1);
            AddChild(row.Item2);
            AddChild(row.Item3);
            _rows.Add(row);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            var (name, meter, value) = _rows[i];
            name.Visible = meter.Visible = value.Visible = i < bars.Count;
            if (i >= bars.Count) continue;
            var bar = bars[i];
            name.Text = bar.Label;
            value.Text = bar.Value;
            meter.Show(bar.Share, bar.Tone switch { BarTone.Good => _art.Good, BarTone.Middling => _art.Accent, BarTone.Bad => _art.Bad, _ => _art.Wood });
            value.AddThemeColorOverride("font_color", bar.Tone == BarTone.Bad ? _art.Bad : _art.Ink);
        }
        Visible = bars.Count > 0;
    }

    private static Label Text(float width)
    {
        var label = new Label { CustomMinimumSize = new Vector2(width, 0), VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", 14);
        return label;
    }
}

/// <summary>
/// Shows a <see cref="PanelInfo"/>: head, bars and folding sections. Controls are reused between
/// refreshes, so a click on a header is never lost. Which sections are folded is shared by all views.
/// </summary>
public sealed partial class InfoView : VBoxContainer
{
    private sealed record Part(Button Header, BarList Bars, Label Text);

    private readonly HudShell _shell;
    private readonly bool _named;
    private readonly Label _head;
    private readonly BarList _bars;
    private readonly Dictionary<string, Part> _parts = new();

    public InfoView() : this(null!, 0, false) { }

    /// <param name="named">Register the section headers among the named buttons ("fold:key").</param>
    public InfoView(HudShell shell, float width, bool named)
    {
        _shell = shell;
        _named = named;
        CustomMinimumSize = new Vector2(width, 0);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 3);
        _head = Words();
        AddChild(_head);
        _bars = new BarList(shell.Art);
        AddChild(_bars);
    }

    public PanelInfo? Info { get; private set; }

    public void Show(PanelInfo info)
    {
        Info = info;
        Say(_head, info.Head);
        _bars.Show(info.Bars);
        foreach (var (key, part) in _parts)
            if (info.Sections.All(s => s.Key != key)) part.Header.Visible = part.Bars.Visible = part.Text.Visible = false;
        var at = 2;
        foreach (var section in info.Sections)
        {
            if (!_parts.TryGetValue(section.Key, out var part)) _parts[section.Key] = part = Add(section.Key);
            foreach (var control in new Control[] { part.Header, part.Bars, part.Text })
            {
                if (control.GetIndex() != at) MoveChild(control, at);
                at++;
            }
            var open = _shell.IsOpen(section);
            part.Header.Text = $"{(open ? "−" : "+")}  {section.Title}";
            part.Header.Visible = true;
            part.Bars.Show(section.Bars);
            Say(part.Text, section.Text);
            part.Bars.Visible &= open;
            part.Text.Visible &= open;
        }
    }

    private Part Add(string key)
    {
        var header = new Button { Name = "fold_" + key, FocusMode = FocusModeEnum.None, Alignment = HorizontalAlignment.Left, ThemeTypeVariation = "SectionHeader" };
        header.Pressed += () =>
        {
            if (Info?.Sections.FirstOrDefault(s => s.Key == key) is not { } section) return;
            _shell.Fold(section);
            Show(Info);
        };
        var part = new Part(header, new BarList(_shell.Art), Words());
        AddChild(part.Header);
        AddChild(part.Bars);
        AddChild(part.Text);
        if (_named) _shell.Buttons["fold:" + key] = header;
        return part;
    }

    private static void Say(Label label, string text)
    {
        label.Text = text;
        label.Visible = text.Length > 0;
    }

    private static Label Words()
    {
        var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", 14);
        return label;
    }
}

/// <summary>As high as its content up to a limit; beyond that it scrolls.</summary>
public sealed partial class FitScroll : ScrollContainer
{
    private Control? _content;
    private float _limit = 600;

    public FitScroll()
    {
        HorizontalScrollMode = ScrollMode.Disabled;
        // Room for the bar whether it shows or not. Otherwise the panel widens with the bar, a wrapped line
        // gets shorter, the bar goes, the line breaks again... forever within one frame.
        VerticalScrollMode = ScrollMode.Reserve;
    }

    public void Hold(Control content)
    {
        _content = content;
        content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(content);
        content.MinimumSizeChanged += Fit;
        Fit();
    }

    public float Limit
    {
        get => _limit;
        set { _limit = value; Fit(); }
    }

    private void Fit()
    {
        if (_content is not null) CustomMinimumSize = new Vector2(0, Math.Min(_content.GetCombinedMinimumSize().Y, _limit));
    }
}
