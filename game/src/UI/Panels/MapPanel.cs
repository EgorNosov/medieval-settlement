using Godot;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI.Panels;

/// <summary>The lower right corner (stage R12d): the small map, its switch and the filters that colour the buildings.</summary>
public sealed partial class MapPanel : HudPanel
{
    private static readonly (MapFilter Filter, string Key, string Text, string Hint)[] Filters =
    [
        (MapFilter.Wear, "filter:wear", "Знос", "Колір будівель — їхній знос: червоні час лагодити"),
        (MapFilter.Mood, "filter:mood", "Настрій", "Колір хат — настрій мешканців: червоні нещасливі"),
        (MapFilter.Stock, "filter:stock", "Запаси", "Склади: червоні повні. Майстерні: червоні без сировини, число — на скільки разів її вистачить"),
    ];

    private Minimap _minimap = null!;

    /// <summary>The switch was clicked.</summary>
    public event Action? Toggled;

    public Minimap Minimap => _minimap;

    public bool MapShown
    {
        get => _minimap.Visible;
        set
        {
            _minimap.Visible = value;
            Buttons["map:toggle"].SetPressedNoSignal(value);
        }
    }

    protected override void Build()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        GrowHorizontal = GrowDirection.Begin;
        GrowVertical = GrowDirection.Begin;
        var column = new VBoxContainer();
        AddChild(column);
        var row = AddRow(column);
        AddButton(row, "map:toggle", "Карта", () => Toggled?.Invoke(), "Показати або сховати мінікарту").ToggleMode = true;
        foreach (var (filter, key, text, hint) in Filters)
            AddButton(row, key, text, () => Choose(Tools.WorldView.Filter == filter ? MapFilter.None : filter), hint).ToggleMode = true;
        foreach (var child in row.GetChildren()) ((Button)child).AddThemeFontSizeOverride("font_size", 13);
        _minimap = new Minimap(Shell);
        column.AddChild(_minimap);
    }

    public override void Bind()
    {
        Choose(MapFilter.None);
        _minimap.Bind();
    }

    private void Choose(MapFilter filter)
    {
        Tools.WorldView.Filter = filter;
        Refresh();
    }

    public override void Refresh()
    {
        foreach (var (filter, key, _, _) in Filters) Buttons[key].SetPressedNoSignal(Tools.WorldView.Filter == filter);
        _minimap.QueueRedraw();
    }
}
