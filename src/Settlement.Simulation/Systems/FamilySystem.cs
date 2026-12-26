using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// Families (realism stage С3). Once a day: the promised marry, unmarried neighbours find a match (those of one
/// house or one workplace first) and couples with room, food and peace expect a child. Births come at their hour.
/// Going to the wedding is up to <see cref="SettlerSystem"/>, moving in together to <see cref="HousingSystem"/>.
/// </summary>
public sealed class FamilySystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var rules = w.Defs.Population.Family;
        if (!rules.Enabled) return;
        var now = c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay;
        foreach (var mother in w.Settlers.Where(s => s.DueAt <= now).ToList()) GiveBirth(c, mother, now);
        if (w.LastFamilyDay == w.Day) return;
        w.LastFamilyDay = w.Day;
        foreach (var s in w.Settlers)
            if (s.Nursed && w.AgeOf(s) >= w.Defs.Population.Life.NursedAge) s.Nursed = false;

        var rng = new DeterministicRng(w.Seed ^ (0xC2B2AE3D27D4EB4FUL * (ulong)(w.Day + 1)) ^ 0xFA3117UL);
        Promises(w);
        Orphans(c);
        Weddings(c);
        if (w.Day >= rules.FromDay) Matches(c, rng);
        Conceive(c, rng, now);
    }

    /// <summary>A promise ends with the death of one of them.</summary>
    private static void Promises(GameWorld w)
    {
        foreach (var s in w.Settlers.Concat(w.Away))
            if (s.Betrothed is { } id && (w.GetSettler(new SettlerId(id)) ?? w.GetAway(new SettlerId(id)))?.Betrothed != s.Id.Value) s.Betrothed = null;
    }

    private static void Weddings(SimContext c)
    {
        var w = c.World;
        if (w.EnemyCount > 0) return; // not today
        var couples = w.Settlers.Where(s => s is { Sex: Sex.Female, Betrothed: not null } && s.WeddingDay <= w.Day && s.Grief <= 0)
            .Select(s => (Bride: s, Groom: w.GetSettler(new SettlerId(s.Betrothed!.Value)))).Where(x => x.Groom is { Grief: <= 0 }).ToList();
        if (couples.Count == 0 || FamilyRules.WeddingPlace(w) is not { } place) return;
        var feast = FamilyRules.FeastNow(w);
        if (feast) w.LastWeddingFeast = w.Day;
        w.Wedding = new WeddingDay(w.Day, feast, place, [.. couples.SelectMany(x => new[] { x.Bride.Id.Value, x.Groom!.Id.Value })]);
        foreach (var (bride, groom) in couples)
        {
            (bride.Spouse, groom!.Spouse, bride.Betrothed, groom.Betrothed) = (groom.Id.Value, bride.Id.Value, null, null);
            c.Events.Publish(new WeddingHeld(bride.Id, groom.Id, feast, place));
            Bless(c, bride);
            Bless(c, groom);
        }
    }

    /// <summary>Living parents give the newly wed something useful from the stores.</summary>
    private static void Bless(SimContext c, Settler s)
    {
        var w = c.World;
        if (ChildhoodRules.BlessingFor(w, s) is not { } gift) return;
        w.TakeFromStorages(gift, 1, s.Position);
        w.Stats.Consumed(gift, 1);
        if (gift == w.Defs.Population.ToolResource) s.ToolLife = w.Defs.Population.ToolLifetime;
        foreach (var (need, value) in w.Defs.Resource(gift).Needs)
        {
            var i = w.Defs.NeedIndex(need);
            s.Needs[i] = Math.Min(1, s.Needs[i] + value);
        }
        c.Events.Publish(new BlessingGiven(s.Id, gift));
    }

    /// <summary>Somebody takes an orphan in; while nobody has room, its mourning does not end.</summary>
    private static void Orphans(SimContext c)
    {
        var w = c.World;
        var rules = w.Defs.Population.Childhood;
        if (!rules.Enabled) return;
        foreach (var child in w.Settlers.Where(s => ChildhoodRules.IsOrphan(w, s) && !ChildhoodRules.HasGuardian(w, s)).ToList())
        {
            var guardian = ChildhoodRules.GuardianFor(w, child);
            child.Guardian = guardian?.Id.Value;
            if (guardian is null) child.Grief = Math.Max(child.Grief, rules.LonelyGrief);
            else
            {
                SkillRules.Did(w, guardian, "orphan");
                c.Events.Publish(new OrphanTakenIn(child.Id, guardian.Id));
            }
        }
    }

    private static void Matches(SimContext c, DeterministicRng rng)
    {
        var w = c.World;
        var rules = w.Defs.Population.Family;
        foreach (var woman in w.Settlers.Where(s => s.Sex == Sex.Female && FamilyRules.Looks(w, s)).ToList())
        {
            if (rng.NextDouble() >= rules.MatchPerDay) continue;
            var man = w.Settlers.Where(s => s.Sex == Sex.Male && FamilyRules.Looks(w, s) && FamilyRules.Match(w, woman, s))
                .OrderByDescending(s => (s.Home is { } h && h == woman.Home ? 2 : 0) + (s.Workplace is { } at && at == woman.Workplace ? 2 : 0) + (s.RaceId == woman.RaceId ? 1 : 0))
                .ThenBy(s => Math.Abs(w.AgeOf(s) - w.AgeOf(woman))).ThenBy(s => s.Id.Value).FirstOrDefault();
            if (man is null) continue;
            (woman.Betrothed, man.Betrothed) = (man.Id.Value, woman.Id.Value);
            woman.WeddingDay = man.WeddingDay = w.Day + rules.BetrothalDays;
            c.Events.Publish(new CouplePromised(woman.Id, man.Id));
        }
    }

    private static void Conceive(SimContext c, DeterministicRng rng, double now)
    {
        var w = c.World;
        var rules = w.Defs.Population.Family;
        foreach (var woman in w.Settlers.Where(s => FamilyRules.MayConceive(w, s, now)).ToList())
        {
            var (roll, hour) = (rng.NextDouble(), rng.NextDouble());
            if (roll >= rules.ConceivePerDay || !FamilyRules.RoomForChild(w)) continue;
            (woman.DueAt, woman.ExpectsFrom) = (now + rules.PregnancyDays + hour, woman.Spouse);
            c.Events.Publish(new ChildExpected(woman.Id));
        }
    }

    private static void GiveBirth(SimContext c, Settler mother, double now)
    {
        var w = c.World;
        var rules = w.Defs.Population.Family;
        var rng = new DeterministicRng(w.Seed ^ (0x9FB21C651E98DF25UL * (ulong)(c.Tick + 1)) ^ (0x9E3779B97F4A7C15UL * (ulong)mother.Id.Value));
        var father = mother.ExpectsFrom;
        (mother.DueAt, mother.ExpectsFrom, mother.LastBirthAt) = (null, null, now);
        var wrong = rng.NextDouble() < (FamilyRules.HasMidwife(w) ? rules.BirthRiskHelped : rules.BirthRisk);
        var hers = rng.NextDouble() < rules.RiskIsMothers;
        var (girl, kin, honour, which) = (rng.NextDouble() < 0.5, rng.NextDouble() < 0.5, rng.NextDouble(), rng.NextDouble());
        if (wrong && !hers)
        {
            Rest(w, mother, now);
            mother.Grief = Math.Max(mother.Grief, w.Defs.Threats.Burial.GriefDays);
            c.Events.Publish(new ChildLost(mother.Id));
            return;
        }

        var parent = father is { } id ? w.GetSettler(new SettlerId(id)) ?? w.GetAway(new SettlerId(id)) : null;
        var race = kin && parent is not null ? parent.RaceId : mother.RaceId;
        var sex = girl ? Sex.Female : Sex.Male;
        var names = honour < rules.NamesakeChance ? FamilyRules.Namesakes(w, w.Defs.Race(race), sex) : [];
        var namesake = names.Count > 0 ? names[Math.Min(names.Count - 1, (int)(which * names.Count))] : null;
        var child = w.AddSettler(race, mother.Position, sex, born: now, name: namesake);
        (child.Mother, child.Father, child.Nursed, child.Namesake) = (mother.Id.Value, father, w.Defs.Population.Life.NursedAge > 0, namesake);
        mother.Needs.CopyTo(child.Needs, 0);
        w.Stats.Born();
        c.Events.Publish(new SettlerSpawned(child));
        c.Events.Publish(new ChildBorn(child.Id, mother.Id));
        if (!wrong) { Rest(w, mother, now); return; }
        w.Die(mother, FamilyRules.BirthCause, now);
        w.Stats.Died();
        c.Events.Publish(new SettlerDied(mother.Id, ClanRules.FullName(w, mother), FamilyRules.BirthCause, mother.Position, w.AgeOf(mother), mother.Sex));
    }

    /// <summary>She stays in bed for a while; somebody else takes her work.</summary>
    private static void Rest(GameWorld w, Settler mother, double now)
    {
        mother.LyingInUntil = now + w.Defs.Population.Family.LyingInDays;
        if (mother.Workplace is { } job) w.GetState(job)?.Workers.Remove(mother.Id);
        mother.Workplace = null;
        w.AbortPlan(mother);
    }
}
