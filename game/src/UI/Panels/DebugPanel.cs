using Godot;
using Settlement.Simulation.Commands;

namespace Settlement.Game.UI.Panels;

/// <summary>Debug (F9): start any event now, wreck the selected building.</summary>
public sealed partial class DebugPanel : HudPanel
{
    private VBoxContainer _events = null!;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.CenterRight);
        OffsetLeft = -260;
        OffsetRight = -10;
        GrowHorizontal = GrowDirection.Begin;
        var column = new VBoxContainer();
        AddChild(column);
        AddLabel(column, "Налагодження: викликати подію");
        _events = new VBoxContainer();
        column.AddChild(_events);
    }

    public override void Bind()
    {
        ClearButtons(_events, "event:");
        foreach (var ev in Defs.Threats.Events)
        {
            var id = ev.Id;
            AddButton(_events, "event:" + id, ev.Name, () => Sim.Enqueue(new TriggerEventCommand(id)));
        }
        // Wreck the selected building as enemies would, to see its ruin (stage R9d).
        AddButton(_events, "event:wreck_selected", "Зруйнувати вибрану", () =>
        {
            if (Tools.Selected is { } b) Sim.Enqueue(new DebugWreckBuildingCommand(b));
        });
    }

    public override void Refresh() { }
}
