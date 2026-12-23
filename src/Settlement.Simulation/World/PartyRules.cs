using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;

namespace Settlement.Simulation.World;

/// <summary>
/// Factions' parties on the map (stage 8), shared by the diplomacy and party systems and the commands.
/// A party's fighters are the war enemy of diplomacy.json with the race traits of its faction.
/// </summary>
public static class PartyRules
{
    /// <summary>The faction's race, if the race is in the game data.</summary>
    public static RaceDef? RaceOf(GameWorld w, string faction) =>
        w.Defs.Factions.FirstOrDefault(f => f.Id == faction) is { } def && w.Defs.Races.FirstOrDefault(r => r.Id == def.Race) is { } race ? race : null;

    public static EnemyDef Unit(GameWorld w) => w.Defs.Enemy(w.Defs.Diplomacy.WarEnemy);
    public static double MaxHp(GameWorld w, string faction) => Unit(w).Hp * (RaceOf(w, faction)?.HpMultiplier ?? 1);
    public static double Attack(GameWorld w, string faction) => Unit(w).Attack * (RaceOf(w, faction)?.AttackMultiplier ?? 1);
    public static double Speed(GameWorld w, string faction) =>
        w.Defs.Population.WalkSpeed * Unit(w).Speed * (RaceOf(w, faction)?.SpeedMultiplier ?? 1) * w.WalkSpeedFactor;

    /// <summary>
    /// Where the faction's people set out from and come back to: its camp when the settlement can be
    /// reached from there, else its map-edge home.
    /// </summary>
    public static Vec2 Camp(GameWorld w, Faction f)
    {
        if (!w.Outposts.TryGetValue(f.Id, out var camp)) return f.Home;
        var region = w.Nav.RegionOf(w.Map.StartPosition);
        var at = camp.Center;
        return w.Map.InWorldBounds(at) && w.Nav.IsGround(at) && (region < 0 || w.Nav.RegionOf(at) == region) ? at : f.Home;
    }

    /// <summary>Sends a party of <paramref name="count"/> people out of the faction's camp.</summary>
    public static Party Spawn(GameWorld w, Faction f, PartyKind kind, int count, string? target = null)
    {
        var home = Camp(w, f);
        var hp = MaxHp(w, f.Id);
        var party = new Party
        {
            Id = w.Diplomacy.NextPartyId++,
            Faction = f.Id,
            Kind = kind,
            Target = target,
            Position = home,
            PreviousPosition = home,
            Home = home,
            InitialCount = count,
            StartDay = w.Day,
        };
        for (var i = 0; i < count; i++) party.Members.Add(new PartyMember { Hp = hp });
        w.Diplomacy.Parties.Add(party);
        return party;
    }

    /// <summary>
    /// Turns a party into a raid of enemies where it stands (its faction is at war with the player): they
    /// keep their wounds; envoys only run home.
    /// </summary>
    public static Raid ToRaid(GameWorld w, Party p, double seconds)
    {
        w.Diplomacy.Parties.Remove(p);
        var raid = w.StartRaid(LogEntry.War + p.Faction, w.Defs.Diplomacy.WarEnemy, p.Position, p.Members.Count, seconds, p.Faction);
        raid.Exit = p.Home;
        for (var i = 0; i < raid.Members.Count; i++)
            if (w.GetEnemy(raid.Members[i]) is { } e) e.Hp = p.Members[i].Hp;
        if (p.Kind == PartyKind.Envoy)
        {
            raid.Phase = RaidPhase.Leaving;
            foreach (var id in raid.Members) if (w.GetEnemy(id) is { } e) e.Leaving = true;
        }
        return raid;
    }

    /// <summary>The party nearest to the point within the radius.</summary>
    public static Party? FindAt(GameWorld w, Vec2 point, double radius = 3) =>
        w.Diplomacy.Parties
            .Where(p => p.Position.DistanceTo(point) <= radius)
            .OrderBy(p => p.Position.DistanceTo(point)).ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>Whether the two factions are at war with each other.</summary>
    public static bool AtWar(GameWorld w, string a, string b) => w.Diplomacy.Get(a)?.AtWarWith == b;
}
