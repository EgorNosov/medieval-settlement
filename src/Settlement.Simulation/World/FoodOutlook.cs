using Settlement.Core.Defs;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Resources;

namespace Settlement.Simulation.World;

/// <summary>
/// Whether the food lasts until the first harvest after the coming winter. Everything is in food
/// units (what the food need gains); <see cref="PerGrain"/> turns them into units of the main crop.
/// </summary>
/// <param name="UsePerDay">Food the people eat a day.</param>
/// <param name="Stored">Food in stock, counting what can still be milled and baked.</param>
/// <param name="Coming">Harvests on the way until then: what grows, and what the fields can still be sown with.</param>
/// <param name="Gathered">What the gatherers bring until then at their recent pace.</param>
/// <param name="HarvestIn">Days until the first harvest after the coming winter.</param>
/// <param name="Lowest">The least food there will be on the way; below 0 = that much is missing.</param>
/// <param name="RunsOutIn">Days until the food is gone; null = it lasts.</param>
/// <param name="SowDaysLeft">Days during which a field sown now still ripens before the winter; 0 = too late (or too early).</param>
/// <param name="SownIn">Days until the harvest of a field sown now is in the stores; null = too late to sow.</param>
/// <param name="PerField">Food one harvest of an average field gives.</param>
/// <param name="PerGrain">Food one unit of the main food crop gives.</param>
/// <param name="Spoiled">Food that goes bad in the stores until then (stage С1).</param>
/// <param name="NextSeed">Food that has to be left for sowing after the winter.</param>
public sealed record FoodOutlook(double UsePerDay, double Stored, double Coming, double Gathered, int HarvestIn, double Lowest,
    int? RunsOutIn, int SowDaysLeft, int? SownIn, double PerField, double PerGrain, double Spoiled = 0, double NextSeed = 0)
{
    public double Missing => Math.Max(0, -Lowest);
    /// <summary>The food that is missing in units of the main food crop.</summary>
    public int MissingGrain => PerGrain > 0 ? (int)Math.Ceiling(Missing / PerGrain) : 0;
    /// <summary>How many harvests of one field make up for what is missing.</summary>
    public int MissingFields => PerField > 0 ? (int)Math.Ceiling(Missing / PerField) : 0;
}

