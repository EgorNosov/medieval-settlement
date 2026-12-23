using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;

namespace Settlement.Game.UI.Panels;

/// <summary>"Attack a peaceful party?": a declaration of war waits for the player's yes.</summary>
public sealed partial class ConfirmPanel : HudPanel
{
    private Label _text = null!;
    private (int Squad, int Party)? _pending;

    public Label Text => _text;

    protected override void Build()
    {
        Visible = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        OffsetLeft = -230;
        OffsetRight = 230;
        OffsetTop = -60;
        var column = new VBoxContainer();
        AddChild(column);
        _text = AddLabel(column, "", 440);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var row = AddRow(column);
        AddButton(row, "confirm:yes", "Напасти й оголосити війну", () =>
        {
            if (_pending is { } a) Sim.Enqueue(new AttackPartyCommand(a.Squad, a.Party, Confirmed: true));
            Close();
        });
        AddButton(row, "confirm:no", "Скасувати", Close);
    }

    public override void Refresh() { }

    /// <summary>Asks before a squad attacks a party of a faction at peace: that means war.</summary>
    public void Ask(int squad, int party)
    {
        if (World.Diplomacy.Parties.FirstOrDefault(p => p.Id == party) is not { } p) return;
        _pending = (squad, party);
        _text.Text = $"{Units.PartyCaption(World, p)}: ця фракція з вами в мирі. Напад на загін — це оголошення війни " +
                     $"«{Names.Faction(World, p.Faction)}». Напасти?";
        Visible = true;
    }

    private void Close()
    {
        _pending = null;
        Visible = false;
    }
}
