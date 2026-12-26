using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>Old age (realism stage С3): slower steps, lighter work, better lessons, and an end that gives warning. Pure functions of the state; <see cref="Systems.AgeSystem"/> acts on them.</summary>
public static class AgeRules
{
    /// <summary>What somebody who died in old age died of.</summary>
    public const string Cause = "old_age";

    public static OldAgeSettings Settings(GameWorld w) => w.Defs.Population.OldAge;

    private static double Years(GameWorld w, Settler s) => (w.Day - s.Born) / w.Defs.Population.Life.DaysPerYear;

    public static bool IsOld(GameWorld w, Settler s) => Settings(w).Enabled && w.AgeOf(s) >= Settings(w).From;

    /// <summary>Lies down and will not get up again.</summary>
    public static bool IsFading(Settler s) => s.FadesUntil is not null;

    /// <summary>0 when old age begins, 1 when it weighs as heavily as it ever will.</summary>
    public static double Burden(GameWorld w, Settler s) =>
        IsOld(w, s) ? Math.Clamp((Years(w, s) - Settings(w).From) / (Settings(w).Full - Settings(w).From), 0, 1) : 0;

    public static double WalkSpeed(GameWorld w, Settler s) => 1 - (1 - Settings(w).WalkSpeed) * Burden(w, s);

    /// <summary>Work that asks for skilled hands more than for strength; building is heavy.</summary>
    public static bool IsLight(GameWorld w, BuildingId? at) => SkillRules.Of(w, at) is { Light: true };

    /// <summary>Work speed at a workplace (null = a building site).</summary>
    public static double WorkSpeed(GameWorld w, Settler s, BuildingId? at) =>
        1 - (1 - (IsLight(w, at) ? Settings(w).LightWork : Settings(w).HeavyWork)) * Burden(w, s);

    /// <summary>For the choice among equally skilled: light work goes to the old first, heavy work last.</summary>
    public static int Preference(GameWorld w, Settler s, BuildingId at) => IsOld(w, s) == IsLight(w, at) ? 0 : 1;

    /// <summary>How much more a pupil learns from this master.</summary>
    public static double Teaching(GameWorld w, Settler master) => IsOld(w, master) ? Settings(w).Teaching : 1;

    /// <summary>The age (years, with the fraction) at which this one's strength ends: always the same for the same person, most often in the middle of the range.</summary>
    public static double Lifespan(GameWorld w, Settler s)
    {
        var range = Settings(w).Lifespan;
        double Roll(ulong salt) => BirthRoll.Unit(w.Seed, s.Id.Value, salt);
        return range[0] + (range[1] - range[0]) * (Roll(0x01D_A6E_0001UL) + Roll(0x01D_A6E_0002UL)) / 2;
    }

    /// <summary>Its years are over.</summary>
    public static bool HasLived(GameWorld w, Settler s) => Settings(w).Enabled && Years(w, s) >= Lifespan(w, s);
}
