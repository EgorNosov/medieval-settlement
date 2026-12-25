using Settlement.Core.Defs;
using Settlement.Simulation.Farming;

namespace Settlement.Simulation.World;

/// <summary>What sowing and reaping take out of the land, what rest gives back, and the seed fields need (stage С1).</summary>
public static class SoilRules
{
    /// <summary>Strength of the soil after a harvest; the same crop again and again wears it out faster.</summary>
    public static double AfterHarvest(SoilSettings soil, double strength, CropDef crop, string? lastCrop) =>
        Math.Max(Math.Min(soil.Floor, strength), strength - crop.Exhausts * (lastCrop is not null && lastCrop != crop.Id ? soil.OtherCropFactor : 1));

    /// <summary>Strength of the soil after so many days without a crop; a field left under fallow by the player recovers faster.</summary>
    public static double AfterRest(SoilSettings soil, double strength, double days, bool resting) =>
        Math.Min(1, strength + soil.RecoverPerDay * (resting ? soil.RestFactor : 1) * days);

    /// <summary>Units of seed a field needs, never more than one farmer carries; 0 = the crop needs none.</summary>
    public static int SeedFor(DefDatabase defs, CropDef crop, double areaM2) =>
        Math.Min(defs.Population.CarryCapacity, (int)Math.Ceiling(crop.SeedPer100M2 * areaM2 / 100 - 1e-9));

    /// <summary>Share of the full harvest when only a share of the seed was there.</summary>
    public static double YieldOfSeed(SoilSettings soil, double share) => soil.WildSowing + (1 - soil.WildSowing) * Math.Clamp(share, 0, 1);

    /// <summary>Units of a resource needed to sow the fields that wait for a crop (those being built count too): all of them, but no more than feed everybody.</summary>
    public static int SeedNeeded(GameWorld w, string resource)
    {
        var sum = 0;
        CropDef? sown = null;
        foreach (var b in w.Buildings)
        {
            var def = w.Defs.Building(b.DefId);
            if (!def.Field) continue;
            var field = w.GetState(b.Id)?.Field;
            if (field is { Resting: true } or { Stage: not FieldStage.Fallow }) continue;
            var crop = field is null ? w.Defs.Crops[0] : w.Defs.Crop(field.Crop);
            if (crop.Resource != resource) continue;
            sown = crop;
            sum += SeedFor(w.Defs, crop, field?.AreaM2 ?? def.Width * def.Depth);
        }
        if (sown is null || w.Defs.FoodWorth(resource) <= 0) return sum;
        var need = w.Defs.NeedSettings.FoodNeed;
        var use = w.Settlers.Sum(s => w.RaceNeedFactor(s.RaceId, need)) * w.Defs.Needs[w.Defs.NeedIndex(need)].DecayPerDay;
        return Math.Min(sum, Math.Max(FirstSeed(w, sown), SeedForAYear(w, sown, use)));
    }

    /// <summary>Seed for the fields that feed people using so much food a day for a year, on ordinary soil.</summary>
    public static int SeedForAYear(GameWorld w, CropDef crop, double usePerDay)
    {
        var field = w.Defs.Buildings.First(b => b.Field);
        var harvest = w.Defs.FoodWorth(crop.Resource) * w.YieldPer100M2(crop) * field.Width * field.Depth / 100 * w.Defs.NeedSettings.Outlook.HarvestShare;
        return harvest <= 0 ? 0 : (int)Math.Ceiling(usePerDay * w.Defs.Calendar.DaysPerYear / harvest) * SeedFor(w.Defs, crop, field.Width * field.Depth);
    }

    private static int FirstSeed(GameWorld w, CropDef crop)
    {
        var field = w.Defs.Buildings.First(b => b.Field);
        return w.Defs.Soil.FirstFields * SeedFor(w.Defs, crop, field.Width * field.Depth);
    }

    /// <summary>
    /// Units of a resource the workshops must leave for sowing; 0 when the player lets the seed be
    /// eaten. A farming settlement that has not reaped anything yet keeps seed for the fields that are
    /// still to come.
    /// </summary>
    public static int SeedKept(GameWorld w, string resource)
    {
        if (w.EatSeed) return 0;
        var crop = w.Defs.Crops.FirstOrDefault(c => c.Resource == resource && c.SeedPer100M2 > 0);
        if (crop is null) return 0;
        var firstYear = w.Stats.TotalProduced(resource) == 0 && w.Buildings.Any(b => w.Defs.Building(b.DefId).Farming is not null);
        return Math.Max(SeedNeeded(w, resource), firstYear ? FirstSeed(w, crop) : 0);
    }
}
