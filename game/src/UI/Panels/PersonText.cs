using System.Text;
using Settlement.Game.Bridge;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>What the selection panel says about a settler, a party of a faction or an enemy.</summary>
public static class PersonText
{
    /// <param name="inside">The building the settler is in, if any.</param>
    public static string OfSettler(GameWorld w, Settler s, BuildingId? inside)
    {
        var defs = w.Defs;
        var text = new StringBuilder();
        text.AppendLine($"Раса: {defs.Race(s.RaceId).Name}");
        text.AppendLine($"Зараз: {Units.Describe(s.Activity)}");
        if (Names.Building(w, inside) is { } within) text.AppendLine($"Усередині: {within}");
        text.AppendLine($"Житло: {Names.Building(w, s.Home) ?? "немає"}");
        text.AppendLine($"Робота: {Names.Building(w, s.Workplace) ?? "різнороб (будівництво)"}");
        text.AppendLine($"Несе: {(s.HasCargo ? $"{defs.Resource(s.CargoResource!).Name} × {s.CargoAmount}" : "нічого")}");
        text.AppendLine($"Настрій: {s.Mood * 100:0}%   Здоров'я: {s.Health * 100:0}%   Працездатність: {s.Efficiency * 100:0}%");
        text.AppendLine($"Інструменти: {(s.HasTools ? $"є ({s.ToolLife / defs.Population.ToolLifetime * 100:0}%)" : "немає")}");
        if (s.Soldier is { } soldier)
        {
            var unit = defs.Unit(soldier.Unit);
            var squad = w.Squads.GetValueOrDefault(soldier.Squad);
            text.AppendLine($"Солдат: {unit.Name} (атака {unit.Attack:0}, захист {unit.Defense:0}, дальність {unit.Range:0.#} м)");
            text.AppendLine($"Загін: {squad?.Name ?? "—"}, наказ: {Units.Describe(squad?.Order.Kind ?? OrderKind.None)}");
        }
        text.AppendLine($"Сили: {s.Health * w.MaxHpOf(s):0}/{w.MaxHpOf(s):0}");
        if (s.Disease is { } disease) text.AppendLine($"Хворіє: {defs.Disease(disease).Name} (ще ≈{s.DiseaseLeft:0.#} дн.)");
        text.AppendLine("Потреби:");
        for (var i = 0; i < defs.Needs.Count; i++)
            text.AppendLine($"  {defs.Needs[i].Name}: {s.Needs[i] * 100:0}%{(s.Needs[i] <= 0 ? " !" : "")}");
        return text.Tidy();
    }

    public static string OfParty(GameWorld w, Party party)
    {
        var defs = w.Defs;
        var fdef = defs.Factions.First(x => x.Id == party.Faction);
        var text = new StringBuilder();
        text.AppendLine($"Фракція: {fdef.Name} ({(w.Diplomacy.Get(party.Faction)?.Stance == Settlement.Simulation.Diplomacy.Stance.War ? "війна" : "мир")})");
        text.AppendLine($"Раса: {defs.Race(fdef.Race).Name}");
        text.AppendLine($"Мета: {Units.PartyGoal(w, party)}");
        var unit = defs.Enemy(defs.Diplomacy.WarEnemy);
        text.AppendLine($"Склад: {party.Members.Count} × {unit.Name.ToLowerInvariant()} (втрачено {party.Lost})");
        text.AppendLine($"Сили: {party.Members.Sum(m => m.Hp):0}/{PartyRules.MaxHp(w, party.Faction) * party.Members.Count:0}");
        return text.Tidy();
    }

    public static string OfEnemy(GameWorld w, Enemy enemy)
    {
        var defs = w.Defs;
        var def = defs.Enemy(enemy.DefId);
        var text = new StringBuilder();
        text.AppendLine($"Сили: {enemy.Hp:0}/{w.EnemyMaxHp(enemy):0}");
        text.AppendLine($"Атака {w.EnemyAttack(enemy):0}, захист {def.Defense:0}");
        text.AppendLine(enemy.Leaving ? "Тікає з карти" : enemy.TargetSettler is not null ? "Нападає на мешканця"
            : enemy.TargetBuilding is { } tb ? $"Ціль: {Names.Building(w, tb)}" : "Шукає здобич");
        if (enemy.LootResource is { } loot && enemy.LootAmount > 0) text.AppendLine($"Несе: {defs.Resource(loot).Name} × {enemy.LootAmount}");
        return text.Tidy();
    }
}
