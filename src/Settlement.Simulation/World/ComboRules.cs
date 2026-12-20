using Settlement.Core.Defs;
using Settlement.Core.Events;
using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;

namespace Settlement.Simulation.World;

/// <summary>One active building combination: a rule and the two buildings that make it.</summary>
public sealed record ActiveCombo(string Combo, BuildingId A, BuildingId B, double Gap);

/// <summary>Bonuses a building gets from all its combinations, already capped.</summary>
public readonly record struct ComboBonus(double WorkSpeed, int Carry, double Mood)
{
    public static readonly ComboBonus None = new(0, 0, 0);
    public bool IsNone => WorkSpeed == 0 && Carry == 0 && Mood == 0;
}

/// <summary>A combination became active or stopped (built, demolished, moved, damaged, repaired).</summary>
public sealed record ComboActivated(ActiveCombo Combo) : IDomainEvent;
public sealed record ComboDeactivated(ActiveCombo Combo) : IDomainEvent;

/// <summary>
/// Building combinations in force. Derived state: computed from the buildings alone
/// (<see cref="ComboRules.Compute"/>), so a save needs nothing extra and a loaded game has exactly
/// the combinations it had.
/// </summary>
public sealed class ComboState
{
    private Dictionary<int, ComboBonus> _bonus = new();

    /// <summary>Active combinations, in a stable order (rule order, then nearest pairs first).</summary>
    public IReadOnlyList<ActiveCombo> Active { get; private set; } = [];

    /// <summary>Fingerprint of the building state the combinations were computed from.</summary>
    internal long Signature { get; set; } = long.MinValue;

    /// <summary>Capped bonus of a building (none for buildings in no combination).</summary>
    public ComboBonus BonusOf(BuildingId id) => _bonus.GetValueOrDefault(id.Value, ComboBonus.None);

    /// <summary>Active combinations a building takes part in.</summary>
    public IEnumerable<ActiveCombo> Of(BuildingId id) => Active.Where(c => c.A == id || c.B == id);

    internal void Set(IReadOnlyList<ActiveCombo> active, Dictionary<int, ComboBonus> bonus)
    {
        Active = active;
        _bonus = bonus;
    }
}

/// <summary>
/// The rules of building combinations (data/defs/combos.json): which pairs are active and what
/// they give. Pure functions of the world state; deterministic (buildings are taken by id, pairs
/// nearest first with ids breaking ties).
/// </summary>
public static class ComboRules
{
    /// <summary>Whether a building can take part in a combination now (finished, not burning, whole enough).</summary>
    public static bool Eligible(GameWorld w, BuildingId id, double minHpShare)
    {
        if (w.GetBuilding(id) is not { } b || w.GetState(id) is not { } s) return false;
        if (!s.IsComplete || s.Burning) return false;
        var maxHp = w.Defs.Building(b.DefId).Hp;
        return maxHp <= 0 || s.Hp >= maxHp * minHpShare - 1e-9;
    }

    /// <summary>Active pairs and capped bonuses for the world as it is.</summary>
    public static (List<ActiveCombo> Active, Dictionary<int, ComboBonus> Bonus) Compute(GameWorld w)
    {
        var active = new List<ActiveCombo>();
        var work = new Dictionary<int, double>();
        var carry = new Dictionary<int, double>();
        var mood = new Dictionary<int, double>();
        var buildings = w.Buildings.OrderBy(b => b.Id.Value).ToList();

        foreach (var rule in w.Defs.Combos)
        {
            var pairs = Match(w, rule, buildings, null);
            active.AddRange(pairs);
            // Each building gets a rule's bonus once, however many partners it has in that rule.
            var getsA = new SortedSet<int>(pairs.Select(p => p.A.Value));
            var getsB = new SortedSet<int>(pairs.Select(p => p.B.Value));
            foreach (var bonus in rule.Bonuses)
            {
                var sums = bonus.Kind switch { ComboBonusKind.WorkSpeed => work, ComboBonusKind.Carry => carry, _ => mood };
                var targets = bonus.Target switch
                {
                    ComboTarget.A => getsA,
                    ComboTarget.B => getsB,
                    _ => new SortedSet<int>(getsA.Concat(getsB)),
                };
                foreach (var id in targets) sums[id] = sums.GetValueOrDefault(id) + bonus.Amount;
            }
        }

        var settings = w.Defs.CombosSettings;
        var result = new Dictionary<int, ComboBonus>();
        foreach (var id in work.Keys.Concat(carry.Keys).Concat(mood.Keys).Distinct().Order())
            result[id] = new ComboBonus(
                Math.Min(work.GetValueOrDefault(id), settings.MaxWorkSpeed),
                (int)Math.Min(carry.GetValueOrDefault(id), settings.MaxCarry),
                Math.Min(mood.GetValueOrDefault(id), settings.MaxMood));
        return (active, result);
    }

