using System.Text;
using Godot;

namespace Settlement.Game.UI.Panels;

/// <summary>The event log, newest first.</summary>
public sealed partial class LogPanel : SidePanel
{
    private Label _body = null!;

    public Label Body => _body;

    protected override string Title => "Журнал подій";

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column, wrap: true);
    }

    public override void Refresh()
    {
        var w = World;
        var text = new StringBuilder();
        if (w.EventLog.Count == 0) text.AppendLine("Поки що нічого не сталося.");
        foreach (var e in Enumerable.Reverse(w.EventLog)) text.AppendLine($"День {e.Day + 1}: {e.Text}");
        if (!w.ThreatsEnabled) text.AppendLine("(Загрози вимкнено в даних.)");
        _body.Text = text.Tidy();
    }
}
