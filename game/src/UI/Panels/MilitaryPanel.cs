using System.Text;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Simulation.Commands;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;

namespace Settlement.Game.UI.Panels;

/// <summary>The army: squads, their orders and the levy.</summary>
public sealed partial class MilitaryPanel : SidePanel
{
    private Label _body = null!;
    private int _squadIndex;

    public Label Body => _body;
    /// <summary>Squad the order buttons act on.</summary>
    public Squad? Selected => World.Squads.Values.ElementAtOrDefault(_squadIndex);

    protected override string Title => "Військо";

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column, wrap: true);
        var squadRow = AddRow(column);
        AddButton(squadRow, "squad_prev", "<", () => { StepSquad(-1); Refresh(); });
        AddButton(squadRow, "squad_next", ">", () => { StepSquad(1); Refresh(); });
        AddButton(squadRow, "order_move", "Рух", () => Give(OrderKind.Move));
        AddButton(squadRow, "order_guard", "Охорона", () => Give(OrderKind.Guard));
        AddButton(squadRow, "order_attack", "Атака", () => Give(OrderKind.Attack));
        var squadRow2 = AddRow(column);
        AddButton(squadRow2, "order_hold", "Утримувати", () => Give(OrderKind.Hold));
        AddButton(squadRow2, "order_retreat", "Відступ", () => Give(OrderKind.Retreat));
        AddButton(squadRow2, "order_garrison", "У вежу", () => Give(OrderKind.Garrison));
        AddButton(squadRow2, "order_none", "Скасувати наказ", () => Give(OrderKind.None));
        var levyRow = AddRow(column);
        AddButton(levyRow, "levy_arm", "До зброї! (списи всім)", () => { Sim.Enqueue(new CallToArmsCommand(true)); RequestRefresh(); });
        AddButton(levyRow, "levy_disarm", "Відбій", () => { Sim.Enqueue(new CallToArmsCommand(false)); RequestRefresh(); });
    }

    public override void Bind() => _squadIndex = 0;

    /// <summary>Makes a squad the one the order buttons act on.</summary>
    public void Select(int squad) => _squadIndex = Math.Max(0, World.Squads.Keys.ToList().IndexOf(squad));

    private void StepSquad(int delta)
    {
        var n = World.Squads.Count;
        _squadIndex = n == 0 ? 0 : ((_squadIndex + delta) % n + n) % n;
    }

    private void Give(OrderKind kind)
    {
        if (Selected is not { } squad) { Shell.ShowMessage("Немає загонів — навчіть солдатів у казармі"); return; }
        if (kind is OrderKind.Move or OrderKind.Guard or OrderKind.Attack or OrderKind.Garrison) Tools.BeginSquadOrder(squad.Id, kind);
        else Sim.Enqueue(new SquadOrderCommand(squad.Id, kind));
        RequestRefresh();
    }

    public override void Refresh()
    {
        var w = World;
        var text = new StringBuilder();
        var barracks = w.Buildings.Count(b => w.Defs.Building(b.DefId).Barracks is not null && w.IsComplete(b.Id));
        var soldiers = w.Settlers.Count(s => s.IsSoldier);
        text.AppendLine($"Казарм: {barracks}, солдатів: {soldiers} з {w.SettlerCount} мешканців");
        if (w.Squads.Count == 0) text.AppendLine("Загонів немає. Виберіть збудовану казарму, щоб навчити солдатів.");
        _squadIndex = Math.Clamp(_squadIndex, 0, Math.Max(0, w.Squads.Count - 1));
        var i = 0;
        foreach (var squad in w.Squads.Values)
        {
            var members = squad.Members.Select(w.GetSettler).OfType<Settler>().ToList();
            var units = string.Join(", ", members.GroupBy(m => m.Soldier!.Unit).Select(g => $"{w.Defs.Unit(g.Key).Name} ×{g.Count()}"));
            var hp = members.Count == 0 ? 0 : members.Average(m => m.Health);
            text.AppendLine($"{(i == _squadIndex ? ">" : "  ")} {squad.Name}: {units}; здоров'я {hp * 100:0}%; наказ: {Units.Describe(squad.Order.Kind)}");
            i++;
        }
        if (Selected is { } selected)
        {
            var fighting = selected.Members.Select(w.GetSettler).OfType<Settler>().Count(m => m.Activity == SettlerActivity.Fighting);
            if (fighting > 0) text.AppendLine($"У бою: {fighting}");
        }
        text.AppendLine("Накази: Рух/Охорона — клацніть місце; Атака — ворога; У вежу — вежу.");
        var levyUnit = w.Defs.Military.LevyUnit;
        if (levyUnit.Length > 0)
        {
            var levies = w.Settlers.Count(s => s.Soldier?.Unit == levyUnit);
            var gear = string.Join(", ", w.Defs.Unit(levyUnit).Equipment.Select(kv => $"{w.Defs.Resource(kv.Key).Name.ToLowerInvariant()}: {w.StockTotal(kv.Key)}"));
            text.AppendLine($"Ополчення: {levies} (на складах {gear}). «До зброї!» — у біді озброїти всіх, «Відбій» — повернути до роботи.");
            Buttons["levy_disarm"].Disabled = levies == 0;
        }
        _body.Text = text.Tidy();
        foreach (var key in new[] { "order_move", "order_guard", "order_attack", "order_hold", "order_retreat", "order_garrison", "order_none" })
            Buttons[key].Disabled = w.Squads.Count == 0;
    }
}
