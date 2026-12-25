using Settlement.Simulation.Farming;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Grows sown fields by season and weather, and damages crops (frost, storms, winter). A crop whose
/// health reaches zero is lost, ripe or not — so a harvest left in the field rots in winter.
/// The soil of a field without a crop regains its strength (stage С1).
/// Sowing and reaping are done by farmers (<see cref="SettlerSystem"/>).
/// </summary>
public sealed class FarmingSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var days = c.Dt * Interval / w.Defs.Calendar.SecondsPerDay;
        var growth = w.CropGrowthFactor * days;
        var damage = w.CropDamagePerDay * days;

        foreach (var b in w.Buildings)
        {
            if (w.GetState(b.Id)?.Field is not { } field) continue;
            if (field.Stage == FieldStage.Fallow)
            {
                field.Soil = SoilRules.AfterRest(w.Defs.Soil, field.Soil, days, field.Resting);
                continue;
            }
            var crop = w.Defs.Crop(field.Growing!);

            if (damage > 0)
            {
                field.Health = Math.Max(0, field.Health - damage);
                if (field.Health <= 1e-9)
                {
                    field.Clear();
                    c.Events.Publish(new CropLost(b.Id, crop.Id));
                    continue;
                }
            }

            if (field.Stage != FieldStage.Growing) continue;
            field.Growth = Math.Min(1, field.Growth + growth / crop.GrowDays);
            if (field.Growth < 1) continue;

            field.Stage = FieldStage.Ripe;
            field.Remaining = field.ExpectedYield(w.YieldPer100M2(crop));
            if (field.Remaining <= 0) { field.Clear(); continue; }
            c.Events.Publish(new CropRipe(b.Id, crop.Id, field.Remaining));
        }
    }
}