/// <summary>
/// The food outlook, worked out from the world's state and kept nowhere: the interface, the farmers
/// and the newcomers all read the same one. It goes through the days ahead with the seasons' growth
/// and average weather, and counts on a share of the full harvests only; it knows nothing of thieves.
/// </summary>
public static class FoodOutlookRules
{
    /// <summary>The outlook if the people were <paramref name="extraPeople"/> more.</summary>
    /// <param name="sowMore">Count on the fallow and reaped fields being sown again while the season allows.</param>
    /// <param name="fillBeds">Count a person for every bed in the settlement, as if they had come already.</param>
    /// <param name="afterSowing">Look only at the time when a field sown now is ripe: hunger before that is no reason to sow more.</param>
    public static FoodOutlook Of(GameWorld w, int extraPeople = 0, bool sowMore = true, bool fillBeds = false, bool afterSowing = false)
    {
        var defs = w.Defs;
        var need = defs.NeedSettings.FoodNeed;
        var decay = defs.Needs[defs.NeedIndex(need)].DecayPerDay;
        var people = w.Settlers.Sum(s => w.RaceNeedFactor(s.RaceId, need)) + extraPeople;
        if (fillBeds) people += Math.Max(0, w.Buildings.Where(b => w.IsComplete(b.Id)).Sum(b => w.BedsOf(b.Id)) - w.SettlerCount);
        var use = people * decay;

        // Two larders (stage С1): what spoils quickly is eaten first, the rest lies until it is needed.
        double fresh = 0, lasting = 0, freshLoss = 0, lastingLoss = 0;
        foreach (var r in defs.Resources)
        {
            if (defs.FoodWorth(r.Id) is not (> 0 and var worth)) continue;
            var food = worth * Everywhere(w, r.Id);
            var loss = worth * r.SpoilPerDay * w.Storages().Sum(x => x.Storage.Amount(r.Id) * defs.Building(x.Building.DefId).SpoilFactor);
            if (SpoilRules.IsQuick(w, r.Id)) { fresh += food; freshLoss += loss; }
            else { lasting += food; lastingLoss += loss; }
        }
        var stored = fresh + lasting;
        var freshRate = fresh > 0 ? freshLoss / fresh : 0;

        var main = MainCrop(defs);
        var (harvestIn, nextSowing) = main is null ? (defs.Calendar.DaysPerYear, 0) : NextYearsHarvest(w, main);
        // The harvests to come lie in the stores as the main crop does.
        var lastingRate = Math.Max(lasting > 0 ? lastingLoss / lasting : 0, main is null ? 0 : defs.Resource(main.Resource).SpoilPerDay * SpoilRules.BestPlace(w));
        var delay = defs.NeedSettings.Outlook.HarvestDelayDays;
        var arrivals = new double[harvestIn + 1];
        var gatheredOn = new double[harvestIn + 1];

        double coming = 0, fieldFood = 0, nextSeed = 0;
        var foodFields = 0;
        foreach (var b in w.Buildings)
        {
            if (w.GetState(b.Id)?.Field is not { } field) continue;
            var next = defs.Crop(field.Crop);
            if (defs.FoodWorth(next.Resource) is > 0 and var foodPer)
            {
                foodFields++;
                fieldFood += foodPer * w.YieldPer100M2(next) * field.AreaM2 / 100 * field.Fertility * field.Soil;
                if (nextSowing > 0 && !field.Resting && IsTended(w, b)) nextSeed += foodPer * SoilRules.SeedFor(defs, next, field.AreaM2);
            }
            var tended = sowMore && !field.Resting && IsTended(w, b);
            if (field.Stage == FieldStage.Fallow && !tended) continue;
            coming += Harvests(w, field, tended, arrivals, delay);
        }

        // Bushes: the recent pace, while they may be picked and there is something left to pick.
        var gathered = 0.0;
        foreach (var (perDay, left, resource) in Gathering(w, need))
        {
            var rest = left;
            for (var i = 0; i < harvestIn && rest > 0; i++)
            {
                if (SeasonIn(w, i).BlockedHarvest.Contains(resource)) continue;
                var got = Math.Min(rest, perDay);
                rest -= got;
                gathered += got;
                gatheredOn[i + 1] += got;
            }
        }

        // No more seed than for the fields that feed everybody for a year.
        if (main is not null) nextSeed = Math.Min(nextSeed, defs.FoodWorth(main.Resource) * SoilRules.SeedForAYear(w, main, use));
        if (nextSeed > 0) arrivals[nextSowing] -= nextSeed;
        var sownIn = main is not null && CanSowIn(w, main, 0) && RipensAfter(w, main, 0, 0) is { } ripens ? ripens + delay : (int?)null;
        var from = afterSowing ? sownIn ?? 0 : 0;
        lasting += arrivals[0];
        var lowest = from > 0 ? double.MaxValue : fresh + lasting;
        var spoiled = 0.0;
        int? runsOut = null;
        for (var i = 1; i <= harvestIn; i++)
        {
            var season = SeasonIn(w, i - 1);
            var gone = (Fresh: fresh * Math.Min(1, freshRate * season.Spoil), Lasting: Math.Max(0, lasting) * Math.Min(1, lastingRate * season.Spoil));
            spoiled += gone.Fresh + gone.Lasting;
            fresh += gatheredOn[i] - gone.Fresh;
            lasting += arrivals[i] - gone.Lasting;
            var eaten = use * season.NeedDecay.GetValueOrDefault(need, 1);
            var fromFresh = Math.Min(fresh, eaten);
            fresh -= fromFresh;
            lasting -= eaten - fromFresh;
            if (i < from) { lasting = Math.Max(0, lasting); continue; }
            var stock = fresh + lasting;
            lowest = Math.Min(lowest, stock);
            if (stock < 0) runsOut ??= i;
        }
        var perField = foodFields > 0 ? fieldFood / foodFields
            : main is null ? 0 : defs.FoodWorth(main.Resource) * w.YieldPer100M2(main) * defs.Building(FieldDef(defs)).Width * defs.Building(FieldDef(defs)).Depth / 100 * 0.7;
        return new FoodOutlook(use, stored, coming, gathered, harvestIn, lowest, runsOut, main is null ? 0 : SowDaysLeft(w, main),
            sownIn, perField,
            main is null ? 0 : defs.FoodWorth(main.Resource), spoiled, nextSeed);
    }

