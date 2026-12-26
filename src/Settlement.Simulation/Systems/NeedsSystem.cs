using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Needs decay over time; passive needs (home, coverage) recover while satisfied. From the needs
/// come mood and work efficiency; vital needs at zero cost health, and at zero health the settler
/// dies. Also tracks famine (somebody starving while no food is stored).
/// Active needs are satisfied by settlers' own plans (see <see cref="SettlerSystem"/>).
/// </summary>
public sealed class NeedsSystem : ISimulationSystem
{
    /// <summary>Died with no health left and nothing particular to blame.</summary>
    public const string WeaknessCause = "health";

    public int Interval => 5;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var defs = w.Defs;
        var settings = defs.NeedSettings;
        var days = c.Dt * Interval / defs.Calendar.SecondsPerDay;
        var totalWeight = defs.Needs.Sum(n => n.Weight);
        var minEfficiency = settings.Mood.MinEfficiency;
        var coverage = CoverageSources(w);
        var feast = CampaignRules.Feasts(w, c.Tick * c.Dt / defs.Calendar.SecondsPerDay) ? defs.Diplomacy.Campaign.FeastMood : 0;
        var dead = new List<(Settler Settler, string Cause)>();
        var now = c.Tick * c.Dt / defs.Calendar.SecondsPerDay;
        var (wounds, burial) = (defs.Threats.Wounds, defs.Threats.Burial);
        var council = ElderRules.Mood(w);
        var unburied = BurialRules.MoodLoss(w, now);

        // Babies live as those who look after them do, and those eat for both (С3).
        var nurses = new Dictionary<int, double>();
        var babies = new Dictionary<int, Settler>();
        foreach (var baby in w.Settlers.Where(s => s.Nursed))
            if (FamilyRules.CarerOf(w, baby) is { Nursed: false } carer)
            {
                babies[baby.Id.Value] = carer;
                nurses[carer.Id.Value] = nurses.GetValueOrDefault(carer.Id.Value) + w.NeedFactor(baby, settings.FoodNeed);
            }

