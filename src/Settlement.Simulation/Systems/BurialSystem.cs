using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// The dead and the mourners (realism stage С2): grief passes with the days; a body nobody buries
/// is gone after a while. Carrying and digging are done by the settlers (<see cref="SettlerSystem"/>).
/// </summary>
public sealed class BurialSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var perDay = w.Defs.Calendar.SecondsPerDay;
        var days = c.Dt * Interval / perDay;
        foreach (var s in w.Settlers)
        {
            if (s.Grief <= 0) continue;
            s.Grief = Math.Max(0, s.Grief - days);
            if (s.Grief <= 0) s.GriefFor = null;
        }
        if (w.BodyCount == 0) return;
        var now = c.Tick * c.Dt / perDay;
        foreach (var body in w.Bodies.Where(b => b.Bearer is null && now - b.DiedAt >= w.Defs.Threats.Burial.LieDays).ToList())
        {
            w.RemoveBody(body.Id);
            c.Events.Publish(new BodyDecayed(body.Id, body.Name, body.Position));
        }
    }
}