    /// <summary>
    /// Whether the food outlook lets so many more people in: some may be missing while there is time
    /// to sow more, less and less as it passes, none once it is too late.
    /// </summary>
    public static bool AllowsNewcomers(GameWorld w, int newcomers)
    {
        var o = Of(w, newcomers);
        if (o.Missing <= 0) return true;
        // Food that runs out before anything sown now is ripe is no matter of more fields.
        if (o.SownIn is not { } sown || o.RunsOutIn < sown) return false;
        return o.Missing <= w.Defs.NeedSettings.Immigration.MaxMissingFood * o.SowDaysLeft / w.Defs.Calendar.DaysPerYear * o.UsePerDay * o.HarvestIn;
    }

    /// <summary>Days of food to keep for what robbers, fires and beasts may take; 0 in a game without threats.</summary>
    public static double ThreatReserve(GameWorld w) => w.ThreatsEnabled ? w.Defs.NeedSettings.Outlook.ThreatReserveDays : 0;

    /// <summary>Food to add so that the settlement lasts until next year's harvest with that reserve; advice only, nobody acts on it by themselves.</summary>
    public static double ShortOfReserve(GameWorld w, FoodOutlook o) => Math.Max(0, o.UsePerDay * ThreatReserve(w) - o.Lowest);

    /// <summary>
    /// The settlement has or grows as much of a food crop as it needs until next year's harvest, with
    /// some to spare: more fields need not be sown. Reckoned for every bed being taken.
    /// </summary>
    public static bool HasEnoughSown(GameWorld w)
    {
        var o = Of(w, sowMore: false, fillBeds: true, afterSowing: true);
        return o.Lowest >= o.UsePerDay * w.Defs.NeedSettings.Outlook.ReserveDays;
    }

    /// <summary>
    /// Units of the harvests due within a few days that the stores will have no room for; 0 = all fits.
    /// Storehouses being built count, and so does the room made by eating until then.
    /// </summary>
    public static int HarvestWithoutRoom(GameWorld w)
    {
        if (w.Creative.InfiniteResources || MainCrop(w.Defs) is not { } main) return 0;
        var days = w.Defs.NeedSettings.Outlook.RoomWarningDays;
        var due = 0;
        foreach (var b in w.Buildings)
        {
            if (w.GetState(b.Id)?.Field is not { } field || field.Stage == FieldStage.Fallow || !IsTended(w, b)) continue;
            var crop = w.Defs.Crop(field.Growing!);
            if (field.Stage == FieldStage.Ripe) due += field.Remaining;
            else if (RipensAfter(w, crop, 0, field.Growth) <= days) due += field.ExpectedYield(w.YieldPer100M2(crop));
        }
        if (due == 0) return 0;
        var room = 0;
        foreach (var b in w.Buildings)
        {
            if (w.Defs.Building(b.DefId).StorageCapacity <= 0) continue;
            var storage = w.GetState(b.Id)?.Storage ?? new Stockpile(GameWorld.StorageCapacityOf(w.Defs.Building(b.DefId), 1)) { FoodOnly = w.Defs.Building(b.DefId).FoodOnly };
            room += Math.Max(0, w.RoomFor(storage, main.Resource));
        }
        var need = w.Defs.NeedSettings.FoodNeed;
        var eaten = w.Settlers.Sum(s => w.RaceNeedFactor(s.RaceId, need)) * w.Defs.Needs[w.Defs.NeedIndex(need)].DecayPerDay * days / w.Defs.FoodWorth(main.Resource);
        return Math.Max(0, due - room - (int)eaten);
    }

