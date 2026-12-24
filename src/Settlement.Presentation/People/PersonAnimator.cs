using Settlement.Core.Geometry;
using Settlement.Simulation.Population;

namespace Settlement.Presentation.People;

/// <summary>What the simulation says a person is doing, reduced to what the drawing needs.</summary>
public readonly record struct PersonState(
    StepKind? Step, SettlerActivity Activity, bool Moving, string? Building, string? Category, string? Resource, string? Cargo);

/// <summary>The animation to play, with the tool in hand and the load carried; <see cref="Inside"/> = the person goes in (fades out).</summary>
public readonly record struct PersonAction(int Anim, PropLook? Tool, PropLook? Cargo, bool Inside)
{
    /// <summary>Where in an opened room the person belongs (stage R11d).</summary>
    public RoomTask Room { get; init; }
    /// <summary>The animation when that place is a seat.</summary>
    public int Seated { get; init; }
}

/// <summary>
/// Turns a person's state into an animation, a frame and a facing. Only reads the state: the
/// pose follows the task, it never decides it. Walking frames follow the distance walked (no
/// sliding feet, frozen on pause), the rest the game time.
/// </summary>
public static class PersonAnimator
{
    public static PersonAction Choose(PeopleLook look, PersonState s)
    {
        foreach (var rule in look.Work)
        {
            if (rule.Step is { } step && step != s.Step) continue;
            if (rule.Activity is { } act && act != s.Activity) continue;
            if (rule.Moving is { } moving && moving != s.Moving) continue;
            if (rule.Building is not null && rule.Building != s.Building) continue;
            if (rule.Category is not null && rule.Category != s.Category) continue;
            if (rule.Resource is not null && rule.Resource != s.Resource) continue;
            var anim = look.AnimationIndex(rule.Anim);
            var holds = look.Animation(look.Races[0], rule.Anim).HoldsCargo;
            var cargo = look.Prop(rule.Cargo) ?? (holds && s.Cargo is not null ? look.Prop(look.CargoProp(s.Cargo)) : null);
            return new PersonAction(anim, look.Prop(rule.Tool), cargo, rule.Inside) { Room = rule.Room, Seated = look.AnimationIndex(rule.Seated) };
        }
        if (s.Cargo is not null)
        {
            var name = s.Moving || look.AnimationIndex("hold") < 0 ? "carry" : "hold";
            return new PersonAction(look.AnimationIndex(name), null, look.Prop(look.CargoProp(s.Cargo)), false);
        }
        return new PersonAction(look.AnimationIndex(s.Moving ? "walk" : "idle"), null, null, false);
    }

    /// <param name="distance">Metres walked so far (any running total).</param>
    /// <param name="time">Game seconds (stops on pause).</param>
    /// <param name="phase">0..1 per person, so neighbours do not move in step.</param>
    public static int Frame(AnimationLook anim, bool moving, double distance, double time, double phase) =>
        Frame(anim.FrameCount, anim.Stride, anim.Fps, moving, distance, time, phase);

    /// <summary>The same for any animation of <paramref name="n"/> frames (beasts have their own).</summary>
    public static int Frame(int n, double stride, double fps, bool moving, double distance, double time, double phase)
    {
        if (n <= 1) return 0;
        double cycles;
        if (moving && stride > 0) cycles = distance / stride;
        else if (fps > 0) cycles = time * fps / n;
        else return 0;
        var f = (int)Math.Floor((cycles + phase) * n) % n;
        return f < 0 ? f + n : f;
    }

    /// <summary>Iso facing of a world direction; keeps <paramref name="current"/> for a direction too short to tell.</summary>
    public static Facing FacingOf(Vec2 direction, Facing current)
    {
        if (direction.Length < 1e-4) return current;
        var quarter = (int)Math.Round(Math.Atan2(direction.Y, direction.X) / (Math.PI / 2));
        return (Facing)(((quarter % 4) + 4) % 4);
    }
}

/// <summary>
/// Spreads people who stand still (workers at a door, a village idle at the store) so they do not
/// stand inside each other. Visual only: offsets of at most <c>maxOffset</c> metres, never onto
/// ground <c>passable</c> rejects. Walkers are not moved.
/// <para>
/// Deterministic and without memory: the result is a function of the people standing (their
/// stable keys, spots and sizes) and the ground, not of the order they arrived in, the order of
/// the list or any earlier call, so a loaded game puts everybody back in the same places.
/// People are placed by key; each tries its own spot, then the rings round it nearest first,
/// starting each ring at a place hashed from its key. Because the starting places differ, people
/// rarely compete for the same place, and someone leaving or joining moves only the few whose
/// places collided with theirs, not the whole crowd.
/// </para>
/// </summary>
public sealed class CrowdLayout
{
    public readonly record struct Person(long Key, Vec2 Position, double Radius, bool Still);

    private const double MinSpacing = 0.45;
    private const double Cell = 1.0;

    private readonly double _maxOffset;
    private readonly Dictionary<(int, int), List<(Vec2 At, double Radius)>> _grid = new();
    private readonly List<List<(Vec2 At, double Radius)>> _spareLists = new();
    private readonly Dictionary<double, Vec2[][]> _rings = new();
    private readonly List<int> _still = new();
    private readonly HashSet<Vec2> _taken = new();
    private readonly Dictionary<(long Key, int Ring), int[]> _orders = new();
    private readonly List<Person> _lastStill = new();
    private readonly List<Vec2> _lastOffsets = new();
    private long _lastGround = long.MinValue;

    public CrowdLayout(double maxOffset = 4) => _maxOffset = maxOffset;