    /// <summary>
    /// Pairs of one rule: every eligible A–B pair within reach, nearest first; a building joins at
    /// most maxPerA (maxPerB) pairs. <paramref name="extra"/> is a planned building (placement
    /// preview) that counts as finished.
    /// </summary>
    private static List<ActiveCombo> Match(GameWorld w, ComboDef rule, List<Building> buildings, Building? extra)
    {
        bool Ok(Building b) => extra is not null && b.Id == extra.Id || Eligible(w, b.Id, rule.MinHpShare);
        var all = extra is null ? buildings : [.. buildings, extra];
        var aSide = all.Where(b => b.DefId == rule.A && Ok(b)).ToList();
        var bSide = all.Where(b => b.DefId == rule.B && Ok(b)).ToList();
        var candidates = new List<ActiveCombo>();
        foreach (var a in aSide)
        foreach (var b in bSide)
        {
            if (a.Id == b.Id) continue;
            if (rule.A == rule.B && a.Id.Value > b.Id.Value) continue; // same type: each pair once
            var gap = a.Footprint.GapTo(b.Footprint);
            if (gap <= rule.Within + 1e-9) candidates.Add(new ActiveCombo(rule.Id, a.Id, b.Id, gap));
        }
        candidates.Sort((x, y) =>
        {
            var c = x.Gap.CompareTo(y.Gap);
            if (c != 0) return c;
            c = x.A.Value.CompareTo(y.A.Value);
            return c != 0 ? c : x.B.Value.CompareTo(y.B.Value);
        });
        var countA = new Dictionary<int, int>();
        var countB = new Dictionary<int, int>();
        var pairs = new List<ActiveCombo>();
        foreach (var p in candidates)
        {
            if (countA.GetValueOrDefault(p.A.Value) >= rule.MaxPerA || countB.GetValueOrDefault(p.B.Value) >= rule.MaxPerB) continue;
            countA[p.A.Value] = countA.GetValueOrDefault(p.A.Value) + 1;
            countB[p.B.Value] = countB.GetValueOrDefault(p.B.Value) + 1;
            pairs.Add(p);
        }
        return pairs;
    }

    /// <summary>
    /// Fingerprint of everything combinations depend on: buildings, where they stand, whether they
    /// are finished, burning, and their hit points. Recomputing only when it changes keeps the
    /// per-tick cost tiny.
    /// </summary>
    public static long Signature(GameWorld w)
    {
        unchecked
        {
            long h = 1469598103934665603;
            foreach (var b in w.Buildings)
            {
                var s = w.GetState(b.Id)!;
                h = (h ^ b.Id.Value) * 1099511628211;
                h = (h ^ BitConverter.DoubleToInt64Bits(b.Position.X)) * 1099511628211;
                h = (h ^ BitConverter.DoubleToInt64Bits(b.Position.Y)) * 1099511628211;
                h = (h ^ BitConverter.DoubleToInt64Bits(b.Rotation)) * 1099511628211;
                h = (h ^ (s.IsComplete ? 1 : 0) ^ (s.Burning ? 2 : 0)) * 1099511628211;
                h = (h ^ BitConverter.DoubleToInt64Bits(s.Hp)) * 1099511628211;
            }
            return h;
        }
    }

    /// <summary>
    /// Recomputes the combinations if the buildings changed; returns the ones that started and
    /// stopped (for events). Called by the combination system every tick and after a load.
    /// </summary>
    public static (List<ActiveCombo> Started, List<ActiveCombo> Stopped) Refresh(GameWorld w)
    {
        var signature = Signature(w);
        if (signature == w.Combos.Signature) return ([], []);
        w.Combos.Signature = signature;
        var before = w.Combos.Active;
        var (active, bonus) = Compute(w);
        w.Combos.Set(active, bonus);
        static (string, int, int) Key(ActiveCombo c) => (c.Combo, c.A.Value, c.B.Value);
        var old = before.Select(Key).ToHashSet();
        var now = active.Select(Key).ToHashSet();
        return (active.Where(c => !old.Contains(Key(c))).ToList(), before.Where(c => !now.Contains(Key(c))).ToList());
    }

    /// <summary>
    /// Combinations a building of type <paramref name="defId"/> would make if placed here (for the
    /// placement hint): rule, partner, gap. Existing pairs are kept as they are, so a partner that
    /// is already taken is not offered.
    /// </summary>
    public static List<(ComboDef Rule, BuildingId Partner, double Gap)> Preview(GameWorld w, string defId, Vec2 position, double rotation)
    {
        var result = new List<(ComboDef, BuildingId, double)>();
        if (!w.Defs.TryGetBuilding(defId, out var def)) return result;
        var planned = new Building(new BuildingId(int.MaxValue), defId, position, rotation, new OrientedRect(position, def.Width, def.Depth, rotation));
        var buildings = w.Buildings.OrderBy(b => b.Id.Value).ToList();
        foreach (var rule in w.Defs.Combos)
        {
            if (rule.A != defId && rule.B != defId) continue;
            foreach (var p in Match(w, rule, buildings, planned))
            {
                if (p.A != planned.Id && p.B != planned.Id) continue;
                result.Add((rule, p.A == planned.Id ? p.B : p.A, p.Gap));
            }
        }
        return result;
    }

