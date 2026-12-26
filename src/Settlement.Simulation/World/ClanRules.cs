using Settlement.Core.Defs;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>
/// Families and their names after the trade they live by (realism stage С3): a line gets its name from its first master,
/// children take their father's, a wife her husband's (or he hers, if only hers has a name).
/// </summary>
public static class ClanRules
{
    /// <summary>The line somebody belongs to: its own until it is born into one or marries.</summary>
    public static int IdOf(Settler s) => s.Clan ?? s.Id.Value;

    public static Clan? Of(GameWorld w, Settler s) => w.Clans.GetValueOrDefault(IdOf(s));

    public static IEnumerable<Settler> Members(GameWorld w, int clan) => w.Settlers.Concat(w.Away).Where(s => IdOf(s) == clan);

    private static SkillNames Names(GameWorld w, Clan clan)
    {
        var names = w.Defs.Skill(clan.Skill)!.NamesOf;
        return names[clan.Name % names.Count];
    }

    /// <summary>«Ковалі».</summary>
    public static string Family(GameWorld w, Clan clan) => Names(w, clan).Family;

    /// <summary>«Остап Коваль», «Ганна Польова»; without a family name just the name.</summary>
    public static string FullName(GameWorld w, Settler s) => Surname(w, s) is { } surname ? $"{s.Name} {surname}" : s.Name;

    public static string? Surname(GameWorld w, Settler s) => Of(w, s) is { } clan ? s.Sex == Sex.Male ? Names(w, clan).Man : Names(w, clan).Woman : null;

    /// <summary>The first of a trade's names that no family here bears; once all are taken, the first.</summary>
    public static int FreeName(GameWorld w, string skill, int except)
    {
        var n = w.Defs.Skill(skill)!.Names.Count;
        for (var i = 0; i < n; i++)
            if (!w.Clans.Values.Any(c => c.Id != except && c.Skill == skill && c.Name == i)) return i;
        return 0;
    }

    /// <summary>The line of the couple's household: the one that has a name, the husband's if both or neither have.</summary>
    public static int Shared(GameWorld w, Settler a, Settler b)
    {
        var (man, woman) = a.Sex == Sex.Male ? (a, b) : (b, a);
        return Of(w, man) is null && Of(w, woman) is not null ? IdOf(woman) : IdOf(man);
    }

    /// <summary>The trade most grown-ups of the family live by, if it is not the one it is named after.</summary>
    public static string? NewTrade(GameWorld w, Clan clan)
    {
        var grown = Members(w, clan.Id).Where(s => !FamilyRules.IsChild(w, s)).ToList();
        if (grown.Any(s => SkillRules.IsMaster(w, s, clan.Skill))) return null;
        var most = grown.Select(s => SkillRules.Best(w, s)?.Id).OfType<string>().GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
        return most is not null && most.Key != clan.Skill && grown.Count >= 2 && most.Count() * 2 > grown.Count ? most.Key : null;
    }
}
