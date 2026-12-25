using System.Globalization;
using System.Text;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>How a resource keeps and how much of it is seed (stage С1), in the player's words; empty when there is nothing to say.</summary>
public static class StoringText
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("uk-UA");

    public static string Of(GameWorld w, string resource)
    {
        var text = new StringBuilder();
        if (SpoilRules.PerDay(w, resource) is > 0 and var rate)
        {
            text.AppendLine($"Псується: {(rate * 100).ToString("0.#", Uk)}% на добу в цю пору.");
            var best = SpoilRules.BestPlace(w);
            if (best < 1) text.AppendLine($"У льосі: {(rate * best * 100).ToString("0.#", Uk)}%.");
            else if (SpoilRules.IsQuick(w, resource) && w.Defs.Buildings.FirstOrDefault(b => b.FoodOnly) is { } cellar) text.AppendLine($"Повільніше псується там, де є {cellar.Name.ToLowerInvariant()}.");
            if (w.Stats.History is [.., var last] && last.Spoiled.GetValueOrDefault(resource) is > 0 and var lost) text.AppendLine($"За минулу добу зіпсувалося: {lost}.");
        }
        if (w.Defs.Crops.Any(c => c.Resource == resource && c.SeedPer100M2 > 0))
        {
            var need = SoilRules.SeedNeeded(w, resource);
            if (w.EatSeed) text.AppendLine($"Насіння дозволено з'їсти. На посів треба {need}.");
            else if (SoilRules.SeedKept(w, resource) is > 0 and var kept) text.AppendLine($"На посів відкладено: {kept}.");
        }
        return text.ToString().TrimEnd();
    }
}