    /// <summary>
    /// Offsets (metres) for <paramref name="people"/>, in their order. <paramref name="groundVersion"/>
    /// must change whenever <paramref name="passable"/> may answer differently (the nav grid's
    /// version): while it and the people standing are the same as last call, the last places are
    /// reused instead of worked out again (they would come out the same).
    /// </summary>
    public Vec2[] Spread(IReadOnlyList<Person> people, Func<Vec2, bool> passable, long groundVersion = 0)
    {
        var offsets = new Vec2[people.Count];
        _still.Clear();
        for (var i = 0; i < people.Count; i++)
            if (people[i].Still) _still.Add(i);
        // By key (then spot, for equal keys), so the input order does not matter.
        _still.Sort((a, b) =>
        {
            var c = people[a].Key.CompareTo(people[b].Key);
            if (c == 0) c = people[a].Position.X.CompareTo(people[b].Position.X);
            if (c == 0) c = people[a].Position.Y.CompareTo(people[b].Position.Y);
            return c;
        });

        // The same people standing on the same spots, on the same ground: the same places.
        if (groundVersion == _lastGround && _still.Count == _lastStill.Count)
        {
            var same = true;
            for (var n = 0; n < _still.Count && same; n++)
            {
                var p = people[_still[n]];
                var q = _lastStill[n];
                same = p.Key == q.Key && p.Position == q.Position && p.Radius == q.Radius;
            }
            if (same)
            {
                for (var n = 0; n < _still.Count; n++) offsets[_still[n]] = _lastOffsets[n];
                return offsets;
            }
        }
        foreach (var list in _grid.Values) { list.Clear(); _spareLists.Add(list); }
        _grid.Clear();
        _taken.Clear();

        foreach (var i in _still)
        {
            var p = people[i];
            var at = p.Position;
            if (!Free(at, p.Radius))
            {
                var found = false;
                var rings = Rings(Math.Max(MinSpacing, p.Radius * 2));
                for (var k = 0; k < rings.Length && !found; k++)
                {
                    // This person's own order of the ring's places (a hash per place), so two
                    // people rarely queue for the same places one after the other.
                    var ring = rings[k];
                    foreach (var j in Order(p.Key, k, ring.Length))
                    {
                        var c = p.Position + ring[j];
                        // Somebody already on this very place: no need to measure.
                        if (_taken.Contains(c)) continue;
                        if (Free(c, p.Radius) && passable(c)) { at = c; found = true; break; }
                    }
                }
                // No free place within reach: stays on its spot.
            }
            Put(at, p.Radius);
            _taken.Add(at);
            offsets[i] = at - p.Position;
        }
        _lastGround = groundVersion;
        _lastStill.Clear();
        _lastOffsets.Clear();
        foreach (var i in _still)
        {
            _lastStill.Add(people[i]);
            _lastOffsets.Add(offsets[i]);
        }
        return offsets;
    }

    private void Put(Vec2 at, double radius)
    {
        var key = CellOf(at);
        if (!_grid.TryGetValue(key, out var bucket))
        {
            bucket = _spareLists.Count > 0 ? _spareLists[^1] : [];
            if (_spareLists.Count > 0) _spareLists.RemoveAt(_spareLists.Count - 1);
            _grid[key] = bucket;
        }
        bucket.Add((at, radius));
    }

    private bool Free(Vec2 p, double r)
    {
        var (cx, cy) = CellOf(p);
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
            if (_grid.TryGetValue((cx + dx, cy + dy), out var list))
                foreach (var (at, rq) in list)
                    if (at.DistanceTo(p) < Math.Max(MinSpacing, r + rq) - 1e-9) return false;
        return true;
    }

    private static (int, int) CellOf(Vec2 p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell));

    /// <summary>
    /// A person's own order of the places of ring <paramref name="k"/> (a hash per place), so two
    /// people rarely queue for the same places one after the other. Cached per key and ring.
    /// </summary>
    private int[] Order(long key, int k, int count)
    {
        if (_orders.TryGetValue((key, k), out var order) && order.Length == count) return order;
        var scored = new (ulong Score, int Place)[count];
        for (var j = 0; j < count; j++) scored[j] = (Mix((ulong)key, ((ulong)(uint)k << 16) | (uint)j), j);
        Array.Sort(scored);
        order = new int[count];
        for (var j = 0; j < count; j++) order[j] = scored[j].Place;
        if (_orders.Count > 50_000) _orders.Clear();
        return _orders[(key, k)] = order;
    }

    /// <summary>SplitMix64 of a key and a ring number: where in the ring that person starts looking.</summary>
    private static ulong Mix(ulong key, ulong ring)
    {
        var z = key * 0x9E3779B97F4A7C15UL + ring * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>
    /// Rings of a hexagonal lattice round a spot, nearest ring first (cached per spacing). Places
    /// of a lattice are one spacing apart, so taking one never blocks another: people compete
    /// only for the very same place, which keeps changes local.
    /// </summary>
    private Vec2[][] Rings(double spacing)
    {
        if (_rings.TryGetValue(spacing, out var rings)) return rings;
        (int Q, int R)[] dirs = [(1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1)];
        var list = new List<Vec2[]>();
        for (var k = 1; k * spacing * 0.87 <= _maxOffset + 1e-9; k++)
        {
            var ring = new List<Vec2>(6 * k);
            var (q, r) = (-k, k); // dirs[4] * k
            for (var side = 0; side < 6; side++)
            for (var step = 0; step < k; step++)
            {
                var at = new Vec2(spacing * (q + r * 0.5), spacing * (r * Math.Sqrt(3) / 2));
                if (at.Length <= _maxOffset + 1e-9) ring.Add(at);
                (q, r) = (q + dirs[side].Q, r + dirs[side].R);
            }
            if (ring.Count > 0) list.Add(ring.ToArray());
        }
        return _rings[spacing] = list.ToArray();
    }
}
