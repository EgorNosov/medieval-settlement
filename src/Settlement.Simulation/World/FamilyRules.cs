using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;

namespace Settlement.Simulation.World;

/// <summary>Children, couples and births (realism stage С3). Pure functions of the state; <see cref="Systems.FamilySystem"/> acts on them.</summary>
public static class FamilyRules
{
    /// <summary>What a woman who died giving birth died of.</summary>
    public const string BirthCause = "childbirth";

    public static FamilySettings Settings(GameWorld w) => w.Defs.Population.Family;

    public static bool IsChild(GameWorld w, Settler s) => w.AgeOf(s) < w.Defs.Population.Life.AdultAge;

    /// <summary>In bed after giving birth.</summary>
    public static bool LiesIn(GameWorld w, Settler s) => s.LyingInUntil > w.Day;

    /// <summary>Does a grown-up's work: no child and not in bed after a birth or in its last days.</summary>
    public static bool CanWork(GameWorld w, Settler s) => !IsChild(w, s) && !LiesIn(w, s) && !AgeRules.IsFading(s);

    /// <summary>May be sent to fight or to travel: works, expects no child and has no baby to nurse.</summary>
    public static bool CanLeave(GameWorld w, Settler s) =>
        CanWork(w, s) && s.DueAt is null && (s.Sex == Sex.Male || !w.Settlers.Any(x => x.Nursed && x.Mother == s.Id.Value));

    /// <summary>May be given arms: the old may not.</summary>
    public static bool CanFight(GameWorld w, Settler s) => CanLeave(w, s) && !AgeRules.IsOld(w, s);

    /// <summary>Share of a grown-up's food.</summary>
    public static double Appetite(GameWorld w, Settler s)
    {
        var life = w.Defs.Population.Life;
        var age = w.AgeOf(s);
        return age >= life.AdultAge ? 1 : life.NewbornFood + (1 - life.NewbornFood) * age / life.AdultAge;
    }

    /// <summary>Whether they are parent and child, or children of the same parent.</summary>
    public static bool AreKin(Settler a, Settler b) =>
        a.Mother == b.Id.Value || a.Father == b.Id.Value || b.Mother == a.Id.Value || b.Father == a.Id.Value
        || a.Guardian == b.Id.Value || b.Guardian == a.Id.Value
        || a.Mother is { } m && m == b.Mother || a.Father is { } f && f == b.Father;

    public static IEnumerable<Settler> ChildrenOf(GameWorld w, Settler s) =>
        w.Settlers.Concat(w.Away).Where(x => x.Mother == s.Id.Value || x.Father == s.Id.Value);

    /// <summary>The one who looks after a child: its mother, its father, a grown-up brother or sister, one of the house, anybody.</summary>
    public static Settler? CarerOf(GameWorld w, Settler child)
    {
        Settler? Here(int? id) => id is { } x ? w.GetSettler(new SettlerId(x)) : null;
        return Here(child.Mother) ?? Here(child.Father) ?? Here(child.Guardian)
            ?? w.Settlers.Where(s => !IsChild(w, s))
                .OrderBy(s => AreKin(s, child) ? 0 : s.Home is { } h && h == child.Home ? 1 : 2).ThenBy(s => s.Id.Value).FirstOrDefault();
    }

    /// <summary>The one a child lives with: the mother, the father if she is not here, or who took it in.</summary>
    public static Settler? ParentOf(GameWorld w, Settler child) =>
        new[] { child.Mother, child.Father, child.Guardian }.OfType<int>().Select(id => w.GetSettler(new SettlerId(id))).FirstOrDefault(p => p is not null);

    /// <summary>Free to marry: a grown-up without a living spouse and promised to nobody.</summary>
    public static bool MayMarry(GameWorld w, Settler s) => w.AgeOf(s) >= Settings(w).MatchAge[0] && s.Betrothed is null && !DealRules.Married(w, s);

    public static bool Looks(GameWorld w, Settler s) =>
        MayMarry(w, s) && !AgeRules.IsFading(s) && w.AgeOf(s) <= Settings(w).MatchAge[1] && s.Grief <= 0 && s.Mood >= Settings(w).MinMood && s.Embassy is null && s.Disease is null;

    public static bool Match(GameWorld w, Settler a, Settler b) =>
        a.Sex != b.Sex && Math.Abs(w.AgeOf(a) - w.AgeOf(b)) <= Settings(w).MaxAgeGap && !AreKin(a, b);

    /// <summary>A couple under one roof that may still have a child, now or after some rest.</summary>
    private static bool HasYears(GameWorld w, Settler woman)
    {
        var s = Settings(w);
        return s.Enabled && woman.Sex == Sex.Female && w.AgeOf(woman) >= s.BearingAge[0] && w.AgeOf(woman) <= s.BearingAge[1]
            && DealRules.Married(w, woman) && ChildrenOf(w, woman).Count(x => IsChild(w, x)) < s.MaxChildren;
    }

    /// <summary>Beds newcomers leave free: one for every couple that may still have a child.</summary>
    public static int BedsKept(GameWorld w) => w.Settlers.Count(s => s.DueAt is not null || HasYears(w, s));

