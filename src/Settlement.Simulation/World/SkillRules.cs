using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>Skill in the trades (realism stage С3): how it grows, what it gives, who teaches whom.</summary>
public static class SkillRules
{
    public static SkillsSettings Settings(GameWorld w) => w.Defs.Skills;

    /// <summary>Game days of work done in a trade.</summary>
    public static double Practice(Settler s, string skill) => s.Skills.GetValueOrDefault(skill);

    public static SkillLevel LevelFor(GameWorld w, double practice) =>
        practice >= Settings(w).MasterDays ? SkillLevel.Master : practice >= Settings(w).JourneymanDays ? SkillLevel.Journeyman : SkillLevel.Novice;

    public static SkillLevel Level(GameWorld w, Settler s, string skill) => LevelFor(w, Practice(s, skill));

    public static bool IsMaster(GameWorld w, Settler s, string skill) => Level(w, s, skill) == SkillLevel.Master;

    /// <summary>The trade it knows best, null if it has never worked.</summary>
    public static SkillDef? Best(GameWorld w, Settler s) =>
        s.Skills.Count == 0 ? null : w.Defs.Skill(s.Skills.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key);

    /// <summary>The trade of a workplace; without one it is building.</summary>
    public static SkillDef? Of(GameWorld w, BuildingId? at) =>
        at is not { } id ? w.Defs.ConstructionSkill : w.GetBuilding(id) is { } b ? w.Defs.SkillOf(b.DefId) : null;

    public static double Speed(GameWorld w, SkillLevel level) => level switch
    {
        SkillLevel.Master => Settings(w).MasterSpeed,
        SkillLevel.Journeyman => Settings(w).JourneymanSpeed,
        _ => 1,
    };

    /// <summary>Work speed for skill at a workplace (null = a building site).</summary>
    public static double SpeedFactor(GameWorld w, Settler s, BuildingId? at) =>
        Of(w, at) is { } skill ? Speed(w, Level(w, s, skill.Id)) * (at is { } id && MakesGoods(w, id) ? 1 : 1 + SecretBonus(w, s, at)) : 1;

    private static bool MakesGoods(GameWorld w, BuildingId at) => w.GetBuilding(at) is { } b && w.Defs.RecipeFor(b.DefId) is not null;

    /// <summary>What a master whose family knows the secret of the trade adds to the work there; 0 for others.</summary>
    public static double SecretBonus(GameWorld w, Settler s, BuildingId? at) =>
        Of(w, at) is { } skill && ClanRules.Of(w, s) is { Secret: true, Deed: null } clan && clan.Skill == skill.Id && IsMaster(w, s, skill.Id) ? Settings(w).SecretBonus : 0;

    /// <summary>The best of those at work in a building, as a speed.</summary>
    public static double BestSpeed(GameWorld w, BuildingId at) =>
        w.GetState(at) is { Workers.Count: > 0 } state ? state.Workers.Select(w.GetSettler).OfType<Settler>().Select(s => SpeedFactor(w, s, at)).DefaultIfEmpty(1).Max() : 1;

    /// <summary>How fast somebody learns by working: faster beside a master, slowly from the journeyman on if no master is left at all.</summary>
    public static double LearningPace(GameWorld w, Settler s, string skill, BuildingId? at)
    {
        var rules = Settings(w);
        var beside = 0.0;
        if (at is { } id && w.GetState(id) is { } state)
            foreach (var other in state.Workers)
                if (other != s.Id && w.GetSettler(other) is { } o && IsMaster(w, o, skill)) beside = Math.Max(beside, rules.BesideMaster * AgeRules.Teaching(w, o));
        if (beside > 0) return beside;
        return Level(w, s, skill) == SkillLevel.Novice || w.Masters.Any(m => m.Skill == skill && m.Id != s.Id.Value) ? 1 : rules.WithoutMaster;
    }

    /// <summary>Somebody did what is remembered.</summary>
    internal static void Did(GameWorld w, Settler s, string deed)
    {
        if (w.Defs.Deed(deed) is not null) s.Deeds[deed] = s.Deeds.GetValueOrDefault(deed) + 1;
    }

    /// <summary>Somebody struck an enemy down.</summary>
    internal static void Slew(GameWorld w, Settler s, string enemy)
    {
        foreach (var deed in w.Defs.Skills.Deeds)
            if (deed.Enemies.Contains(enemy)) Did(w, s, deed.Id);
    }

