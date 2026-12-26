using Settlement.Core.Defs;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>What neighbours call somebody besides the name: after a wound, a way of life or a temper (after С3, П4). Told only, no rule reads it.</summary>
public static class NicknameRules
{
    /// <summary>Whether somebody could be called so; the ids are those of population.json.</summary>
    public static bool Fits(GameWorld w, Settler s, NicknameDef def) => def.Id switch
    {
        "lame" => s.Lame,
        "scar" => s.Scar is not null,
        "traveller" => s.Journeys >= def.From,
        "herbs" => s.Herbalist,
        "grey" => w.AgeOf(s) >= def.From,
        "lone" => w.AgeOf(s) >= def.From && s is { Spouse: null, Betrothed: null } && !FamilyRules.ChildrenOf(w, s).Any(),
        "cheerful" => s.Temper >= def.From,
        "gloomy" => s.Temper <= def.From,
        _ => false,
    };

    public static readonly IReadOnlyList<string> Known = ["lame", "scar", "traveller", "herbs", "grey", "lone", "cheerful", "gloomy"];

    public static NicknameDef? Of(GameWorld w, Settler s) => s.Nickname is { } n ? w.Defs.Population.Nicknames.FirstOrDefault(d => d.Id == n.Id) : null;

    /// <summary>«Кривий», «Крива»; null without one.</summary>
    public static string? Text(GameWorld w, Settler s) => Of(w, s) is { Names.Count: > 0 and var n } def ? def.Names[s.Nickname!.Name % n][s.Sex == Sex.Male ? 0 : 1] : null;

    /// <summary>The first of the names that nobody alive bears; null once all are taken.</summary>
    public static Nickname? Free(GameWorld w, NicknameDef def)
    {
        var taken = w.Settlers.Concat(w.Away).Select(s => s.Nickname).OfType<Nickname>().Where(n => n.Id == def.Id).Select(n => n.Name).ToList();
        for (var i = 0; i < def.Names.Count; i++)
            if (!taken.Contains(i)) return new Nickname(def.Id, i);
        return null;
    }
}
