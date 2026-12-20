using Settlement.Core.Geometry;
using Settlement.Core.Randomness;
using Settlement.Presentation.Flora;
using Settlement.Presentation.Noise;

namespace Settlement.Presentation.Buildings;

/// <summary>A building as the decor planner sees it.</summary>
public sealed record DecorSite(ulong Id, string DefId, OrientedRect Footprint, int Level, BuildingCondition Condition, bool Finished);

/// <summary>
/// Places the decorations of building yards: what a building's work leaves around it (firewood by a
/// house, logs and stumps by the woodcutter, an anvil by the smithy), by the rules of
/// data/visuals/buildings.json "decor", and shared objects between neighbours by the "neighbours"
/// rules (a cart of logs between the woodcutter and the woodshed). Deterministic: the same
/// buildings, seed and free ground give the same yards. Props never stand in a footprint, on a
/// road, on water or on each other.
/// </summary>
public static class DecorPlanner
{
    /// <summary>Gap between a wall and the nearest prop edge, metres.</summary>
    public const double WallGap = 0.35;
    /// <summary>Half-width of the path kept free in front of a door, metres.</summary>
    public const double DoorPath = 1.0;

    /// <param name="sites">All buildings (order does not matter: they are taken by id).</param>
    /// <param name="catalog">Looks and rules.</param>
    /// <param name="obstacles">Every footprint and road (props keep clear of them).</param>
    /// <param name="ground">Whether a point is dry open ground a prop may stand on.</param>
    public static List<FloraInstance> Plan(IEnumerable<DecorSite> sites, VisualCatalog catalog, FloraObstacles obstacles,
        Func<Vec2, bool> ground, ulong seed)
    {
        var flora = catalog.Flora;
        var placed = new List<FloraInstance>();
        var radii = new List<double>();
        var ordered = sites.OrderBy(s => s.Id).ToList();

        bool Free(Vec2 p, double r)
        {
            if (!ground(p) || obstacles.IsBlocked(p, r * 0.8)) return false;
            for (var i = 0; i < placed.Count; i++)
                if (placed[i].Position.DistanceTo(p) < (radii[i] + r) * 0.85) return false;
            return true;
        }

        void Put(int prop, Vec2 p, double yaw, ulong bits, double r)
        {
            var sp = flora.Species[prop];
            placed.Add(new FloraInstance((float)p.X, (float)p.Y, (ushort)prop, (byte)sp.VariantFacing(yaw), false, 1f, 0f, (uint)bits));
            radii.Add(r);
        }

        foreach (var site in ordered)
        {
            if (!site.Finished) continue;
            var look = catalog.Building(site.DefId);
            var rng = new DeterministicRng(LatticeHash.Hash((long)site.Id, site.Level, seed ^ 0xDEC0DEC0UL));
            var fp = site.Footprint;
            var hw = fp.Width / 2;
            var hd = fp.Depth / 2;
            var doorX = DoorOffset(look.VariantFor(site.Level, VariantPick(site.Id, seed))) * fp.Width;
            var rules = site.Condition == BuildingCondition.Ruin && flora.Find("rubble") is { } rubble
                ? [new DecorRule(rubble.Index, DecorPlace.Around, 2, 3)]
                : look.Decor;
            foreach (var rule in rules)
            {
                var count = rng.NextInt(rule.MinCount, rule.MaxCount + 1);
                var sp = flora.Species[rule.Prop];
                var r = sp.Width.Max / 2 * 0.85;
                for (var n = 0; n < count; n++)
                for (var attempt = 0; attempt < 14; attempt++)
                {
                    var place = rule.Place == DecorPlace.Around ? (DecorPlace)rng.NextInt(0, 3) : rule.Place;
                    var away = WallGap + r + rng.NextDouble() * 0.6;
                    Vec2 local;
                    double yaw;
                    switch (place)
                    {
                        case DecorPlace.Front:
                            local = new Vec2(rng.NextDouble() * 2 * hw - hw, hd + away);
                            if (Math.Abs(local.X - doorX) < DoorPath + r) continue; // keep the door path clear
                            yaw = fp.Rotation;
                            break;
                        case DecorPlace.Back:
                            local = new Vec2(rng.NextDouble() * 2 * hw - hw, -hd - away);
                            yaw = fp.Rotation;
                            break;
                        default:
                            var side = rng.NextDouble() < 0.5 ? -1 : 1;
                            local = new Vec2(side * (hw + away), rng.NextDouble() * 2 * hd - hd);
                            yaw = fp.Rotation + Math.PI / 2;
                            break;
                    }
                    var p = fp.ToWorld(local);
                    if (!Free(p, r)) continue;
                    Put(rule.Prop, p, yaw, rng.NextULong(), r);
                    break;
                }
            }
        }

        // Shared objects between neighbours: one per pair, on free ground near the middle.
        foreach (var rule in catalog.Neighbours)
        {
            var sp = flora.Species[rule.Prop];
            var r = sp.Width.Max / 2 * 0.85;
            var used = new HashSet<ulong>();
            foreach (var a in ordered.Where(s => s.Finished && s.DefId == rule.A))
            {
                var b = ordered.Where(s => s.Finished && s.DefId == rule.B && s.Id != a.Id && !used.Contains(s.Id)
                                           && s.Footprint.Center.DistanceTo(a.Footprint.Center) <= rule.Within)
                    .OrderBy(s => s.Footprint.Center.DistanceTo(a.Footprint.Center)).ThenBy(s => s.Id).FirstOrDefault();
                if (b is null) continue;
                var mid = (a.Footprint.Center + b.Footprint.Center) * 0.5;
                var dir = b.Footprint.Center - a.Footprint.Center;
                var yaw = Math.Atan2(dir.Y, dir.X);
                var rng = new DeterministicRng(LatticeHash.Hash((long)a.Id, (long)b.Id, seed ^ 0xB0D1E5UL));
                // Spiral out from the middle until a free spot turns up.
                for (var k = 0; k < 40; k++)
                {
                    var ring = 0.6 * Math.Sqrt(k);
                    var angle = k * 2.399963;
                    var p = mid + new Vec2(Math.Cos(angle), Math.Sin(angle)) * ring;
                    if (!Free(p, r)) continue;
                    Put(rule.Prop, p, yaw, rng.NextULong(), r);
                    used.Add(b.Id);
                    break;
                }
            }
        }
        return placed;
    }

    /// <summary>Which variant a building shows: a stable hash of its id and the map seed.</summary>
    public static ulong VariantPick(ulong buildingId, ulong seed) => LatticeHash.Hash((long)buildingId, 17, seed ^ 0xA2C417EC7UL);

    /// <summary>Local X of the door (share of the footprint width), 0 when no part has one.</summary>
    private static double DoorOffset(ArchitectureVariant v) => v.Parts.FirstOrDefault(p => p.Door)?.X ?? 0;
}
