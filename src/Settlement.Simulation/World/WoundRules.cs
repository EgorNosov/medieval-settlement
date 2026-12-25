using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>What wounds do to people (realism stage С2). Pure functions of the state.</summary>
public static class WoundRules
{
    /// <summary>Needs a healer: sick, or with a wound nobody has dressed.</summary>
    public static bool NeedsHealer(Settler s) => s.Disease is not null || s.Wound is { Treated: false };

    /// <summary>Lies in bed or should: does no work.</summary>
    public static bool IsBedridden(Settler s) => s.Wound is not null;

    /// <summary>Running for shelter nobody feels the wound: else the first bite would decide everything.</summary>
    public static double WalkSpeed(GameWorld w, Settler s) =>
        (s.Wound is not null && s.Activity != SettlerActivity.Hiding ? w.Defs.Threats.Wounds.WalkSpeed : 1) * (s.Lame ? w.Defs.Threats.Wounds.LameSpeed : 1);

    /// <summary>A soldier fights on with a wound, but worse.</summary>
    public static double Attack(GameWorld w, Settler s) => s.Wound is not null ? w.Defs.Threats.Wounds.Attack : 1;
}