    /// <summary>Adds work done; returns the new level if one was reached.</summary>
    internal static SkillLevel? Practise(GameWorld w, Settler s, string skill, double days)
    {
        var before = Level(w, s, skill);
        if (before == SkillLevel.Master || days <= 0) return null;
        var now = s.Skills[skill] = Math.Min(Settings(w).MasterDays, Practice(s, skill) + days);
        var after = LevelFor(w, now);
        return after != before ? after : null;
    }

    /// <summary>Whom a free place is given to first: the more skilled, then those who have begun to learn the trade. In heavy work an old one counts only as a master.</summary>
    public static int Fitness(GameWorld w, Settler s, BuildingId at) =>
        Of(w, at) is not { } skill || Practice(s, skill.Id) is not (> 0 and var done) || AgeRules.IsOld(w, s) && !skill.Light && !IsMaster(w, s, skill.Id) ? 0
        : LevelFor(w, done) switch { SkillLevel.Master => 3, SkillLevel.Journeyman => 2, _ => done >= Settings(w).JourneymanDays / 2 ? 1 : 0 };

    /// <summary>A newcomer may be a journeyman of some trade.</summary>
    internal static void MaybeSkilled(GameWorld w, Settler s, DeterministicRng rng)
    {
        var rules = Settings(w);
        if (rules.Enabled && rng.NextDouble() < rules.SkilledNewcomers) s.Skills[rules.Skills[(int)(rng.NextDouble() * rules.Skills.Count)].Id] = rules.JourneymanDays;
    }

    // ----- Pupils -----

    public static bool IsPupil(GameWorld w, Settler s) =>
        FamilyRules.IsChild(w, s) && s.Teacher is { } id && w.GetSettler(new SettlerId(id)) is not null;

    /// <summary>The trade a master teaches: the one it works at now, else its best.</summary>
    public static SkillDef? Teaches(GameWorld w, Settler master)
    {
        if (master.Workplace is { } at && Of(w, at) is { } here && IsMaster(w, master, here.Id)) return here;
        return Best(w, master) is { } best && IsMaster(w, master, best.Id) ? best : null;
    }

    /// <summary>Where the lessons are: at the master's work; a builder teaches at home, and so does an old master who has no work of the trade.</summary>
    public static BuildingId? LessonPlace(GameWorld w, Settler master, SkillDef skill)
    {
        if (!skill.Construction && master.Workplace is { } work && w.IsComplete(work) && Of(w, work)?.Id == skill.Id) return work;
        return (skill.Construction || AgeRules.IsOld(w, master)) && master.Home is { } home && w.IsComplete(home) ? home : null;
    }

    /// <summary>A master for a child that has none: its own parents first, then kin and family, then one of a trade nobody learns, then the nearest.</summary>
    public static Settler? TeacherFor(GameWorld w, Settler child)
    {
        var rules = Settings(w);
        var learnt = w.Settlers.Where(s => IsPupil(w, s)).Select(s => s.Teacher!.Value).ToList();
        int Learners(Settler m) => Teaches(w, m) is { } t ? learnt.Count(id => w.GetSettler(new SettlerId(id)) is { } o && Teaches(w, o)?.Id == t.Id) : 0;
        return w.Settlers.Where(m => m.Id != child.Id && !FamilyRules.IsChild(w, m) && !m.IsSoldier && m.Embassy is null
                && Teaches(w, m) is { } skill && LessonPlace(w, m, skill) is not null && learnt.Count(id => id == m.Id.Value) < rules.PupilsPerMaster)
            .OrderBy(m => child.Mother == m.Id.Value || child.Father == m.Id.Value || child.Guardian == m.Id.Value ? 0
                : FamilyRules.AreKin(m, child) || ClanRules.IdOf(m) == ClanRules.IdOf(child) ? 1 : 2)
            .ThenBy(Learners).ThenBy(m => AgeRules.IsOld(w, m) ? 0 : 1).ThenBy(m => m.Position.DistanceTo(child.Position)).ThenBy(m => m.Id.Value).FirstOrDefault();
    }

    /// <summary>Who goes on with a dead master's trade: another master, else the most skilled, else a child that has begun to learn it.</summary>
    public static Settler? HeirOf(GameWorld w, MasterRecord dead) =>
        w.Settlers.Concat(w.Away).Where(s => s.Id.Value != dead.Id
                && (Level(w, s, dead.Skill) >= SkillLevel.Journeyman || FamilyRules.IsChild(w, s) && (s.Teacher == dead.Id || Practice(s, dead.Skill) > 0)))
            .OrderByDescending(s => s.Teacher == dead.Id).ThenByDescending(s => Practice(s, dead.Skill)).ThenBy(s => s.Id.Value).FirstOrDefault();
}