    /// <summary>The crop that feeds most from the same land; null when none is food.</summary>
    public static CropDef? MainCrop(DefDatabase defs) =>
        defs.Crops.Where(c => defs.FoodWorth(c.Resource) > 0).MaxBy(c => defs.FoodWorth(c.Resource) * c.YieldPer100M2);

    /// <summary>Whether a crop sown today would ripen before the winter kills it, in average weather.</summary>
    public static bool WouldRipen(GameWorld w, CropDef crop) => RipensAfter(w, crop, 0, 0) is not null;

    /// <summary>Days during which the crop can still be sown and ripen this year, counting today; 0 = none.</summary>
    public static int SowDaysLeft(GameWorld w, CropDef crop)
    {
        var days = 0;
        while (days < w.Defs.Calendar.DaysPerYear && CanSowIn(w, crop, days) && RipensAfter(w, crop, days, 0) is not null) days++;
        return days;
    }

    /// <summary>Goods of a kind in the stores and inside the workshops.</summary>
    private static int Everywhere(GameWorld w, string resource) =>
        w.StockTotal(resource) + w.Buildings.Sum(b => w.GetState(b.Id) is { } s ? (s.Input?.Amount(resource) ?? 0) + (s.Output?.Amount(resource) ?? 0) : 0);

    private static string FieldDef(DefDatabase defs) => defs.Buildings.First(b => b.Field).Id;

    /// <summary>The season so many days from now (a season held in the creative game goes on for ever).</summary>
    private static SeasonDef SeasonIn(GameWorld w, int days) => w.Defs.Seasons[w.Creative.Season ?? w.Defs.SeasonIndexOfDay(w.Day + days)];

    private static bool CanSowIn(GameWorld w, CropDef crop, int days) => crop.SowSeasons.Contains(SeasonIn(w, days).Id);

    /// <summary>A season in which nothing grows and crops die.</summary>
    private static bool IsDead(SeasonDef season) => season.Growth <= 0;

    /// <summary>Days from now until a crop that has grown this far at the start of day <paramref name="from"/> is ripe; null if winter comes before it can be reaped.</summary>
    private static int? RipensAfter(GameWorld w, CropDef crop, int from, double growth)
    {
        for (var i = from; i < from + w.Defs.Calendar.DaysPerYear; i++)
        {
            var season = SeasonIn(w, i);
            if (IsDead(season)) return null;
            growth += season.Growth / crop.GrowDays;
            if (growth < 1 - 1e-9) continue;
            // Ripe, but the farmers need time to bring it in before the winter kills it.
            for (var d = 1; d <= w.Defs.NeedSettings.Outlook.HarvestDelayDays; d++)
                if (IsDead(SeasonIn(w, i + d))) return null;
            return i + 1;
        }
        return null;
    }

    /// <summary>Days until the first harvest sown after the coming (or present) winter is in the stores, and until its sowing (0 = there is no winter).</summary>
    private static (int Harvest, int Sowing) NextYearsHarvest(GameWorld w, CropDef crop)
    {
        var year = w.Defs.Calendar.DaysPerYear;
        var day = 0;
        while (day < year && !IsDead(SeasonIn(w, day))) day++;
        while (day < 2 * year && (IsDead(SeasonIn(w, day)) || !CanSowIn(w, crop, day))) day++;
        // A year without a winter: what is sown today counts as the next harvest.
        if (day >= 2 * year) day = 0;
        return ((RipensAfter(w, crop, day, 0) ?? day + (int)Math.Ceiling(crop.GrowDays)) + w.Defs.NeedSettings.Outlook.HarvestDelayDays, day);
    }

    private static bool IsTended(GameWorld w, Building field) =>
        w.Buildings.Any(f => w.Defs.Building(f.DefId).Farming is { } farming && w.IsComplete(f.Id) && f.Position.DistanceTo(field.Position) <= farming.Radius);

