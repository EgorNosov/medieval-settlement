namespace Settlement.Simulation.Systems;

/// <summary>Gives homeless settlers a bed in the nearest finished house with room.</summary>
public sealed class HousingSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        foreach (var s in w.Settlers)
        {
            if (s.Home is not null) continue;
            var house = w.Buildings
                .Where(b => w.Defs.Building(b.DefId).Beds > 0 && w.IsComplete(b.Id)
                            && w.GetState(b.Id)!.Residents.Count < w.Defs.Building(b.DefId).Beds)
                .OrderBy(b => b.Position.DistanceTo(s.Position)).ThenBy(b => b.Id.Value)
                .FirstOrDefault();
            if (house is null) return; // no free beds anywhere
            s.Home = house.Id;
            w.GetState(house.Id)!.Residents.Add(s.Id);
        }
    }
}
