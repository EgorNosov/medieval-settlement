using Settlement.Core.Geometry;
using Settlement.Simulation.Population;

namespace Settlement.Presentation.People;

/// <summary>What the simulation says a person is doing, reduced to what the drawing needs.</summary>
public readonly record struct PersonState(
    StepKind? Step, SettlerActivity Activity, bool Moving, string? Building, string? Category, string? Resource, string? Cargo);

/// <summary>The animation to play, with the tool in hand and the load carried; <see cref="Inside"/> = the person goes in (fades out).</summary>
public readonly record struct PersonAction(int Anim, PropLook? Tool, PropLook? Cargo, bool Inside);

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
            return new PersonAction(anim, look.Prop(rule.Tool), cargo, rule.Inside);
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
    public static int Frame(AnimationLook anim, bool moving, double distance, double time, double phase)
    {
        var n = anim.FrameCount;
        if (n <= 1) return 0;
        double cycles;
        if (moving && anim.Stride > 0) cycles = distance / anim.Stride;
        else if (anim.Fps > 0) cycles = time * anim.Fps / n;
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
/// stand inside each other: each keeps its place if it is free, else takes the nearest free place
/// round its spot. Visual only: offsets of at most <c>maxOffset</c> metres, never onto ground
/// <c>passable</c> rejects. Walkers are not moved.
/// <para>
/// It remembers last tick's places: someone still standing on the same spot keeps the same place
/// (one check instead of a search, and the crowd does not reshuffle when somebody leaves); only
/// newcomers search, by key. The result depends only on the inputs since the layout was created.
/// </para>
/// </summary>
public sealed class CrowdLayout
{
    public readonly record struct Person(long Key, Vec2 Position, double Radius, bool Still);

    private const double MinSpacing = 0.45;
    private const double Cell = 1.0;

    private readonly double _maxOffset;
    /// <summary>Last places by key: the spot the person stood on, where it was put, and whether no free place was found.</summary>
    private Dictionary<long, (Vec2 Spot, Vec2 Place, bool Stuck)> _last = new();
    private Dictionary<long, (Vec2 Spot, Vec2 Place, bool Stuck)> _next = new();
    private readonly Dictionary<(int, int), List<(Vec2 At, double Radius)>> _grid = new();
    private readonly List<List<(Vec2 At, double Radius)>> _spareLists = new();
    private readonly Dictionary<double, Vec2[]> _rings = new();
    private readonly List<int> _still = new();

    public CrowdLayout(double maxOffset = 4) => _maxOffset = maxOffset;

    public Vec2[] Spread(IReadOnlyList<Person> people, Func<Vec2, bool> passable)
    {
        var offsets = new Vec2[people.Count];
        foreach (var list in _grid.Values) { list.Clear(); _spareLists.Add(list); }
        _grid.Clear();
        _next.Clear();
        _still.Clear();
        for (var i = 0; i < people.Count; i++)
            if (people[i].Still) _still.Add(i);
        _still.Sort((a, b) => people[a].Key.CompareTo(people[b].Key));

        // 1. People on the same spot as last tick keep their place if it is still free.
        foreach (var i in _still)
        {
            var p = people[i];
            if (!_last.TryGetValue(p.Key, out var was) || was.Spot != p.Position) continue;
            if (was.Stuck || Free(was.Place, p.Radius)) Put(i, p, was.Place, was.Stuck, offsets);
        }
        // 2. Newcomers (and those whose place was taken): their own spot if free, else the nearest free place.
        foreach (var i in _still)
        {
            var p = people[i];
            if (_next.ContainsKey(p.Key)) continue;
            var at = p.Position;
            var stuck = false;
            if (!Free(at, p.Radius))
            {
                stuck = true;
                foreach (var o in Ring(Math.Max(MinSpacing, p.Radius * 2) * 0.5))
                {
                    var c = p.Position + o;
                    if (Free(c, p.Radius) && passable(c)) { at = c; stuck = false; break; }
                }
            }
            Put(i, p, at, stuck, offsets);
        }
        (_last, _next) = (_next, _last);
        return offsets;
    }

    private void Put(int i, Person p, Vec2 at, bool stuck, Vec2[] offsets)
    {
        var key = CellOf(at);
        if (!_grid.TryGetValue(key, out var bucket))
        {
            bucket = _spareLists.Count > 0 ? _spareLists[^1] : [];
            if (_spareLists.Count > 0) _spareLists.RemoveAt(_spareLists.Count - 1);
            _grid[key] = bucket;
        }
        bucket.Add((at, p.Radius));
        _next[p.Key] = (p.Position, at, stuck);
        offsets[i] = at - p.Position;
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

    /// <summary>Places round a spot, nearest first (cached per step); the inner ring sits beside and behind.</summary>
    private Vec2[] Ring(double step)
    {
        if (_rings.TryGetValue(step, out var ring)) return ring;
        var list = new List<Vec2>();
        for (var k = 1; k * step <= _maxOffset + 1e-9; k++)
        {
            var r = k * step;
            var count = 6 * k;
            for (var j = 0; j < count; j++)
            {
                // Alternate sides so two people stand left and right, not both on one side.
                var turn = (j + 1) / 2 * (j % 2 == 0 ? -1 : 1);
                var a = Math.PI / 4 + turn * Math.PI * 2 / count;
                list.Add(new Vec2(Math.Cos(a) * r, Math.Sin(a) * r));
            }
        }
        return _rings[step] = list.ToArray();
    }
}
