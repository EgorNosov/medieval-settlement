using Settlement.Core.Defs;
using Settlement.Presentation.Interface;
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
    public static PanelInfo OfSettler(GameWorld w, Settler s, BuildingId? inside)
    {
        var defs = w.Defs;
        var head = new StringBuilder();
        head.AppendLine($"{FamilyText.Who(w, s)}");
        head.AppendLine($"Зараз: {Units.Describe(s.Activity)}");
        if (Names.Building(w, inside) is { } within) head.AppendLine($"Усередині: {within}");
        if (s.HasCargo) head.AppendLine($"Несе: {defs.Resource(s.CargoResource!).Name} × {s.CargoAmount}");
        if (KinText.OldAge(w, s) is { Length: > 0 } old) head.AppendLine(old);
        if (s.Disease is { } disease) head.AppendLine($"Хворіє: {defs.Disease(disease).Name} (ще ≈{s.DiseaseLeft:0.#} дн.)");
        if (WoundText.Of(w, s) is { Length: > 0 } wound) head.AppendLine(wound);

        var sections = new List<InfoSection>
        {
            new("needs", "Потреби", "", [.. defs.Needs.Select((n, i) => InfoBar.Level(n.Name, s.Needs[i], $"{s.Needs[i] * 100:0}%{(s.Needs[i] <= 0 ? " !" : "")}"))]),
        };
        if (s.Soldier is { } soldier)
        {
            var unit = defs.Unit(soldier.Unit);
            var squad = w.Squads.GetValueOrDefault(soldier.Squad);
            sections.Add(new InfoSection("soldier", "Солдат", $"{unit.Name} (атака {unit.Attack:0}, захист {unit.Defense:0}, дальність {unit.Range:0.#} м)\n" +
                $"Загін: {squad?.Name ?? "—"}, наказ: {Units.Describe(squad?.Order.Kind ?? OrderKind.None)}", []));
        }
        sections.Add(new InfoSection("life", "Побут", (NicknameRules.Of(w, s) is { } nickname ? $"Прізвисько: {NicknameRules.Text(w, s)}, {nickname.For}\n" : "") + $"Раса: {defs.Race(s.RaceId).Name}\nЖитло: {Names.Building(w, s.Home) ?? "немає"}\n" +
            $"Робота: {Names.Building(w, s.Workplace) ?? (FamilyRules.IsChild(w, s) ? "ще мала дитина" : "різнороб (будівництво)")}\n" +
            $"Інструменти: {(s.HasTools ? $"є ({s.ToolLife / defs.Population.ToolLifetime * 100:0}%)" : "немає")}" +
            (s.Journeys > 0 ? $"\nПосольства: {s.Journeys} (дар слова +{EmbassyRules.Practice(w, s) * 100:0}%)" : "") + (s.Herbalist ? "\nЗнає трави: хвороби в поселенні минають швидше" : "") +
            (DealRules.CraftOf(w, s) is { } craft ? $"\nВміння від гостя ({craft.Name}): половина його користі" : "") +
            SkillText.Lines(w, s) + FamilyText.Lines(w, s), []));
        if (KinText.Of(w, s) is { Length: > 0 } kin) sections.Add(new InfoSection("kin", "Родовід", kin, []));
        return new PanelInfo(ClanRules.FullName(w, s), head.Tidy(),
        [
            InfoBar.Level("Здоров'я", s.Health, $"{s.Health * w.MaxHpOf(s):0}/{w.MaxHpOf(s):0}"),
            InfoBar.Level("Настрій", s.Mood),
            .. FamilyRules.IsChild(w, s) ? [] : new[] { InfoBar.Level("Працездатність", s.Efficiency) },
        ], sections);
    }

    public static PanelInfo OfParty(GameWorld w, Party party)
    {
        var defs = w.Defs;
        var fdef = defs.Factions.First(x => x.Id == party.Faction);
        var text = new StringBuilder();
        text.AppendLine($"Фракція: {fdef.Name} ({(w.Diplomacy.Get(party.Faction)?.Stance == Stance.War ? "війна" : "мир")})");
        text.AppendLine($"Раса: {defs.Race(fdef.Race).Name}");
        text.AppendLine($"Мета: {Units.PartyGoal(w, party)}");
        var unit = defs.Enemy(defs.Diplomacy.WarEnemy);
        if (party.Kind == PartyKind.Guest) text.AppendLine("Їсть із ваших складів; голодний гість піде ображений.");
        else text.AppendLine($"Склад: {party.Members.Count} × {unit.Name.ToLowerInvariant()} (втрачено {party.Lost})");
        return new PanelInfo(Units.PartyCaption(w, party), text.Tidy(),
            [Strength(party.Members.Sum(m => m.Hp), PartyRules.MaxHp(w, party.Faction) * party.Members.Count)], []);
    }

    public static PanelInfo OfEnemy(GameWorld w, Enemy enemy)
    {
        var defs = w.Defs;
        var def = defs.Enemy(enemy.DefId);
        var text = new StringBuilder();
        text.AppendLine(enemy.Leaving ? "Тікає з карти" : enemy.TargetSettler is not null ? "Нападає на мешканця"
            : enemy.TargetBuilding is { } tb ? $"Ціль: {Names.Building(w, tb)}" : "Шукає здобич");
        text.AppendLine($"Атака {w.EnemyAttack(enemy):0}, захист {def.Defense:0}");
        if (enemy.LootResource is { } loot && enemy.LootAmount > 0) text.AppendLine($"Несе: {defs.Resource(loot).Name} × {enemy.LootAmount}");
        return new PanelInfo(Settlement.Presentation.People.EnemyLooks.NameOf(View.PeopleSprites.Look, w, enemy), text.Tidy(), [Strength(enemy.Hp, w.EnemyMaxHp(enemy))], []);
    }

    private static InfoBar Strength(double hp, double max) => InfoBar.Level("Сили", max > 0 ? hp / max : 0, $"{hp:0}/{max:0}");
}
