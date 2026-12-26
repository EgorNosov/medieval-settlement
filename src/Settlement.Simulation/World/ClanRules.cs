using Settlement.Core.Defs;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>
/// Families and their names after the trade they live by or a deed (realism stage С3): a line gets its name from its first master or hero,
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
        var names = clan.Deed is { } deed ? w.Defs.Deed(deed)!.NamesOf : w.Defs.Skill(clan.Skill)!.NamesOf;
        return names[clan.Name % names.Count];
    }

    /// <summary>«Ковалі».</summary>
    public static string Family(GameWorld w, Clan clan) => Names(w, clan).Family;

    /// <summary>«Остап Коваль», «Ганна Польова»; without a family name just the name.</summary>
    public static string FullName(GameWorld w, Settler s) => Surname(w, s) is { } surname ? $"{s.Name} {surname}" : s.Name;

    /// <summary>The full name and the nickname: «Остап Коваль на прізвисько Кривий».</summary>
    public static string KnownAs(GameWorld w, Settler s) => FullName(w, s) + (NicknameRules.Text(w, s) is { } nickname ? $" на прізвисько {nickname}" : "");

    public static string? Surname(GameWorld w, Settler s) => Of(w, s) is { } clan ? s.Sex == Sex.Male ? Names(w, clan).Man : Names(w, clan).Woman : null;

    /// <summary>The first of a trade's (or a deed's) names that no family here bears; once all are taken, the rarest.</summary>
    public static int FreeName(GameWorld w, string skill, string? deed, int except)
    {
        var n = deed is null ? w.Defs.Skill(skill)!.Names.Count : w.Defs.Deed(deed)!.Names.Count;
        return Enumerable.Range(0, n).MinBy(i => w.Clans.Values.Count(c => c.Id != except && c.Deed == deed && (deed is not null || c.Skill == skill) && c.Name % n == i));
    }

    /// <summary>The deed a family may be named after now, and whose: a great one first, then as they are listed. Only a great one replaces a name after a trade; no deed replaces another.</summary>
    public static (DeedDef Deed, Settler Hero)? DeedOf(GameWorld w, IReadOnlyCollection<Settler> members, Clan? now)
    {
        if (now?.Deed is not null) return null;
        foreach (var deed in w.Defs.Skills.Deeds.Where(d => d.Great || now is null).OrderByDescending(d => d.Great))
            if (members.Where(s => s.Deeds.GetValueOrDefault(deed.Id) >= deed.Times).OrderBy(s => s.Born).ThenBy(s => s.Id.Value).FirstOrDefault() is { } hero) return (deed, hero);
        return null;
    }

    /// <summary>The one it is named after, or a child of that one, still lives.</summary>
    public static bool RemembersHero(GameWorld w, Clan clan) =>
        clan.Hero is { } id && w.Settlers.Concat(w.Away).Any(s => s.Id.Value == id || s.Father == id || s.Mother == id);

    /// <summary>Writes down a master of the family's trade; returns which generation of masters it is.</summary>
    internal static int Generation(Clan clan, Settler master)
    {
        if (clan.Masters.TryGetValue(master.Id.Value, out var known)) return known;
        int Of(int? parent) => parent is { } p ? clan.Masters.GetValueOrDefault(p) : 0;
        return clan.Masters[master.Id.Value] = 1 + Math.Max(Of(master.Father), Math.Max(Of(master.Mother), Of(master.Guardian)));
    }

    /// <summary>The line of the couple's household: the one that has a name, the husband's if both or neither have.</summary>
    public static int Shared(GameWorld w, Settler a, Settler b)
    {
        var (man, woman) = a.Sex == Sex.Male ? (a, b) : (b, a);
        return Of(w, man) is null && Of(w, woman) is not null ? IdOf(woman) : IdOf(man);
    }

    /// <summary>The trade most grown-ups of the family live by, if it is not the one it is named after; null while the old name still has its master or its hero is remembered.</summary>
    public static string? NewTrade(GameWorld w, Clan clan)
    {
        var grown = Members(w, clan.Id).Where(s => !FamilyRules.IsChild(w, s)).ToList();
        if (clan.Deed is not null ? RemembersHero(w, clan) : grown.Any(s => SkillRules.IsMaster(w, s, clan.Skill))) return null;
        var most = grown.Select(s => SkillRules.Best(w, s)?.Id).OfType<string>().GroupBy(x => x).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
        return most is not null && (clan.Deed is not null || most.Key != clan.Skill) && grown.Count >= 2 && most.Count() * 2 > grown.Count ? most.Key : null;
    }
}
