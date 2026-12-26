using Settlement.Core.Defs;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>The family tree and the story of the family's name in a person's panel (С3, П5). The dead are marked with †.</summary>
public static class KinText
{
    private sealed record Kin(int Id, string Name, Sex Sex, int Age, bool Dead, int? Mother, int? Father, int? Spouse)
    {
        public override string ToString() => $"{(Dead ? "†" : "")}{Name} ({Age})";
    }

    private static Kin Of(GameWorld w, Settler s) => new(s.Id.Value, s.Name, s.Sex, w.AgeOf(s), false, s.Mother, s.Father, s.Spouse);

    private static List<Kin> Everybody(GameWorld w) =>
        [.. w.Settlers.Concat(w.Away).Select(s => Of(w, s)).Concat(w.Ancestors.Values.Select(a => new Kin(a.Id, a.Name, a.Sex, a.Age, true, a.Mother, a.Father, a.Spouse))).OrderBy(k => k.Id)];

    /// <summary>One line for each degree of kinship, then the names the family has borne; empty for one without either.</summary>
    public static string Of(GameWorld w, Settler s, bool story = true)
    {
        var all = Everybody(w);
        var byId = all.ToDictionary(k => k.Id);
        var me = byId.GetValueOrDefault(s.Id.Value) ?? Of(w, s);
        List<Kin> Parents(Kin k) => [.. new[] { k.Father, k.Mother }.OfType<int>().Select(id => byId.GetValueOrDefault(id)).OfType<Kin>()];
        List<Kin> Children(Kin k) => [.. all.Where(x => x.Mother == k.Id || x.Father == k.Id)];

        var lines = new List<string>();
        void Line(string title, IEnumerable<Kin> kin)
        {
            var list = kin.DistinctBy(k => k.Id).ToList();
            if (list.Count > 0) lines.Add($"{title}: {string.Join(", ", list)}");
        }
        var parents = Parents(me);
        Line("Діди й баби", parents.SelectMany(Parents));
        Line("Батько й мати", parents);
        Line("Брати й сестри", parents.SelectMany(Children).Where(k => k.Id != me.Id));
        if (me.Spouse is { } id && byId.GetValueOrDefault(id) is { } spouse) Line(spouse.Sex == Sex.Male ? "Чоловік" : "Дружина", [spouse]);
        var children = Children(me);
        Line("Сини й дочки", children);
        Line("Онуки", children.SelectMany(Children));
        if (story && ClanRules.Of(w, s) is { Story.Count: > 0 } clan)
        {
            lines.Add("Як рід дістав прізвище:");
            lines.AddRange(clan.Story.Select(x => $"• рік {YearBook.YearOf(w.Defs, x.Day)}: {x.Family}, {Why(w, x)} ({x.Who})"));
        }
        return string.Join("\n", lines);
    }

    private static string Why(GameWorld w, ClanChapter x) =>
        x.Deed is { } deed ? w.Defs.Deed(deed)?.For ?? deed
        : x.Skill is { } id && w.Defs.Skill(id) is { } skill ? $"за ремеслом: {skill.Title(Sex.Male)}" : "за ремеслом";

    /// <summary>What old age does to somebody; empty for the young.</summary>
    public static string OldAge(GameWorld w, Settler s)
    {
        if (s.FadesUntil is { } until)
        {
            var came = s.Farewells.Select(id => w.GetSettler(new SettlerId(id))?.Name).OfType<string>().ToList();
            return $"Доживає останні дні: ще ≈{Math.Max(1, Math.Floor(until - w.Day)):0} дн." + (came.Count > 0 ? $"\nПриходили попрощатися: {string.Join(", ", came)}" : "");
        }
        if (!AgeRules.IsOld(w, s)) return "";
        var walk = (1 - AgeRules.WalkSpeed(w, s)) * 100;
        var work = (1 - AgeRules.WorkSpeed(w, s, s.Workplace)) * 100;
        return $"Старість: хода повільніша на {walk:0}%, робота на {work:0}%" + (s.Workplace is { } at && !AgeRules.IsLight(w, at) ? " (важка праця)" : "")
            + (w.HasCouncil && ElderRules.IsRespected(w, s) ? "\nУ раді старійшин: до цих слів дослухається все село" : "");
    }

    /// <summary>The council of elders for the statistics; empty while there is none.</summary>
    public static string Council(GameWorld w) =>
        w.HasCouncil ? $"Рада старійшин: {string.Join(", ", ElderRules.Elders(w).Select(s => s.Name))} (настрій у всіх +{ElderRules.Mood(w) * 100:0}%)" : "";
}
