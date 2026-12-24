using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;

namespace Settlement.Simulation.World;

/// <summary>
/// The map of the wider world (factions stage Ф1): the player's settlement in the middle, factions' towns
/// around it, distances in leagues and days of travel. Places come from the seed and the game data alone, and
/// from all factions of the data: leaving one out of a game does not move the others.
/// </summary>
public static class WorldMapRules
{
    private const int Tries = 60;

    /// <summary>Where the player's settlement lies.</summary>
    public static Vec2 PlayerPlace(DefDatabase defs) => new(defs.Diplomacy.World.Width / 2, defs.Diplomacy.World.Height / 2);

    /// <summary>Every faction's towns, the capital first: each capital in its own sector around the player, its towns near it.</summary>
    public static Dictionary<string, List<Town>> Settle(DefDatabase defs, ulong seed)
    {
        var s = defs.Diplomacy.World;
        var rng = new DeterministicRng(seed ^ 0x3C6EF372FE94F82BUL);
        var centre = PlayerPlace(defs);
        var taken = new List<Vec2>();
        bool Inside(Vec2 p) => p.X >= s.Margin && p.Y >= s.Margin && p.X <= s.Width - s.Margin && p.Y <= s.Height - s.Margin;
        double Room(Vec2 p) => taken.Count == 0 ? double.MaxValue : taken.Min(t => t.DistanceTo(p));

        // Sectors are dealt out by the seed, so neighbours differ from game to game.
        var order = defs.Factions.Select(f => f.Id).ToList();
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = rng.NextInt(0, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var sector = Math.Tau / Math.Max(1, order.Count);
        var start = rng.NextDouble() * Math.Tau;
        var capitals = new Dictionary<string, Vec2>();
        for (var i = 0; i < order.Count; i++)
        {
            var angle = start + sector * (i + (rng.NextDouble() - 0.5) * 0.5);
            var away = s.CapitalNear + rng.NextDouble() * (s.CapitalFar - s.CapitalNear);
            var at = centre + new Vec2(Math.Cos(angle) * (s.Width / 2 - s.Margin), Math.Sin(angle) * (s.Height / 2 - s.Margin)) * away;
            capitals[order[i]] = at;
            taken.Add(at);
        }

        var towns = new Dictionary<string, List<Town>>();
        foreach (var def in defs.Factions)
        {
            var capital = capitals[def.Id];
            var list = new List<Town>
            {
                new() { Name = def.Settlement, Capital = true, Position = capital, Population = def.Population * (def.Towns.Count == 0 ? 1 : s.CapitalShare) },
            };
            foreach (var name in def.Towns)
            {
                (Vec2 At, double Room)? best = null;
                for (var i = 0; i < Tries; i++)
                {
                    var angle = rng.NextDouble() * Math.Tau;
                    var at = capital + new Vec2(Math.Cos(angle), Math.Sin(angle)) * (s.TownSpacing + rng.NextDouble() * (s.TownRadius - s.TownSpacing));
                    if (!Inside(at) || at.DistanceTo(centre) < s.PlayerSpacing) continue;
                    var room = Room(at);
                    if (best is null || room > best.Value.Room) best = (at, room);
                    if (room >= s.TownSpacing) break;
                }
                var place = best?.At ?? capital;
                taken.Add(place);
                list.Add(new Town { Name = name, Position = place, Population = def.Population * (1 - s.CapitalShare) / def.Towns.Count });
            }
            towns[def.Id] = list;
        }
        return towns;
    }

    /// <summary>
    /// Turns a new faction's towns round the player's settlement to where the map is emptiest: it joins a
    /// saved game whose towns were placed before the faction existed. Stays where it is when that is as good.
    /// </summary>
    internal static void MakeRoom(DefDatabase defs, Faction f, IReadOnlyList<Vec2> taken)
    {
        if (taken.Count == 0) return;
        var s = defs.Diplomacy.World;
        var centre = PlayerPlace(defs);
        var (rx, ry) = (s.Width / 2 - s.Margin, s.Height / 2 - s.Margin);
        List<Vec2> Turned(double angle) => [.. f.Towns.Select(t =>
        {
            var (x, y) = ((t.Position.X - centre.X) / rx, (t.Position.Y - centre.Y) / ry);
            var (sin, cos) = Math.SinCos(angle);
            return new Vec2(Math.Clamp(centre.X + (x * cos - y * sin) * rx, s.Margin, s.Width - s.Margin), Math.Clamp(centre.Y + (x * sin + y * cos) * ry, s.Margin, s.Height - s.Margin));
        })];
        double Room(List<Vec2> places) => places.Min(p => taken.Min(t => t.DistanceTo(p)));
        const int steps = 36;
        var best = Enumerable.Range(0, steps).Select(i => Turned(i * Math.Tau / steps)).MaxBy(Room)!;
        for (var i = 0; i < f.Towns.Count; i++) f.Towns[i].Position = best[i];
    }

    /// <summary>Whole days on the road between two places, at least one.</summary>
    public static int Days(GameWorld w, Vec2 from, Vec2 to) =>
        Math.Max(1, (int)Math.Ceiling(from.DistanceTo(to) / w.Defs.Diplomacy.World.LeaguesPerDay));

    /// <summary>Days from a town to the player's settlement.</summary>
    public static int DaysToPlayer(GameWorld w, Town t) => Days(w, t.Position, PlayerPlace(w.Defs));

    /// <summary>The faction's town nearest to a place (ties: the earlier in its list).</summary>
    public static Town NearestTown(Faction f, Vec2 to) => f.Towns.OrderBy(t => t.Position.DistanceTo(to)).First();

    public static Town NearestToPlayer(GameWorld w, Faction f) => NearestTown(f, PlayerPlace(w.Defs));

    /// <summary>Whether the straight road between two places runs by the player's settlement: whoever walks it crosses the local map.</summary>
    public static bool PassesPlayer(GameWorld w, Vec2 from, Vec2 to)
    {
        var p = PlayerPlace(w.Defs);
        var way = to - from;
        var length = way.X * way.X + way.Y * way.Y;
        if (length <= 0) return false;
        var at = ((p.X - from.X) * way.X + (p.Y - from.Y) * way.Y) / length;
        return at is > 0 and < 1 && (from + way * at).DistanceTo(p) <= w.Defs.Diplomacy.World.PassDistance;
    }
}
