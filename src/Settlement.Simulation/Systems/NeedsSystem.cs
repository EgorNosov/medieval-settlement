using Settlement.Core.Defs;
using Settlement.Core.Geometry;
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
        var dead = new List<(Settler Settler, string Cause)>();

        foreach (var s in w.Settlers)
        {
            for (var i = 0; i < defs.Needs.Count; i++)
            {
                var need = defs.Needs[i];
                var delta = need.DecayPerDay * days;
                s.Needs[i] = need.Kind switch
                {
                    NeedKind.Home => s.Needs[i] + (HasHome(w, s) ? delta : -delta),
                    NeedKind.Coverage => s.Needs[i] + (IsCovered(w, s, need.Id, coverage) ? delta : -delta),
                    _ => s.Needs[i] - delta * w.NeedDecayFactor(need.Id) * w.RaceNeedFactor(s.RaceId, need.Id),
                };
                s.Needs[i] = Math.Clamp(s.Needs[i], 0, 1);
            }

            var mood = 0.0;
            for (var i = 0; i < defs.Needs.Count; i++) mood += defs.Needs[i].Weight * s.Needs[i];
            s.Mood = totalWeight > 0 ? mood / totalWeight : 1;
            // Combinations make some homes nicer to live in (stage R5).
            if (s.Home is { } home) s.Mood = Math.Min(1, s.Mood + w.Combos.BonusOf(home).Mood);
            s.Efficiency = minEfficiency + (1 - minEfficiency) * s.Mood;
            if (s.Disease is { } disease) s.Efficiency *= defs.Disease(disease).WorkSpeed;

            string? lacking = null;
            var allVitalOk = true;
            for (var i = 0; i < defs.Needs.Count; i++)
            {
                if (!defs.Needs[i].Vital) continue;
                if (s.Needs[i] <= 0) lacking ??= defs.Needs[i].Id;
                if (s.Needs[i] <= settings.Health.RecoverAbove) allVitalOk = false;
            }
            if (lacking is not null) s.Health -= settings.Health.DamagePerDay * days;
            // Health at zero (wounds, disease) is fatal: recovery must not lift it back before the check.
            else if (allVitalOk && s.Disease is null && s.Health > 0) s.Health += settings.Health.RecoveryPerDay * days;
            s.Health = Math.Clamp(s.Health, 0, 1);
            // Cause: a missing vital need, else what hurt it last (enemy, disease), else plain health.
            if (s.Health <= 0) dead.Add((s, lacking ?? s.HarmCause ?? "health"));
        }

        foreach (var (s, cause) in dead)
        {
            w.RemoveSettler(s.Id);
            w.Stats.Died();
            c.Events.Publish(new SettlerDied(s.Id, s.Name, cause, s.Position));
        }

        var food = defs.NeedIndex(settings.FoodNeed);
        var famine = w.Settlers.Any(s => s.Needs[food] <= 0) && w.StockValueFor(settings.FoodNeed) <= 0;
        if (famine != w.Famine)
        {
            w.Famine = famine;
            c.Events.Publish(new FamineChanged(famine));
        }
    }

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
