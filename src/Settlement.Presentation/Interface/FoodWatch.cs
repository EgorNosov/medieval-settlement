using System.Globalization;
using System.Text;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>The food outlook in the player's words: a few for the top bar, all of it for the hint.</summary>
public static class FoodWatch
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>Whether the food is short and no field sown now can help any more.</summary>
    public static bool IsPressing(FoodOutlook o) => o.Missing > 0 && (o.SownIn is not { } sown || o.RunsOutIn < sown);

    /// <summary>For the top bar: does the food last until next year's harvest?</summary>
    public static string Short(GameWorld w, FoodOutlook o)
    {
        if (o.UsePerDay <= 0) return "";
        if (o.Missing <= 0) return FoodOutlookRules.ShortOfReserve(w, o) > 0 ? "до врожаю вистачить, але без запасу" : "до врожаю вистачить";
        return $"до врожаю бракує {o.MissingGrain} {Crop(w)}";
    }

    public static string Explain(GameWorld w, FoodOutlook o)
    {
        if (o.UsePerDay <= 0) return "";
        var text = new StringBuilder();
        double Days(double food) => food / o.UsePerDay;
        string Line(string words, double food) => $"  {words}: на {Days(food).ToString("0", Uk)} дн.";
        text.AppendLine($"Новий урожай після зими — через {o.HarvestIn} дн. Їжі до нього:");
        text.AppendLine(Line("на складах і в майстернях, разом із зерном", o.Stored));
        if (o.Coming > 0) text.AppendLine(Line("дасть поле цього року", o.Coming));
        if (o.Gathered > 0) text.AppendLine(Line("зберуть у лісі", o.Gathered));
        if (o.Spoiled >= o.UsePerDay) text.AppendLine(Line("зіпсується в коморах", o.Spoiled));
        if (o.NextSeed > 0) text.AppendLine(Line("треба лишити на весняний посів", o.NextSeed));
        if (o.Missing <= 0 && FoodOutlookRules.ShortOfReserve(w, o) is > 0 and var more)
        {
            text.AppendLine($"Цього вистачить, якщо не буде лиха. На грабунки, пожежі й негоду радять мати ще їжі на {FoodOutlookRules.ThreatReserve(w).ToString("0", Uk)} дн.");
            if (o.SowDaysLeft > 0 && o.PerField > 0) text.AppendLine($"Це врожай {Fields((int)Math.Ceiling(more / o.PerField))}. Сіяти ще {o.SowDaysLeft} дн.");
        }
        else if (o.Missing <= 0) text.AppendLine("Цього вистачить.");
        else
        {
            text.AppendLine($"Бракує {o.MissingGrain} {Crop(w)}; їжа скінчиться через {o.RunsOutIn} дн.");
            text.AppendLine(IsPressing(o)
                ? "Посіяне зараз не встигне: допоможуть ягоди й торгівля."
                : $"Це врожай {Fields(o.MissingFields)}. Сіяти ще {o.SowDaysLeft} дн.");
        }
        if (NoRoom(w) is { Length: > 0 } noRoom) text.AppendLine(noRoom);
        if (!FoodOutlookRules.AllowsNewcomers(w, 1)) text.AppendLine("Новачки не йдуть: їжі на них не вистачить.");
        return text.ToString().TrimEnd();
    }

    /// <summary>That the coming harvest will not fit into the stores; empty when it will.</summary>
    public static string NoRoom(GameWorld w) =>
        FoodOutlookRules.HarvestWithoutRoom(w) is > 0 and var units ? $"Урожай не вміститься: бракує місця на {units} од. Потрібен склад." : "";

    /// <summary>"зерна": the food crop in the genitive, as the interface counts it.</summary>
    private static string Crop(GameWorld w) => w.Defs.FoodWorth("grain") > 0 ? "зерна" : "їжі";

    private static string Fields(int n) => n % 10 == 1 && n % 100 != 11 ? $"{n} поля" : $"{n} полів";
}