        foreach (var s in w.Settlers)
        {
            if (babies.TryGetValue(s.Id.Value, out var nurse)) nurse.Needs.CopyTo(s.Needs, 0);
            else for (var i = 0; i < defs.Needs.Count; i++)
            {
                var need = defs.Needs[i];
                var delta = need.DecayPerDay * days;
                s.Needs[i] = need.Kind switch
                {
                    NeedKind.Home => s.Needs[i] + (HasHome(w, s) ? delta : -delta),
                    NeedKind.Coverage => s.Needs[i] + (IsCovered(w, s, need.Id, coverage) ? delta : -delta),
                    _ => s.Needs[i] - delta * w.NeedDecayFactor(need.Id) * (w.NeedFactor(s, need.Id) + (need.Id == settings.FoodNeed ? nurses.GetValueOrDefault(s.Id.Value) : 0)),
                };
                s.Needs[i] = Math.Clamp(s.Needs[i], 0, 1);
            }

            var mood = 0.0;
            for (var i = 0; i < defs.Needs.Count; i++) mood += defs.Needs[i].Weight * s.Needs[i];
            s.Mood = totalWeight > 0 ? mood / totalWeight : 1;
            // Combinations make some homes nicer to live in (stage R5).
            if (s.Home is { } home) s.Mood = Math.Min(1, s.Mood + w.Combos.BonusOf(home).Mood);
            if (s.Spouse is not null && DealRules.HomeTogether(w, s)) s.Mood = Math.Min(1, s.Mood + defs.Diplomacy.Deals.CoupleMood);
            s.Mood = Math.Min(1, s.Mood + feast + MemorialRules.Mood(w, s, now) + FamilyRules.Mood(w, s, now) + council);
            s.Mood = Math.Max(0, s.Mood - unburied - (s.Grief > 0 ? burial.GriefMood : 0));
            s.Efficiency = minEfficiency + (1 - minEfficiency) * s.Mood;
            s.Efficiency *= AgeRules.WorkSpeed(w, s, s.Workplace);
            if (s.Disease is { } disease) s.Efficiency *= defs.Disease(disease).WorkSpeed;

            string? lacking = null;
            var harm = 0.0;
            var allVitalOk = true;
            for (var i = 0; i < defs.Needs.Count; i++)
            {
                if (s.Needs[i] <= 0) s.Efficiency *= defs.Needs[i].LackWorkSpeed;
                if (!defs.Needs[i].Vital) continue;
                if (s.Needs[i] <= 0)
                {
                    // Of several lacks the one that hurts most counts.
                    var hurts = defs.Needs[i].DamagePerDay ?? settings.Health.DamagePerDay;
                    if (defs.Needs[i].Id == settings.FoodNeed) hurts *= w.Difficulty.Hunger;
                    if (hurts > harm) (lacking, harm) = (defs.Needs[i].Id, hurts);
                }
                if (s.Needs[i] <= settings.Health.RecoverAbove) allVitalOk = false;
            }
            var slain = s.Health <= 0; // the blow was the end, whatever else was missing
            if (lacking is not null) s.Health -= harm * EnduranceOf(w, s, settings.Health.DamageSpread) * days;
            // Health at zero (wounds, disease) is fatal: recovery must not lift it back before the check.
            else if (allVitalOk && s.Disease is null && s.Wound is not { Festering: true } && s.Health > 0)
                s.Health += settings.Health.RecoveryPerDay * (s.Wound is null ? 1 : wounds.RecoverFactor) * days;
            s.Health = Math.Clamp(s.Health, 0, 1);
            // Cause: the blow that killed it, a missing vital need, else what hurt it last (enemy, disease), else plain health.
            if (s.Health <= 0) dead.Add((s, (slain ? s.HarmCause : null) ?? lacking ?? s.HarmCause ?? WeaknessCause));
        }

        foreach (var (s, cause) in dead)
        {
            w.Die(s, cause, now);
            w.Stats.Died();
            c.Events.Publish(new SettlerDied(s.Id, ClanRules.KnownAs(w, s), cause, s.Position, w.AgeOf(s), s.Sex));
        }

        var food = defs.NeedIndex(settings.FoodNeed);
        var famine = w.Settlers.Any(s => s.Needs[food] <= 0) && w.StockValueFor(settings.FoodNeed) <= 0;
        if (famine != w.Famine)
        {
            w.Famine = famine;
            c.Events.Publish(new FamineChanged(famine));
        }
    }

    /// <summary>How fast want wears this settler down: 1 ± spread, always the same for the same person.</summary>
    private static double EnduranceOf(GameWorld w, Settler s, double spread) =>
        spread <= 0 ? 1 : 1 + spread * (2 * new DeterministicRng(w.Seed ^ ((ulong)s.Id.Value * 0x9E3779B97F4A7C15UL)).NextDouble() - 1);

    private static bool HasHome(GameWorld w, Settler s) => s.Home is { } h && w.IsComplete(h);

    private static List<(string Need, Vec2 Position, double Radius)> CoverageSources(GameWorld w)
    {
        var list = new List<(string, Vec2, double)>();
        foreach (var b in w.Buildings)
        {
            var def = w.Defs.Building(b.DefId);
            if (def.CoverageNeed is { } need && w.IsComplete(b.Id)) list.Add((need, b.Position, def.CoverageRadius));
        }
        return list;
    }

    private static bool IsCovered(GameWorld w, Settler s, string need, List<(string Need, Vec2 Position, double Radius)> sources)
    {
        if (s.Home is not { } home || w.GetBuilding(home) is not { } house) return false;
        foreach (var (n, p, r) in sources)
            if (n == need && p.DistanceTo(house.Position) <= r) return true;
        return false;
    }
}
