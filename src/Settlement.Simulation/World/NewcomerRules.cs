using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Population;

namespace Settlement.Simulation.World;

/// <summary>Who comes to live here: single people, or now and then a married couple with children (realism stage С3).</summary>
public static class NewcomerRules
{
    /// <summary>Free beds that are not kept for the children of those who live here.</summary>
    public static int Room(GameWorld w) => FamilyRules.FreeBeds(w) - FamilyRules.BedsKept(w);

    /// <summary>How many people the family that would like to come now has; 0 = no family this time.</summary>
    internal static int FamilySize(GameWorld w, DeterministicRng rng)
    {
        var rules = w.Defs.NeedSettings.Immigration;
        var (comes, children) = (rng.NextDouble() < rules.FamilyChance, rng.NextInt(rules.FamilyChildren[0], rules.FamilyChildren[1] + 1));
        return comes && FamilyRules.Settings(w).Enabled ? 2 + children : 0;
    }

    /// <summary>A married couple of one race with children none of whom is older than the couple's marriage allows.</summary>
    internal static List<Settler> AddFamily(GameWorld w, Vec2 at, int size, DeterministicRng rng)
    {
        var rules = w.Defs.NeedSettings.Immigration;
        var race = DiplomacyRules.MigrantRace(w);
        var father = w.AddSettler(race, at, Sex.Male, rules.FamilyAge);
        var mother = w.AddSettler(race, at, Sex.Female, rules.FamilyAge);
        (father.Spouse, mother.Spouse) = (mother.Id.Value, father.Id.Value);
        var family = new List<Settler> { father, mother };
        var oldest = Math.Max(0, Math.Min(w.AgeOf(father), w.AgeOf(mother)) - w.Defs.Population.Family.BearingAge[0]);
        var life = w.Defs.Population.Life;
        while (family.Count < size)
        {
            var age = Math.Min(rng.NextDouble() * oldest, life.AdultAge - 1);
            var child = w.AddSettler(race, at, born: w.Day - age * life.DaysPerYear);
            (child.Mother, child.Father, child.Nursed) = (mother.Id.Value, father.Id.Value, w.AgeOf(child) < life.NursedAge);
            family.Add(child);
        }
        return family;
    }
}