    public static int FreeBeds(GameWorld w) =>
        w.Buildings.Where(b => w.BedsOf(b.Id) > 0 && w.IsComplete(b.Id)).Sum(b => Math.Max(0, w.BedsOf(b.Id) - w.GetState(b.Id)!.Residents.Count));

    /// <summary>This woman and her husband could expect a child now; room, food and peace are asked of the settlement (<see cref="RoomForChild"/>).</summary>
    public static bool MayConceive(GameWorld w, Settler woman, double now)
    {
        var s = Settings(w);
        return HasYears(w, woman) && woman is { DueAt: null, Disease: null, Wound: null, IsSoldier: false, Embassy: null } && woman.Health > 0.6
            && woman.Mood >= s.MinMood && (woman.LastBirthAt is not { } last || now - last >= s.RestDays)
            && DealRules.HomeTogether(w, woman) && w.GetSettler(new SettlerId(woman.Spouse!.Value)) is { Embassy: null, Disease: null } man && man.Mood >= s.MinMood;
    }

    /// <summary>A bed and food for one child more than are expected already, no hunger and no enemy about.</summary>
    public static bool RoomForChild(GameWorld w)
    {
        if (w.Famine || w.EnemyCount > 0) return false;
        var expected = w.Settlers.Count(s => s.DueAt is not null);
        return FreeBeds(w) > expected && FoodOutlookRules.AllowsNewcomers(w, expected + 1 + w.AwayCount);
    }

    /// <summary>Somebody who can help at a birth: a healer at work, or one who knows the herbs.</summary>
    public static bool HasMidwife(GameWorld w) => DealRules.HasHerbalist(w)
        || w.Buildings.Any(b => w.Defs.Building(b.DefId).Healing is not null && w.IsComplete(b.Id) && w.GetState(b.Id)!.Workers.Count > 0);

    // ----- Weddings -----

    /// <summary>Days the food in the stores lasts.</summary>
    private static double FoodDays(GameWorld w)
    {
        var need = w.Defs.NeedSettings.FoodNeed;
        var use = w.Settlers.Sum(s => w.NeedFactor(s, need)) * w.Defs.Needs[w.Defs.NeedIndex(need)].DecayPerDay;
        return use <= 0 ? 0 : w.StockValueFor(need) / use;
    }

    /// <summary>A wedding now would be a feast for everybody.</summary>
    public static bool FeastNow(GameWorld w)
    {
        var s = Settings(w);
        return s.FeastSeason.Length > 0 && w.Season.Id == s.FeastSeason && !w.Famine && w.Day - w.LastWeddingFeast >= s.FeastEveryDays && FoodDays(w) >= s.FeastFoodDays;
    }

    /// <summary>Where a wedding is held: at the tavern, else at a well, else at the storehouse.</summary>
    public static Vec2? WeddingPlace(GameWorld w)
    {
        var start = w.Map.StartPosition;
        return w.Buildings.Where(b => w.IsComplete(b.Id) && w.AccessPoint(b.Id) is not null)
            .Select(b => (Building: b, Def: w.Defs.Building(b.DefId)))
            .Select(x => (x.Building, Rank: x.Def.Services.ContainsKey("leisure") ? 0 : x.Def.WaterSource ? 1 : w.GetState(x.Building.Id)!.Storage is not null ? 2 : 3))
            .Where(x => x.Rank < 3).OrderBy(x => x.Rank).ThenBy(x => x.Building.Position.DistanceTo(start)).ThenBy(x => x.Building.Id.Value)
            .Select(x => w.AccessPoint(x.Building.Id)).FirstOrDefault();
    }

    /// <summary>A guest of today's wedding who has not been there yet: at a feast everybody, else the couple, their kin and house.</summary>
    public static bool Invited(GameWorld w, Settler s)
    {
        if (w.Wedding is not { } day || day.Day != w.Day || s.CelebratedDay == w.Day || w.EnemyCount > 0) return false;
        if (day.Feast || day.Couples.Contains(s.Id.Value)) return true;
        return day.Couples.Select(id => w.GetSettler(new SettlerId(id))).OfType<Settler>().Any(x => AreKin(x, s) || x.Home is { } h && h == s.Home);
    }

    /// <summary>Mood of one who was at a wedding lately.</summary>
    public static double Mood(GameWorld w, Settler s, double now) =>
        s.CelebratedDay is { } day && now - day < Settings(w).WeddingMoodDays ? Settings(w).WeddingMood : 0;

    // ----- Names -----

    /// <summary>Names of a dead grandparent, or of those in the graves, that suit the child and nobody bears now.</summary>
    public static List<string> Namesakes(GameWorld w, RaceDef race, Sex sex)
    {
        var fit = race.NamesOf(sex);
        var borne = w.Settlers.Concat(w.Away).Select(s => s.Name).Concat(w.Bodies.Select(b => b.Name)).ToList();
        return w.Buildings.SelectMany(b => w.GetState(b.Id)?.Graves ?? []).OrderBy(g => g.Id).Select(g => g.Name)
            .Where(n => fit.Contains(n) && !borne.Contains(n)).Distinct().ToList();
    }
}
