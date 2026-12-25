using Settlement.Simulation.Engine;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>What the panel of a settler says about wounds, old hurts and mourning (realism stage С2).</summary>
public static class WoundText
{
    public static string Of(GameWorld w, Settler s)
    {
        var lines = new List<string>();
        if (s.Wound is { } wound)
        {
            var rate = wound.Treated ? w.Defs.Threats.Wounds.TreatedHealDays / w.Defs.Threats.Wounds.HealDays : 1;
            lines.Add(wound.Festering ? "Рана загноїлась! Без травниці може померти"
                : wound.Treated ? $"Поранення, рану перев'язано (ще ≈{wound.DaysLeft * rate:0.#} дн.)"
                : $"Поранення (ще ≈{wound.DaysLeft:0.#} дн.); без травниці рана може загноїтись");
        }
        if (s.Lame) lines.Add("Кульгає після рани: ходить повільніше");
        if (s.Scar is { } scar) lines.Add($"Має шрам ({Chronicle.CauseName(w, scar)})");
        if (s.Grief > 0) lines.Add($"Сумує за померлими (ще ≈{s.Grief:0.#} дн.)");
        if (s.MemorialDay is { } day && w.Day - day < w.Defs.Threats.Memorial.Days) lines.Add("Провідав(ла) могили в день пам'яті: на душі легше");
        return string.Join("\n", lines);
    }
}
