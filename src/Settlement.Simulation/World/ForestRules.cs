using Settlement.Core.Events;
using Settlement.Core.Geometry;

namespace Settlement.Simulation.World;

/// <summary>The trees the woodcutters can reach.</summary>
/// <param name="Standing">Wood in them, the planted ones included.</param>
/// <param name="CutPerDay">Wood cut a day lately.</param>
public sealed record ForestOutlook(int Standing, double CutPerDay)
{
    /// <summary>Days until they are gone; null = nothing is cut.</summary>
    public double? Days => CutPerDay > 0 ? Standing / CutPerDay : null;
}

/// <summary>Whether the forest around the woodcutters lasts; worked out from the world's state and kept nowhere.</summary>
public static class ForestRules
{
    private const string Wood = "wood";

    /// <summary>Null when there is no woodcutter.</summary>
    public static ForestOutlook? Of(GameWorld w)
    {
        var deposits = w.Map.Deposits;
        var amount = w.Regrowth(Wood)?.Amount ?? 0;
        var index = w.Defs.Resources.ToList().FindIndex(r => r.Id == Wood);
        var seen = new HashSet<int>(); // only asked and counted, never gone through
        var (any, standing) = (false, 0);
        foreach (var b in w.Buildings)
        {
            if (w.Defs.Building(b.DefId).Harvest is not { Resource: Wood } harvest || !w.IsComplete(b.Id)) continue;
            any = true;
            var (x0, y0) = w.Map.CellOf(b.Position - new Vec2(harvest.Radius, harvest.Radius));
            var (x1, y1) = w.Map.CellOf(b.Position + new Vec2(harvest.Radius, harvest.Radius));
            for (var y = Math.Max(0, y0); y <= Math.Min(w.Map.Height - 1, y1); y++)
            for (var x = Math.Max(0, x0); x <= Math.Min(w.Map.Width - 1, x1); x++)
            {
                var wood = deposits.HasSapling(x, y) ? amount : deposits.HasDeposit(x, y) && deposits.ResourceAt(x, y) == index ? deposits.AmountAt(x, y) : 0;
                if (wood > 0 && w.Map.CellCenter(x, y).DistanceTo(b.Position) <= harvest.Radius && seen.Add(y * w.Map.Width + x)) standing += wood;
            }
        }
        if (!any) return null;
        var days = w.Stats.History.TakeLast(Math.Max(1, w.Defs.WorldGen.ForestPaceDays)).ToList();
        return new ForestOutlook(standing, days.Count == 0 ? 0 : days.Average(d => d.Produced.GetValueOrDefault(Wood)));
    }

    /// <summary>Days the trees still last if that is worth a warning, else null. The first days, when everything is built at once, say nothing of the pace.</summary>
    public static double? RunsOutIn(GameWorld w) => Of(w) is { } o && (o.Standing == 0 ? 0 : w.Stats.History.Count < w.Defs.WorldGen.ForestPaceDays ? null : o.Days) is { } days && days < w.Defs.WorldGen.ForestWarningDays ? days : null;
}

/// <summary>The trees in the woodcutters' reach will be gone in so many days.</summary>
public sealed record ForestRunsOut(int Days) : IDomainEvent;
