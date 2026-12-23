using System.Text;
using Godot;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>All rules of building combinations and how many of each work now.</summary>
public sealed partial class CombosPanel : SidePanel
{
    private Label _body = null!;

    public Label Body => _body;

    protected override string Title => "Комбінації будівель";
    protected override float Width => 610;

    protected override void Fill(VBoxContainer column)
    {
        _body = AddBody(column, size: 12, wrap: true);
        _body.CustomMinimumSize = new Vector2(590, 0);
    }

    public override void Refresh()
    {
        var w = World;
        var defs = w.Defs;
        var settings = defs.CombosSettings;
        var text = new StringBuilder();
        if (!settings.Enabled || defs.Combos.Count == 0)
        {
            _body.Text = "Комбінації вимкнено в налаштуваннях гри.";
            return;
        }
        text.AppendLine("Дві будівлі певних типів поруч дають одна одній бонус. Обидві мають бути добудовані, не горіти й мати достатньо міцності.");
        text.AppendLine($"Бонус одного правила будівля отримує лише раз, хоч скільки партнерів поруч. Сума всіх комбінацій обмежена: швидкість ≤ +{settings.MaxWorkSpeed * 100:0} %, ноша ≤ +{settings.MaxCarry} од., настрій ≤ +{settings.MaxMood * 100:0} %.");
        text.AppendLine($"Діє зараз: {w.Combos.Active.Count}");
        foreach (var rule in defs.Combos)
        {
            var count = w.Combos.Active.Count(c => c.Combo == rule.Id);
            var limits = (rule.MaxPerA > 1 ? $", одна «{defs.Building(rule.A).Name}» — до {rule.MaxPerA}" : "") + (rule.MaxPerB > 1 ? $", одна «{defs.Building(rule.B).Name}» — до {rule.MaxPerB}" : "");
            text.AppendLine($"{(count > 0 ? "●" : "○")} {rule.Name}{(count > 0 ? $" (діє: {count})" : "")}: {defs.Building(rule.A).Name} + {defs.Building(rule.B).Name} ≤ {rule.Within:0.#} м{limits}");
            text.AppendLine("     " + string.Join("; ", ComboRules.DescribeBonuses(defs, rule)));
        }
        _body.Text = text.Tidy();
    }
}
