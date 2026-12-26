using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>What panels say of people's trades and families (С3).</summary>
public static class SkillText
{
    public static string Level(SkillLevel level) => level switch { SkillLevel.Master => "майстер", SkillLevel.Journeyman => "підмайстер", _ => "учень" };

    /// <summary>Lines about the trade, the teacher and the family, each after a line break.</summary>
    public static string Lines(GameWorld w, Settler s)
    {
        var lines = new List<string>();
        if (SkillRules.Best(w, s) is { } best) lines.Add($"Ремесло: {best.Title(s.Sex)}, {Progress(w, s, best.Id)}");
        var others = s.Skills.Where(x => x.Key != SkillRules.Best(w, s)?.Id && SkillRules.LevelFor(w, x.Value) > SkillLevel.Novice)
            .Select(x => $"{w.Defs.Skill(x.Key)!.Title(s.Sex)} ({Level(SkillRules.LevelFor(w, x.Value))})").ToList();
        if (others.Count > 0) lines.Add("Уміє також: " + string.Join(", ", others));
        if (SkillRules.IsPupil(w, s) && w.GetSettler(new SettlerId(s.Teacher!.Value)) is { } master && SkillRules.Teaches(w, master) is { } skill)
            lines.Add($"Вчиться ремесла: {master.Name}, {skill.Title(master.Sex)}");
        if (w.Settlers.Where(x => x.Teacher == s.Id.Value && SkillRules.IsPupil(w, x)).Select(x => x.Name).ToList() is { Count: > 0 } pupils) lines.Add("Учні: " + string.Join(", ", pupils));
        if (ClanRules.Of(w, s) is { } clan) lines.Add($"Рід: {ClanRules.Family(w, clan)}, людей: {ClanRules.Members(w, clan.Id).Count()}"
            + (clan.Deed is { } d ? $". Прізвище {w.Defs.Deed(d)!.For}" : clan.Secret ? $". Таємниця ремесла: +{w.Defs.Skills.SecretBonus * 100:0}%" : ""));
        if (s.Deeds.Count > 0) lines.Add("Пам'ятають: " + string.Join(", ", s.Deeds.Where(x => w.Defs.Deed(x.Key) is not null).Select(x => $"{Deed(x.Key)}{(x.Value > 1 ? $" ×{x.Value}" : "")}")));
        return string.Concat(lines.Select(l => "\n" + l));
    }

    private static string Deed(string id) => id switch
    {
        "peace" => "мир", "storm" => "узяте місто", "troll" => "убитий троль", "wolves" => "убитий вовк", "fight" => "здоланий нападник", "thief" => "спійманий злодій",
        "fire" => "згашена пожежа", "rescue" => "винесений поранений", "orphan" => "взята сирота", "scar" => "пережита тяжка рана", "burnt" => "згоріла хата", _ => id,
    };

    /// <summary>«підмайстер, до майстра 40%», «майстер, робота швидша на 20%».</summary>
    private static string Progress(GameWorld w, Settler s, string skill)
    {
        var rules = w.Defs.Skills;
        var (level, done) = (SkillRules.Level(w, s, skill), SkillRules.Practice(s, skill));
        if (level == SkillLevel.Master) return $"майстер: робить на {(rules.MasterSpeed - 1) * 100:0}% швидше";
        var (from, to, next) = level == SkillLevel.Journeyman ? (rules.JourneymanDays, rules.MasterDays, "майстра") : (0, rules.JourneymanDays, "підмайстра");
        return $"{Level(level)}, до {next} {Math.Floor((done - from) / (to - from) * 100):0}%";
    }

    /// <summary>A worker in a building's list: «Остап Коваль (майстер)»; a novice is just named.</summary>
    public static string Worker(GameWorld w, Settler s, BuildingId at) =>
        ClanRules.FullName(w, s) + (SkillRules.Of(w, at) is { } skill && SkillRules.Level(w, s, skill.Id) is > SkillLevel.Novice and var level ? $" ({Level(level)})" : "");

    /// <summary>Masters by trade and the named families, for the statistics; empty while there are none.</summary>
    public static string Count(GameWorld w)
    {
        var lines = new List<string>();
        if (w.Masters.Count > 0) lines.Add("Майстри: " + string.Join(", ", w.Masters.OrderBy(m => m.Skill, StringComparer.Ordinal).ThenBy(m => m.Id).Select(m => $"{m.Name} ({w.Defs.Skill(m.Skill)!.Title(m.Sex)})")));
        if (w.Clans.Count > 0) lines.Add("Роди: " + string.Join(", ", w.Clans.Values.Select(c => $"{ClanRules.Family(w, c)} {ClanRules.Members(w, c.Id).Count()}")));
        return string.Join("\n", lines);
    }
}
