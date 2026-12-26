using Settlement.Core.Defs;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>What an ageing settlement makes of its old: farewells, what they leave behind, the council of elders, too few young (realism stage С3). Pure functions of the state.</summary>
public static class ElderRules
{
    // ----- Farewell -----

    /// <summary>Wife or husband, children, grandchildren, parents, brothers and sisters.</summary>
    public static bool IsNear(GameWorld w, Settler a, Settler b) =>
        a.Spouse == b.Id.Value || FamilyRules.AreKin(a, b) || IsGrandchild(w, a, b) || IsGrandchild(w, b, a);

    private static bool IsGrandchild(GameWorld w, Settler child, Settler elder)
    {
        bool ChildOfElder(int? id)
        {
            if (id is not { } x) return false;
            var (mother, father) = (w.GetSettler(new SettlerId(x)) ?? w.GetAway(new SettlerId(x))) is { } p ? (p.Mother, p.Father)
                : w.Ancestors.GetValueOrDefault(x) is { } dead ? (dead.Mother, dead.Father) : (null, null);
            return mother == elder.Id.Value || father == elder.Id.Value;
        }
        return ChildOfElder(child.Mother) || ChildOfElder(child.Father);
    }

    /// <summary>The dying one of its family this settler has not seen yet and may go to now.</summary>
    public static Settler? ToSee(GameWorld w, Settler s) =>
        w.EnemyCount > 0 || s.Nursed || s.Disease is not null || AgeRules.IsFading(s) ? null
        : w.Settlers.FirstOrDefault(x => AgeRules.IsFading(x) && x.Home is { } home && w.IsComplete(home) && !x.Farewells.Contains(s.Id.Value) && IsNear(w, s, x));

    /// <summary>Share of the days of mourning for one who came to say goodbye.</summary>
    public static double GriefShare(GameWorld w, Settler dead, Settler s) => dead.Farewells.Contains(s.Id.Value) ? AgeRules.Settings(w).FarewellGrief : 1;

    // ----- What is left behind -----

    /// <summary>
    /// Who gets what of an old one's things: a tool goes to the eldest child (then grandchild) that has none, else its
    /// clothes to the one whose own are much worse. Null: nobody of its own, or nobody in want.
    /// </summary>
    public static (Settler Heir, string Resource)? Heirloom(GameWorld w, Settler elder)
    {
        var heirs = w.Settlers.Where(x => x.Id != elder.Id && !FamilyRules.IsChild(w, x) && !AgeRules.IsFading(x) && (x.Mother == elder.Id.Value || x.Father == elder.Id.Value || IsGrandchild(w, x, elder)))
            .OrderBy(x => IsGrandchild(w, x, elder)).ThenBy(x => x.Born).ThenBy(x => x.Id.Value).ToList();
        if (elder.HasTools && heirs.FirstOrDefault(x => !x.HasTools) is { } worker) return (worker, w.Defs.Population.ToolResource);
        if (Clothes(w) is not { } clothes) return null;
        var i = w.Defs.NeedIndex(clothes.Need);
        return heirs.OrderBy(x => x.Needs[i]).FirstOrDefault() is { } ragged && elder.Needs[i] - ragged.Needs[i] >= AgeRules.Settings(w).ClothesBetter ? (ragged, clothes.Resource) : null;
    }

    /// <summary>What people wear and the need it is for: what lasts longest of all that is used up.</summary>
    private static (string Resource, string Need)? Clothes(GameWorld w)
    {
        var need = AgeRules.Settings(w).ClothesNeed;
        return w.Defs.Resources.FirstOrDefault(r => r.Needs.ContainsKey(need)) is { } r ? (r.Id, need) : null;
    }

    // ----- Council -----

    /// <summary>One the settlement listens to: old, up and about, and known for a trade, a deed or a nickname, or with a family here.</summary>
    public static bool IsRespected(GameWorld w, Settler s) =>
        AgeRules.IsOld(w, s) && !AgeRules.IsFading(s)
        && (s.Nickname is not null || s.Deeds.Count > 0 || SkillRules.Best(w, s) is { } best && SkillRules.IsMaster(w, s, best.Id) || FamilyRules.ChildrenOf(w, s).Any());

    /// <summary>Those who would sit in a council, the eldest first.</summary>
    public static List<Settler> Elders(GameWorld w) =>
        AgeRules.Settings(w) is { Enabled: true, CouncilSize: > 0 } ? [.. w.Settlers.Where(s => IsRespected(w, s)).OrderBy(s => s.Born).ThenBy(s => s.Id.Value)] : [];

    /// <summary>What the council adds to everybody's mood.</summary>
    public static double Mood(GameWorld w) => w.HasCouncil ? AgeRules.Settings(w).CouncilMood : 0;

    // ----- An ageing settlement -----

    /// <summary>Many old and hardly a child.</summary>
    public static bool IsAgeing(GameWorld w)
    {
        var rules = AgeRules.Settings(w);
        if (!rules.Enabled || w.SettlerCount == 0) return false;
        var (old, children) = (w.Settlers.Count(s => AgeRules.IsOld(w, s)), w.Settlers.Count(s => FamilyRules.IsChild(w, s)));
        return old >= rules.AgeingShare * w.SettlerCount && children < rules.ChildrenShare * w.SettlerCount;
    }
}
