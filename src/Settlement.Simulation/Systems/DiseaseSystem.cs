using Settlement.Core.Randomness;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Sickness: a sick settler loses health every day (no recovery meanwhile) and works slower; it
/// infects healthy settlers nearby or sharing its home; after the disease's duration it passes
/// and leaves some immunity. Treatment at a healer ends it early (see <see cref="SettlerSystem"/>).
/// </summary>
public sealed class DiseaseSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var days = c.Dt * Interval / w.Defs.Calendar.SecondsPerDay;
        var sick = w.Settlers.Where(s => s.Disease is not null).ToList();
        if (sick.Count == 0) return;
        var rng = new DeterministicRng(w.Seed ^ (0xA24BAED4963EE407UL * (ulong)(c.Tick + 1)) ^ 0x51C4UL);

        // Somebody who knows the herbs helps everyone (Ф4).
        var deals = w.Defs.Diplomacy.Deals;
        var (cure, harm) = DealRules.HasHerbalist(w) ? (deals.HerbalistCure, deals.HerbalistHarm) : (1, 1);
        foreach (var s in sick)
        {
            var disease = w.Defs.Disease(s.Disease!);
            s.Health = Math.Max(0, s.Health - disease.HealthLossPerDay * harm * days);
            s.HarmCause = disease.Id;
            s.DiseaseLeft -= days * cure;

            // Spreading: each healthy settler close by (or at home with it) may catch it.
            var chance = disease.SpreadChancePerDay * days;
            foreach (var other in w.Settlers)
            {
                if (other.Nursed || other.Disease is not null || other.ImmuneUntilDay > w.Day) continue;
                var close = other.Position.DistanceTo(s.Position) <= disease.SpreadRadius
                            || (other.Home is { } h && h == s.Home);
                if (!close || rng.NextDouble() >= chance) continue;
                other.Disease = disease.Id;
                other.DiseaseLeft = disease.DurationDays;
                c.Events.Publish(new SettlerFellSick(other.Id, disease.Id));
            }

            if (s.DiseaseLeft <= 0 && w.Cure(s)) c.Events.Publish(new SettlerRecovered(s.Id, Treated: false));
        }
    }

}
