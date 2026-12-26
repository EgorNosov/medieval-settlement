using Settlement.Core.Randomness;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Old age (realism stage С3): old soldiers lay down their arms; whoever has lived its years takes to bed and dies some
/// days later. Its family may come to say goodbye and inherits. Once a day somebody may get a nickname and the respected old may form a council. Lying in bed is up to <see cref="SettlerSystem"/>, lighter work to <see cref="LaborSystem"/>.
/// </summary>
public sealed class AgeSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var now = c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay;
        if (AgeRules.Settings(w).Enabled)
            foreach (var s in w.Settlers.Where(s => s.Embassy is null && AgeRules.IsOld(w, s)).ToList()) // who is on a journey waits for the way home
                Age(c, s, now);
        if (w.LastAgeDay == w.Day) return;
        w.LastAgeDay = w.Day;
        Nicknames(c);
        var elders = ElderRules.Elders(w);
        var council = elders.Count > 0 && elders.Count >= AgeRules.Settings(w).CouncilSize;
        if (council == w.HasCouncil) return;
        w.HasCouncil = council;
        c.Events.Publish(new CouncilChanged(council ? [.. elders.Select(s => s.Id)] : []));
    }

    /// <summary>The heir works with the old one's tools, or wears its clothes, until they wear out.</summary>
    private static void Leave(SimContext c, Settler elder, Settler heir, string thing)
    {
        var defs = c.World.Defs;
        if (thing == defs.Population.ToolResource) (heir.ToolLife, elder.ToolLife) = (elder.ToolLife, 0);
        else
        {
            var i = defs.NeedIndex(defs.Population.OldAge.ClothesNeed);
            heir.Needs[i] = elder.Needs[i];
        }
        heir.Heirloom = new Heirloom(thing, elder.Name);
        c.Events.Publish(new HeirloomLeft(heir.Id));
    }

    private static void Age(SimContext c, Settler s, double now)
    {
        var w = c.World;
        if (s.IsSoldier)
        {
            w.Discharge(s);
            c.Events.Publish(new SoldierDisbanded(s.Id));
            c.Events.Publish(new ElderRetired(s.Id));
        }
        if (s.FadesUntil is { } until)
        {
            if (now < until || s.Carrier is not null) return;
            if (ElderRules.Heirloom(w, s) is var (heir, thing)) Leave(c, s, heir, thing);
            w.Die(s, AgeRules.Cause, now, AgeRules.Settings(w).Grief);
            w.Stats.Died();
            c.Events.Publish(new SettlerDied(s.Id, ClanRules.KnownAs(w, s), AgeRules.Cause, s.Position, w.AgeOf(s), s.Sex));
            return;
        }
        if (!AgeRules.HasLived(w, s)) return;
        s.FadesUntil = now + AgeRules.Settings(w).FadingDays;
        if (s.Workplace is { } job) w.GetState(job)?.Workers.Remove(s.Id);
        s.Workplace = null;
        w.AbortPlan(s);
        var lost = w.Masters.FirstOrDefault(m => m.Id == s.Id.Value && SkillRules.HeirOf(w, m) is null);
        c.Events.Publish(new ElderFades(s.Id, lost?.Skill));
    }

    private static void Nicknames(SimContext c)
    {
        var w = c.World;
        var defs = w.Defs.Population.Nicknames;
        if (defs.Count == 0) return;
        var rng = new DeterministicRng(w.Seed ^ (0xD1B54A32D192ED03UL * (ulong)(w.Day + 1)) ^ 0x41C4UL);
        foreach (var s in w.Settlers)
        {
            s.Temper += (s.Mood - s.Temper) * w.Defs.Population.TemperPace;
            var roll = rng.NextDouble();
            if (s.Nickname is not null || FamilyRules.IsChild(w, s) || AgeRules.IsFading(s)) continue;
            foreach (var def in defs)
            {
                if (roll >= def.PerDay || !NicknameRules.Fits(w, s, def) || NicknameRules.Free(w, def) is not { } name) continue;
                s.Nickname = name;
                c.Events.Publish(new NicknameGiven(s.Id));
                break;
            }
        }
    }
}
