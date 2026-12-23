using Settlement.Simulation.Economy;

namespace Settlement.Presentation.Interface;

/// <summary>Which way a stock has been going (stage R12c).</summary>
public static class StockTrend
{
    /// <summary>
    /// 1 when the stock grew on each of the last <paramref name="days"/> finished days, -1 when it
    /// shrank on each, else 0. It compares what lay in the stores, so trade and theft count too.
    /// </summary>
    public static int Of(IReadOnlyList<DayRecord> history, string resource, int days)
    {
        if (days < 1 || history.Count < days + 1) return 0;
        var direction = 0;
        for (var i = history.Count - days; i < history.Count; i++)
        {
            if (!history[i - 1].Stock.TryGetValue(resource, out var before) || !history[i].Stock.TryGetValue(resource, out var after)) return 0;
            var step = Math.Sign(after - before);
            if (step == 0 || direction != 0 && step != direction) return 0;
            direction = step;
        }
        return direction;
    }
}