    /// <summary>Adds the harvests of one field to the days they come in; returns their food.</summary>
    private static double Harvests(GameWorld w, FieldState field, bool sowMore, double[] arrivals, int delay)
    {
        var defs = w.Defs;
        var total = 0.0;
        var day = 0;
        var (soil, last) = (field.Soil, field.LastCrop);
        if (field.Stage != FieldStage.Fallow)
        {
            var crop = defs.Crop(field.Growing!);
            var amount = field.Stage == FieldStage.Ripe ? field.Remaining : field.ExpectedYield(w.YieldPer100M2(crop));
            if ((field.Stage == FieldStage.Ripe ? 0 : RipensAfter(w, crop, 0, field.Growth)) is not { } ripe) return 0;
            total += Bring(crop, amount, ripe);
            (soil, last) = (SoilRules.AfterHarvest(defs.Soil, soil, crop, last), crop.Id);
            day = ripe + delay; // reaped, then sown again
        }
        if (!sowMore) return total;
        var next = defs.Crop(field.Crop);
        while (day < arrivals.Length)
        {
            if (!CanSowIn(w, next, day))
            {
                if (IsDead(SeasonIn(w, day))) break;
                soil = SoilRules.AfterRest(defs.Soil, soil, 1, false);
                day++;
                continue;
            }
            if (RipensAfter(w, next, day, 0) is not { } ripe) break;
            var seed = defs.FoodWorth(next.Resource) * SoilRules.SeedFor(defs, next, field.AreaM2);
            arrivals[day] -= seed;
            total += Bring(next, (int)Math.Round(w.YieldPer100M2(next) * field.AreaM2 / 100 * field.Fertility * soil), ripe) - seed;
            (soil, last) = (SoilRules.AfterHarvest(defs.Soil, soil, next, last), next.Id);
            day = ripe + delay; // reaped, then sown again
        }
        return total;

        double Bring(CropDef crop, int amount, int ripe)
        {
            // What still has to grow meets frost, storms and farmers who come late.
            var food = defs.FoodWorth(crop.Resource) * amount * (ripe == 0 ? 1 : defs.NeedSettings.Outlook.HarvestShare);
            if (food <= 0 || ripe + delay >= arrivals.Length) return 0;
            arrivals[ripe + delay] += food;
            return food;
        }
    }

    /// <summary>Food the gatherers bring: a day's average of the last days on which it could be picked, and what is left around them.</summary>
    private static IEnumerable<(double PerDay, double Left, string Resource)> Gathering(GameWorld w, string need)
    {
        var defs = w.Defs;
        for (var i = 0; i < defs.Resources.Count; i++)
        {
            var r = defs.Resources[i];
            if (!r.Needs.TryGetValue(need, out var worth)) continue;
            var places = w.Buildings.Where(b => w.IsComplete(b.Id) && defs.Building(b.DefId).Harvest?.Resource == r.Id).ToList();
            if (places.Count == 0) continue;
            var days = w.Stats.History.Where(d => !defs.Seasons[defs.SeasonIndexOfDay(d.Day)].BlockedHarvest.Contains(r.Id))
                .TakeLast(defs.NeedSettings.Outlook.PaceDays).ToList();
            if (days.Count == 0) continue;
            var left = places.Sum(b => DepositsAround(w, b, i));
            yield return (worth * days.Average(d => d.Produced.GetValueOrDefault(r.Id)), worth * left, r.Id);
        }
    }

    private static int DepositsAround(GameWorld w, Building b, int resource)
    {
        var radius = w.Defs.Building(b.DefId).Harvest!.Radius;
        var (x0, y0) = w.Map.CellOf(b.Position - new Settlement.Core.Geometry.Vec2(radius, radius));
        var (x1, y1) = w.Map.CellOf(b.Position + new Settlement.Core.Geometry.Vec2(radius, radius));
        var sum = 0;
        for (var y = Math.Max(0, y0); y <= Math.Min(w.Map.Height - 1, y1); y++)
        for (var x = Math.Max(0, x0); x <= Math.Min(w.Map.Width - 1, x1); x++)
            if (w.Map.Deposits.ResourceAt(x, y) == resource && w.Map.CellCenter(x, y).DistanceTo(b.Position) <= radius)
                sum += w.Map.Deposits.AmountAt(x, y);
        return sum;
    }
}
