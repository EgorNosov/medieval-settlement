using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Trades and families (realism stage С3). Notices new masters and the death of old ones at once; once a day finds
/// teachers for the children and keeps families and their names. The skill itself grows with the work (<see cref="SettlerSystem"/>).
/// </summary>
public sealed class SkillSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (!w.Defs.Skills.Enabled) return;
        Masters(c);
        if (w.LastSkillDay == w.Day) return;
        w.LastSkillDay = w.Day;
        Pupils(c);
        Lines(w);
        Names(c);
    }

    private static void Masters(SimContext c)
    {
        var w = c.World;
        for (var i = w.Masters.Count - 1; i >= 0; i--)
        {
            var m = w.Masters[i];
            if ((w.GetSettler(new SettlerId(m.Id)) ?? w.GetAway(new SettlerId(m.Id))) is { } alive)
            {
                if (ClanRules.FullName(w, alive) is var name && name != m.Name) w.Masters[i] = m with { Name = name };
                continue;
            }
            w.Masters.RemoveAt(i);
            c.Events.Publish(new MasterGone(m, SkillRules.HeirOf(w, m)?.Id));
        }
        foreach (var s in w.Settlers)
            foreach (var (skill, _) in s.Skills)
                if (SkillRules.IsMaster(w, s, skill) && !w.Masters.Any(m => m.Id == s.Id.Value && m.Skill == skill))
                    w.Masters.Add(new MasterRecord(s.Id.Value, ClanRules.FullName(w, s), s.Sex, skill));
    }

    private static void Pupils(SimContext c)
    {
        var w = c.World;
        foreach (var child in w.Settlers)
        {
            if (!FamilyRules.IsChild(w, child) || w.AgeOf(child) < w.Defs.Skills.ApprenticeAge) continue;
            // It stays with its teacher while that one can teach: a dead one, or one who has left the trade, is replaced.
            if (child.Teacher is { } id && w.GetSettler(new SettlerId(id)) is { } now && SkillRules.Teaches(w, now) is not null) continue;
            if (w.GetAway(new SettlerId(child.Teacher ?? -1)) is not null) continue;
            var teacher = SkillRules.TeacherFor(w, child);
            child.Teacher = teacher?.Id.Value;
            if (teacher is not null) c.Events.Publish(new PupilTaken(child.Id, teacher.Id, SkillRules.Teaches(w, teacher)!.Id));
        }
    }

    /// <summary>Children belong to their father's line, a couple to one line.</summary>
    private static void Lines(GameWorld w)
    {
        Settler? Find(int? id) => id is { } x ? w.GetSettler(new SettlerId(x)) ?? w.GetAway(new SettlerId(x)) : null;
        var all = w.Settlers.Concat(w.Away).ToList();
        foreach (var s in all)
            if (s.Spouse is { } id && s.Id.Value < id && Find(id) is { } other && ClanRules.IdOf(s) != ClanRules.IdOf(other))
                s.Clan = other.Clan = ClanRules.Shared(w, s, other);
        foreach (var s in all)
            if (s.Clan is null && (Find(s.Father) ?? Find(s.Mother)) is { } parent) s.Clan = ClanRules.IdOf(parent);
    }

    private static void Names(SimContext c)
    {
        var w = c.World;
        var all = w.Settlers.Concat(w.Away).ToList();
        foreach (var id in w.Clans.Keys.Where(id => all.All(s => ClanRules.IdOf(s) != id)).ToList()) w.Clans.Remove(id); // the line has died out

        foreach (var line in all.GroupBy(ClanRules.IdOf).OrderBy(g => g.Key))
        {
            w.Clans.TryGetValue(line.Key, out var clan);
            if (ClanRules.DeedOf(w, line.ToList(), clan) is var (deed, hero))
            {
                var old = clan is null ? null : ClanRules.Family(w, clan);
                w.Clans[line.Key] = clan = new Clan { Id = line.Key, Deed = deed.Id, Hero = hero.Id.Value, Name = ClanRules.FreeName(w, "", deed.Id, line.Key), Story = [.. clan?.Story ?? []] };
                Remember(w, clan, hero);
                c.Events.Publish(new ClanNamed(line.Key, ClanRules.Family(w, clan), old, hero.Id, deed.Id));
                continue;
            }
            if (clan is null)
            {
                var first = line.SelectMany(s => s.Skills.Where(x => SkillRules.IsMaster(w, s, x.Key)).Select(x => (Who: s, Skill: x.Key)))
                    .OrderBy(x => x.Who.Born).ThenBy(x => x.Who.Id.Value).ThenBy(x => x.Skill, StringComparer.Ordinal).FirstOrDefault();
                if (first.Who is null) continue;
                w.Clans[line.Key] = clan = new Clan { Id = line.Key, Skill = first.Skill, Name = ClanRules.FreeName(w, first.Skill, null, line.Key) };
                Remember(w, clan, first.Who);
                c.Events.Publish(new ClanNamed(line.Key, ClanRules.Family(w, clan), null, first.Who.Id));
            }
            Secret(c, clan, line);
            if (ClanRules.NewTrade(w, clan) is not { } trade) { clan.DriftsSince = null; continue; }
            clan.DriftsSince ??= w.Day;
            if (w.Day - clan.DriftsSince < w.Defs.Skills.RenameAfterDays) continue;
            var before = ClanRules.Family(w, clan);
            w.Clans[clan.Id] = clan = new Clan { Id = clan.Id, Skill = trade, Name = ClanRules.FreeName(w, trade, null, clan.Id), Story = [.. clan.Story] };
            var eldest = line.OrderBy(s => s.Born).ThenBy(s => s.Id.Value).First();
            Remember(w, clan, eldest);
            c.Events.Publish(new ClanNamed(clan.Id, ClanRules.Family(w, clan), before, eldest.Id));
        }
    }

    /// <summary>The family's story keeps every name it has borne.</summary>
    private static void Remember(GameWorld w, Clan clan, Settler who) =>
        clan.Story.Add(new ClanChapter(w.Day, ClanRules.Family(w, clan), clan.Deed is null ? clan.Skill : null, clan.Deed, who.Name));

    /// <summary>Masters of the family's trade from generation to generation come to know its secret.</summary>
    private static void Secret(SimContext c, Clan clan, IEnumerable<Settler> line)
    {
        var w = c.World;
        if (clan.Deed is not null || w.Defs.Skills.SecretGenerations is not (> 0 and var enough)) return;
        foreach (var s in line.Where(s => SkillRules.IsMaster(w, s, clan.Skill)).OrderBy(s => s.Born).ThenBy(s => s.Id.Value))
        {
            if (ClanRules.Generation(clan, s) < enough || clan.Secret) continue;
            clan.Secret = true;
            c.Events.Publish(new SecretFound(clan.Id, s.Id));
        }
    }
}
