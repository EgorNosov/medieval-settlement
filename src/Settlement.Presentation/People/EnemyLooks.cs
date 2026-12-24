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
public sealed record EnemyLook(string? Race, IReadOnlyList<Appearance> Appearances, IReadOnlyList<Rgb> Colours, IReadOnlyList<SoldierGear> Gear)
{
    /// <summary>The leader each band has; null = the band has none.</summary>
    public ChiefLook? Chief { get; init; }
}

/// <summary>The leader of a band (looks only: it fights like the rest): own name, gear and colour, a bigger build.</summary>
public sealed record ChiefLook(string Name, SoldierGear Gear, Rgb Colour, double Size);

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
        if (kind.Chief is { } chief && IsChief(w, e))
        {
            var p = PersonLooks.For(look, race, kind.Appearances[0], w.Seed, Key(e.Id), chief.Gear, chief.Colour);
            return p with { HeightScale = chief.Size, WidthScale = chief.Size };
        }
        // One after another, so even a small band shows different weapons.
        var gear = kind.Gear[e.Id % kind.Gear.Count];
        return PersonLooks.For(look, race, kind.Appearances[e.Id / kind.Gear.Count % kind.Appearances.Count], w.Seed, Key(e.Id), gear, colour);
    }

    /// <summary>Enemies of threats.json that neither people.json nor beasts.json draws (there must be none).</summary>
    public static IReadOnlyList<string> Undrawn(DefDatabase defs, PeopleLook people, Beasts.BeastLooks beasts) =>
        [.. defs.Threats.Enemies.Select(e => e.Id).Where(id => people.Enemy(id) is null && beasts.Beast(id) is null)];

    /// <summary>The first of the band leads it (the band keeps the list of all who came, so it is the same after a death or loading).</summary>
    public static bool IsChief(GameWorld w, Enemy e) => w.Raids.FirstOrDefault(r => r.Id == e.Raid)?.Members is [var first, ..] && first == e.Id;

    /// <summary>What the player calls it: the kind's name, or the leader's own.</summary>
    public static string NameOf(PeopleLook look, GameWorld w, Enemy e) =>
        look.Enemy(e.DefId)?.Chief is { } chief && IsChief(w, e) ? chief.Name : w.Defs.Enemy(e.DefId).Name;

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
