using System.Text;
using Settlement.Core.Defs;
using Settlement.Presentation.Interface;
using Settlement.Simulation.World;

namespace Settlement.Game.UI.Panels;

/// <summary>What the top bar's hints and the resource panel say about a resource.</summary>
public static class ResourceText
{
    public static string Stock(GameWorld w, ResourceDef r, InterfaceLook look)
    {
        var stats = w.Stats;
        var text = new StringBuilder();
        text.AppendLine($"{r.Name}: {w.StockTotal(r.Id)}");
        text.AppendLine($"Сьогодні: +{stats.ProducedToday.GetValueOrDefault(r.Id)} / −{stats.ConsumedToday.GetValueOrDefault(r.Id)}");
        if (stats.History.Count > 0)
            text.AppendLine($"За день у середньому: +{stats.AveragePerDay(r.Id, produced: true):0.#} / −{stats.AveragePerDay(r.Id, produced: false):0.#}");
        var trend = StockTrend.Of(stats.History, r.Id, look.TrendDays);
        if (trend != 0) text.AppendLine($"Запас {(trend > 0 ? "росте" : "тане")} {look.TrendDays}+ дн. поспіль");
        if (StockWatch.Scarce(w, look).FirstOrDefault(x => x.Resources.Contains(r.Id)) is { } scarce)
            text.AppendLine($"Мало! {w.Defs.Needs[w.Defs.NeedIndex(scarce.Need)].Name}: запасу на ≈{scarce.DaysLeft:0.#} дн.");
        return text.Tidy();
    }

    public static string Use(GameWorld w, ResourceUse use) => use.Kind switch
    {
        ResourceUseKind.Recipe => "сировина: " + w.Defs.Building(use.Id).Name,
        ResourceUseKind.Need => "потреба мешканців: " + Names.Need(w, use.Id),
        ResourceUseKind.Fuel => "вогнища в хатах",
        ResourceUseKind.Tools => "робочі інструменти мешканців",
        ResourceUseKind.Equipment => "спорядження: " + w.Defs.Unit(use.Id).Name.ToLowerInvariant(),
        _ => "будівництво" + (use.Amount > 0 ? $" (ще треба {use.Amount})" : ""),
    };
}
