using Settlement.Core.Defs;
using Settlement.Presentation.Colour;
using Settlement.Simulation.Military;
using Settlement.Simulation.World;

namespace Settlement.Presentation.People;

/// <summary>
/// How a kind of enemy that is a person looks (people.json "enemies"): the sets of gear its members
/// go about in, and the colours of their clothes. <see cref="Race"/> null = the race and the colour
/// are those of the faction that sent the band.
/// </summary>
public sealed record EnemyLook(string? Race, IReadOnlyList<Appearance> Appearances, IReadOnlyList<Rgb> Colours, IReadOnlyList<SoldierGear> Gear);

/// <summary>
/// Enemies drawn as people: the look from the seed and the enemy's id, the pose from what the
/// simulation says it does. Reads the state only; nothing here decides a fight.
/// </summary>
public static class EnemyLooks
{
    /// <summary>Keys of enemies live apart from settler ids and party members.</summary>
    public static long Key(int enemyId) => (1L << 41) + enemyId;

    /// <summary>The person an enemy is drawn as; null for beasts and monsters.</summary>
    public static PersonLook? For(PeopleLook look, GameWorld w, Enemy e)
    {
        if (look.Enemy(e.DefId) is not { } kind) return null;
        var sent = w.Raids.FirstOrDefault(r => r.Id == e.Raid)?.Faction is { } id ? w.Defs.Factions.FirstOrDefault(f => f.Id == id) : null;
        var race = kind.Race ?? sent?.Race ?? look.Races[0].Id;
        var colour = kind.Race is null && sent is not null ? Rgb.Parse(sent.Color) : kind.Colours[e.Id % kind.Colours.Count];
        // One after another, so even a small band shows different weapons.
        var gear = kind.Gear[e.Id % kind.Gear.Count];
        return PersonLooks.For(look, race, kind.Appearances[e.Id / kind.Gear.Count % kind.Appearances.Count], w.Seed, Key(e.Id), gear, colour);
    }

    /// <summary>What the enemy is seen doing: carrying its loot off, fighting, filling a sack, walking or standing.</summary>
    public static PersonAction Action(PeopleLook look, Enemy e)
    {
        var moving = IsMoving(e);
        if (e.LootResource is { } loot && e.LootAmount > 0)
            return new(look.AnimationIndex(moving ? "carry" : "hold"), null, look.Prop(look.CargoProp(loot)), false);
        return new(look.AnimationIndex(moving ? "walk" : e.Stealing > 0 ? "handle" : IsFighting(e) ? "fight" : "idle"), null, null, false);
    }

    public static bool IsMoving(Enemy e) => e.Position.DistanceTo(e.PreviousPosition) > 1e-6;
    public static bool IsFighting(Enemy e) => !IsMoving(e) && e.Stealing <= 0 && (e.TargetSettler is not null || e.TargetBuilding is not null);

    /// <summary>
    /// Frame of a blow (ready, strike, recover): the strike is shown at the very moment the
    /// simulation deals the damage, which is when it sets the pause until the next one.
    /// </summary>
    public static int StrikeFrame(int frames, double cooldownLeft, double cooldown)
    {
        if (frames < 2 || cooldown <= 0 || cooldownLeft <= 0) return 0;
        var since = 1 - Math.Clamp(cooldownLeft / cooldown, 0, 1);
        return since < 0.3 ? 1 : since < 0.55 && frames > 2 ? 2 : 0;
    }
}
