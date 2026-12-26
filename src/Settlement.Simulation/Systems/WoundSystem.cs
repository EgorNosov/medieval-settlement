using Settlement.Core.Randomness;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Wounds (realism stage С2): they close in time, sooner when a healer dressed them; left alone they
/// may fester, which takes health every day. A deep one can leave the settler lame, else a scar.
/// Lying in bed and going to the healer are up to <see cref="SettlerSystem"/>.
/// </summary>
public sealed class WoundSystem : ISimulationSystem
{
    public const string FesterCause = "wound";

    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var wounded = w.Settlers.Where(s => s.Wound is not null).ToList();
        if (wounded.Count == 0) return;
        var rules = w.Defs.Threats.Wounds;
        var days = c.Dt * Interval / w.Defs.Calendar.SecondsPerDay;
        // Somebody who knows the herbs helps with wounds as with fevers.
        var care = DealRules.HasHerbalist(w) ? w.Defs.Diplomacy.Deals.HerbalistHarm : 1;
        foreach (var s in wounded)
        {
            var wound = s.Wound!;
            var rng = new DeterministicRng(w.Seed ^ (0xD6E8FEB86659FD93UL * (ulong)(c.Tick + 1)) ^ (0x9E3779B97F4A7C15UL * (ulong)s.Id.Value));
            if (wound.Festering)
            {
                s.Health = Math.Max(0, s.Health - rules.FesterLossPerDay * care * days);
                s.HarmCause = FesterCause;
                wound.Worst = Math.Min(wound.Worst, s.Health);
                wound.DaysLeft -= days;
                if (wound.DaysLeft > 0) continue;
                (wound.Festering, wound.DaysLeft) = (false, rules.HealDays / 2);
                continue;
            }
            wound.DaysLeft -= days * (wound.Treated ? rules.HealDays / rules.TreatedHealDays : 1);
            if (wound.DaysLeft <= 0)
            {
                var deep = wound.Worst < rules.DeepBelow;
                var lame = deep && !s.Lame && rng.NextDouble() < (wound.Treated ? rules.LameChanceTreated : rules.LameChance);
                if (lame) s.Lame = true;
                else if (deep) s.Scar = wound.Cause;
                s.Wound = null;
                if (deep) SkillRules.Did(w, s, "scar");
                c.Events.Publish(new WoundHealed(s.Id, lame, deep && !lame));
            }
            else if (!wound.Treated && rng.NextDouble() < rules.FesterPerDay * care * days)
            {
                (wound.Festering, wound.DaysLeft) = (true, rules.FesterDays);
                c.Events.Publish(new WoundFestered(s.Id));
            }
        }
    }
}