    /// <summary>
    /// Combinations a building has partners for within reach but that are not active now, with
    /// the reason in words (for the building panel): a partner or the building itself is unfinished,
    /// burning or damaged, or the partner already pairs with another building.
    /// </summary>
    public static List<(ComboDef Rule, BuildingId Partner, string Reason)> Paused(GameWorld w, BuildingId id)
    {
        var result = new List<(ComboDef, BuildingId, string)>();
        if (w.GetBuilding(id) is not { } me) return result;
        foreach (var rule in w.Defs.Combos)
        {
            if (rule.A != me.DefId && rule.B != me.DefId) continue;
            foreach (var other in w.Buildings.OrderBy(b => b.Id.Value))
            {
                if (other.Id == id) continue;
                var pairs = me.DefId == rule.A && other.DefId == rule.B || me.DefId == rule.B && other.DefId == rule.A;
                if (!pairs || me.Footprint.GapTo(other.Footprint) > rule.Within + 1e-9) continue;
                if (w.Combos.Active.Any(c => c.Combo == rule.Id && (c.A == id && c.B == other.Id || c.B == id && c.A == other.Id))) continue;
                var reason = Why(w, id, rule.MinHpShare, "ця будівля") ?? Why(w, other.Id, rule.MinHpShare, $"«{w.Defs.Building(other.DefId).Name}»");
                if (reason is null)
                {
                    // Both are fine: one of them already has as many partners as the rule allows.
                    if (w.Combos.Active.Any(c => c.Combo == rule.Id && (c.A == id || c.B == id)) && (me.DefId == rule.A ? rule.MaxPerA : rule.MaxPerB) == 1)
                        continue; // this building is served by a nearer partner: nothing is missing
                    reason = $"«{w.Defs.Building(other.DefId).Name}» вже має найближчу пару";
                }
                result.Add((rule, other.Id, reason));
            }
        }
        return result;
    }

    /// <summary>Why a building cannot take part in a combination now, or null if it can.</summary>
    private static string? Why(GameWorld w, BuildingId id, double minHpShare, string who)
    {
        if (w.GetBuilding(id) is not { } b || w.GetState(id) is not { } s) return $"{who} зникла";
        if (!s.IsComplete) return $"{who} ще будується";
        if (s.Burning) return $"{who} горить";
        var maxHp = w.Defs.Building(b.DefId).Hp;
        if (maxHp > 0 && s.Hp < maxHp * minHpShare - 1e-9) return $"{who} пошкоджена ({s.Hp / maxHp * 100:0} % міцності, треба {minHpShare * 100:0} %)";
        return null;
    }

    /// <summary>Text of the bonuses of a rule, e.g. "Дровітня: +10 % швидкості роботи".</summary>
    public static IEnumerable<string> DescribeBonuses(DefDatabase defs, ComboDef rule)
    {
        foreach (var bonus in rule.Bonuses)
        {
            var who = bonus.Target switch
            {
                ComboTarget.A => defs.Building(rule.A).Name,
                ComboTarget.B => defs.Building(rule.B).Name,
                _ => $"{defs.Building(rule.A).Name} і {defs.Building(rule.B).Name}",
            };
            yield return $"{who}: {DescribeBonus(bonus.Kind, bonus.Amount)}";
        }
    }

    public static string DescribeBonus(ComboBonusKind kind, double amount) => kind switch
    {
        ComboBonusKind.WorkSpeed => $"+{amount * 100:0.#} % швидкості роботи",
        ComboBonusKind.Carry => $"+{amount:0} од. за одну ходку",
        _ => $"+{amount * 100:0.#} % настрою мешканців",
    };

    /// <summary>The activation condition of a rule in words.</summary>
    public static string DescribeCondition(DefDatabase defs, ComboDef rule)
    {
        var a = defs.Building(rule.A).Name;
        var b = defs.Building(rule.B).Name;
        var limits = (rule.MaxPerA > 1 ? $"; один «{a}» — до {rule.MaxPerA} пар" : "") + (rule.MaxPerB > 1 ? $"; один «{b}» — до {rule.MaxPerB} пар" : "");
        return $"«{a}» і «{b}» не далі {rule.Within:0.#} м одна від одної; обидві добудовані, не горять, міцність ≥ {rule.MinHpShare * 100:0} %{limits}";
    }
}
