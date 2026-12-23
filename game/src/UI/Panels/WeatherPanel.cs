using Godot;
using Settlement.Presentation.Weather;

namespace Settlement.Game.UI.Panels;

/// <summary>The weather now, the wind and what both change (stage R10f).</summary>
public sealed partial class WeatherPanel : SidePanel
{
    private WindArrow _arrow = null!;
    private Label _now = null!;
    private Label _effects = null!;

    public string Text => _now.Text + "\n" + _effects.Text;

    protected override string Title => "Погода";

    protected override void Fill(VBoxContainer column)
    {
        var row = AddRow(column);
        row.AddThemeConstantOverride("separation", 12);
        _arrow = new WindArrow(52) { TooltipText = "Куди дме вітер" };
        row.AddChild(_arrow);
        _now = AddBody(row, size: 14);
        AddBody(column, size: 15).Text = "Вплив зараз";
        _effects = AddBody(column, wrap: true);
        _effects.CustomMinimumSize = new Vector2(440, 0);
    }

    public override void Refresh()
    {
        _arrow.Show(World.Climate.WindVector);
        var effects = WeatherReport.Effects(World);
        _now.Text = string.Join("\n", WeatherReport.Now(World));
        _effects.Text = effects.Count > 0 ? string.Join("\n", effects) : "Погода зараз нічого не змінює.";
    }
}
