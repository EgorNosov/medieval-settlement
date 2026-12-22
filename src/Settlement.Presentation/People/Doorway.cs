using Settlement.Simulation.Buildings;

namespace Settlement.Presentation.People;

/// <summary>
/// Whether a person is drawn outside, going in or inside a building (stage R11a). Looks only: the
/// simulation keeps people at the entrance. Someone inside stays there through the short pauses
/// between two jobs (the plan is made anew every work cycle), so they and the lit windows do
/// not flicker; they come out when they walk off or have stood without indoor work for a while.
/// </summary>
/// <param name="Building">The building the person is in (or at whose door they are fading), null outdoors.</param>
/// <param name="Presence">0 = fully inside (hidden) .. 1 = outside.</param>
/// <param name="Idle">Game seconds without indoor work since the last frame that had some; negative = had some last frame.</param>
public readonly record struct Doorway(BuildingId? Building, double Presence, double Idle)
{
    /// <summary>Game seconds to fade in or out at a door.</summary>
    public const double Fade = 0.8;
    /// <summary>Game seconds without indoor work before a person standing still comes out.</summary>
    public const double Linger = 0.6;

    public static readonly Doorway Outside = new(null, 1, 0);

    /// <param name="indoors">The building the current task is done in, null for work outdoors.</param>
    /// <param name="dt">Game seconds since the last frame (0 on pause: nothing changes).</param>
    public Doorway Next(BuildingId? indoors, bool moving, double dt)
    {
        var building = moving ? null : indoors;
        var idle = -1.0;
        if (building is null && !moving && Building is not null)
        {
            // The first frame without indoor work never counts: at high speed it may span seconds
            // of which the pause was only a tick.
            idle = Idle < 0 ? 0 : Idle + dt;
            if (idle < Linger) building = Building;
        }
        var target = building is null ? 1.0 : 0.0;
        var presence = Presence < target ? Math.Min(target, Presence + dt / Fade) : Math.Max(target, Presence - dt / Fade);
        return new Doorway(building, presence, building is null ? 0 : idle);
    }
}
