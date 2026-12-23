using Godot;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Game.UI.Panels;

/// <summary>A building or a settler kept on the screen to compare with the selection (stage R12c).</summary>
public sealed partial class PinnedPanel : HudPanel
{
    private Label _title = null!;
    private InfoView _view = null!;

    public BuildingId? Building { get; private set; }
    public SettlerId? Settler { get; private set; }
    public PanelInfo? Info => _view.Info;

    /// <summary>What is pinned still exists.</summary>
    public bool HasTarget => Building is { } b ? World.GetBuilding(b) is not null || World.GetRuin(b) is not null
        : Settler is { } s && World.GetSettler(s) is not null;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        var column = new VBoxContainer();
        AddChild(column);
        var top = AddRow(column);
        _title = AddBody(top, size: 18);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddButton(top, "pin:show", "Показати", ShowTarget, "Вибрати й показати на карті");
        AddButton(top, "pin:close", "×", Clear, "Відкріпити");
        _view = new InfoView(Shell, SelectionPanel.TextWidth, named: false);
        Scroll = new FitScroll();
        column.AddChild(Scroll);
        Scroll.Hold(_view);
    }

    public override void Bind() => Clear();

    public void Pin(BuildingId? building, SettlerId? settler)
    {
        (Building, Settler) = (building, settler);
        RequestRefresh();
    }

    private void Clear() => Pin(null, null);

    private void ShowTarget()
    {
        if (Building is { } b) Tools.ShowBuilding(b);
        else if (Settler is { } id && World.GetSettler(id) is { } s)
        {
            Tools.SelectSettler(id);
            Tools.LookAt(s.Position);
        }
    }

    public override void Refresh()
    {
        if (!HasTarget)
        {
            (Building, Settler) = (null, null);
            return;
        }
        var info = Building is { } b ? SelectionPanel.InfoOf(World, b)! : PersonText.OfSettler(World, World.GetSettler(Settler!.Value)!, Tools.InsideOf(Settler.Value));
        _title.Text = "Закріплено: " + info.Title;
        _view.Show(info);
    }
}
