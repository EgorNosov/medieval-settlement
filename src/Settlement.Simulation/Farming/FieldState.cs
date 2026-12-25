using Settlement.Core.Events;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.Farming;

public enum FieldStage
{
    /// <summary>Waiting to be sown.</summary>
    Fallow,
    /// <summary>Sown and growing.</summary>
    Growing,
    /// <summary>Ready; farmers carry the harvest to storage in loads.</summary>
    Ripe,
}

/// <summary>Runtime state of a crop field.</summary>
public sealed class FieldState
{
    /// <summary>Crop sown next time (the player may change it).</summary>
    public string Crop { get; set; } = "";
    /// <summary>Crop actually growing (set when sown).</summary>
    public string? Growing { get; set; }
    public FieldStage Stage { get; set; }
    /// <summary>0..1 towards ripe.</summary>
    public double Growth { get; set; }
    /// <summary>0..1; frost, storms and winter lower it, and the yield with it.</summary>
    public double Health { get; set; } = 1;
    /// <summary>Units left to harvest once ripe.</summary>
    public int Remaining { get; set; }
    /// <summary>A farmer is working on it (sowing or reaping).</summary>
    public bool Claimed { get; set; }
    /// <summary>Average fertility of the soil under the field (0..1), fixed when it is built.</summary>
    public double Fertility { get; init; }
    public double AreaM2 { get; init; }

    /// <summary>Strength of the soil 0..1 (stage С1): harvests take from it, days without a crop give it back.</summary>
    public double Soil { get; set; } = 1;
    /// <summary>The crop reaped last; the next one of another kind tires the soil less.</summary>
    public string? LastCrop { get; set; }
    /// <summary>Share of the full harvest by the seed that was sown.</summary>
    public double Sown { get; set; } = 1;
    /// <summary>The player lets it lie fallow: it is not sown and recovers faster.</summary>
    public bool Resting { get; set; }

    /// <summary>Harvest if the crop ripened now: area × fertility × strength of the soil × seed × crop health.</summary>
    public int ExpectedYield(double yieldPer100M2) => (int)Math.Round(yieldPer100M2 * AreaM2 / 100 * Fertility * Soil * Sown * Health);

    /// <summary>Back to fallow (harvested or lost).</summary>
    public void Clear()
    {
        Stage = FieldStage.Fallow;
        Growing = null;
        Growth = 0;
        Health = 1;
        Sown = 1;
        Remaining = 0;
    }
}

public sealed record CropRipe(BuildingId Field, string Crop, int Amount) : IDomainEvent;
public sealed record CropLost(BuildingId Field, string Crop) : IDomainEvent;
