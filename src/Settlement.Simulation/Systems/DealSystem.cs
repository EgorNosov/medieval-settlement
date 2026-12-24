using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// The daily side of factions' special deals (factions stage Ф4): pay for protection falls due, unpaid loans
/// grow and bring trouble, a stronger faction demands tribute, the forest folk count the trees, friendly
/// factions send their specialists. Draws come from the seed and the day.
/// </summary>
public sealed class DealSystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        var state = w.Diplomacy;
        if (!w.Defs.Diplomacy.Enabled || state.Factions.Count == 0 || state.LastDealDay == w.Day) return;
        state.LastDealDay = w.Day;
        if (w.Day == 0) return;

        var rng = new DeterministicRng(w.Seed ^ (0x8CB92BA72F3D8DD7UL * (ulong)(w.Day + 1)) ^ 0xDEA15UL);
        var changed = false;
        foreach (var f in state.Factions)
        {
            changed |= Protection(w, f);
            changed |= Debt(c, f);
            changed |= DemandTribute(w, f, rng.NextDouble());
            changed |= SendGuest(w, f, rng.NextDouble());
        }
        // Their own draws, so that these factions being in the game changes nothing for the others.
        var more = new DeterministicRng(w.Seed ^ (0xB5297A4D3A2C9F1BUL * (ulong)(w.Day + 1)) ^ 0xF5UL);
        foreach (var f in state.Factions)
        {
            var def = DiplomacyRules.Def(w, f);
            changed |= Kin(w, f);
            if (def.Merciful) changed |= SendHealer(w, f) | Refugees(w, f, more.NextDouble(), more.NextInt(w.Defs.Diplomacy.Deals.RefugeesMin, w.Defs.Diplomacy.Deals.RefugeesMax + 1));
            if (def.Horde) changed |= Horde(w, f);
            if (def.Brigands) changed |= Thieves(w, f, more.NextDouble());
        }
        TreatSick(c);
        changed |= CountForest(w);
        if (changed) c.Events.Publish(new DiplomacyChanged());
    }

    private static bool Protection(GameWorld w, Faction f)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (!f.Protects || w.Day < f.NextProtectionPay) return false;
        var name = DiplomacyRules.Name(w, f.Id);
        if (DiplomacyRules.HasGoods(w, w.Defs.Trade.Currency, s.ProtectionPay))
        {
            w.TakeFromStorages(w.Defs.Trade.Currency, s.ProtectionPay, w.Map.StartPosition);
            f.Wealth += s.ProtectionPay;
            f.NextProtectionPay = w.Day + s.ProtectionEveryDays;
            w.Log(LogEntry.Diplomacy, $"Сплачено за захист: {s.ProtectionPay} монет, {name}.");
        }
        else
        {
            f.Protects = false;
            FactionLore.Remember(w, f, DeedKind.ProtectionEnded, s.ProtectionUnpaidAttitude);
            w.Log(LogEntry.Diplomacy, $"Немає {s.ProtectionPay} монет за захист: {name} більше не захищає поселення.", bad: true, major: true);
        }
        return true;
    }

    /// <summary>Past due the debt grows and the lender cools; then its caravans stay away; at last it hires a band.</summary>
    private static bool Debt(SimContext c, Faction f)
    {
        var w = c.World;
        var s = w.Defs.Diplomacy.Deals;
        if (f.Loan is not { } loan || f.Stance == Stance.War) return false;
        var name = DiplomacyRules.Name(w, f.Id);
        var late = DealRules.Overdue(w, f);
        if (late == 0) w.Log(LogEntry.Diplomacy, $"Сьогодні останній день, щоб повернути борг: {name}, {DealRules.Owed(f)} монет.", bad: true, major: true);
        if (late <= 0) return late == 0;
        loan.Owed *= 1 + s.OverdueInterest;
        FactionLore.Remember(w, f, DeedKind.LoanOverdue, s.OverdueAttitude);
        if (late == 1) w.Log(LogEntry.Diplomacy, $"Борг прострочено: {name} гнівається, і щодня він росте.", bad: true, major: true);
        if (late == s.NoCaravansAfter)
        {
            w.Diplomacy.Journeys.RemoveAll(j => j.Faction == f.Id && j.Kind == PartyKind.Caravan);
            w.Log(LogEntry.Diplomacy, $"Через борг {name} більше не шле караванів.", bad: true, major: true);
        }
        if (late >= s.CollectorsAfter && w.Day - loan.LastBandDay >= s.CollectorsEveryDays && w.ThreatsEnabled && w.Buildings.Any()) HireBand(c, f, loan);
        return true;
    }

    private static void HireBand(SimContext c, Faction f, Loan loan)
    {
        var w = c.World;
        var s = w.Defs.Diplomacy.Deals;
        if (w.EdgeEntry(w.SettlementHeart()) is not { } entry) return;
        loan.LastBandDay = w.Day;
        // Hired hands, not the faction's own warriors: it is no war.
        var raid = w.StartRaid(LogEntry.War + f.Id, s.Collectors, entry, s.CollectorsCount, c.Tick * c.Dt);
        foreach (var id in raid.Members) c.Events.Publish(new EnemySpawned(w.GetEnemy(id)!));
        c.Events.Publish(new RaidArrived(raid.Id, raid.EventId, s.Collectors, raid.Members.Count));
        w.Log(raid.EventId, $"{DiplomacyRules.Name(w, f.Id)} найняла загін, щоб стягнути борг силою!", new EventPlace(entry, Raid: raid.Id), bad: true, major: true);
    }

    /// <summary>A faction that lives off tribute asks for it when it does not like the settlement and is the stronger side.</summary>
    private static bool DemandTribute(GameWorld w, Faction f, double draw)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (!DiplomacyRules.Def(w, f).DemandsTribute || !w.ThreatsEnabled || f.Stance == Stance.War || f.Protects || f.Alliance || f.Attitude >= s.TributeBelow
            || w.Day < s.TributeFromDay || w.Day - f.LastTributeDay < s.TributeEveryDays || draw >= s.TributeChancePerDay
            || w.Diplomacy.Requests.Any(r => r.Faction == f.Id) || DiplomacyRules.EnvoyUnderway(w, f.Id) || !DiplomacyRules.DaresToAttack(w, f, null)) return false;
        f.LastTributeDay = w.Day;
        DiplomacySystem.SendEnvoy(w, f).Request = new DiplomaticRequest { Faction = f.Id, Kind = RequestKind.Tribute, Resource = w.Defs.Trade.Currency, Amount = DealRules.Tribute(w) };
        return true;
    }

    private static bool SendGuest(GameWorld w, Faction f, double draw)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (DiplomacyRules.Def(w, f).Specialist is not { } guest || f.Stance != Stance.Peace || f.Attitude < s.GuestFrom || DealRules.Overdue(w, f) > 0
            || w.Day - f.LastGuestDay < s.GuestEveryDays || draw >= s.GuestChancePerDay || DealRules.GuestUnderway(w, f) || !w.Buildings.Any()) return false;
        DealRules.SendGuest(w, f);
        w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} шле вам на поміч свою людину: {guest.Name}.");
        return true;
    }

    /// <summary>A bond of marriage lasts as long as the one who came lives.</summary>
    private static bool Kin(GameWorld w, Faction f)
    {
        if (f.Kin is not { } id || w.GetSettler(new SettlerId(id)) is not null || w.GetAway(new SettlerId(id)) is not null) return false;
        f.Kin = null;
        FactionLore.Remember(w, f, DeedKind.KinDied, 0);
        w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} сумує за своєю людиною, що померла у вас: родинного зв'язку більше немає.", bad: true, major: true);
        return true;
    }

    /// <summary>The monastery needs no friendship to send a healer where people are sick.</summary>
    private static bool SendHealer(GameWorld w, Faction f)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (DiplomacyRules.Def(w, f).Specialist is not { } healer || f.Stance != Stance.Peace || f.Attitude < s.HealerFrom || w.Day - f.LastGuestDay < s.HealerEveryDays
            || !w.Settlers.Any(x => x.Disease is not null) || DealRules.GuestUnderway(w, f) || !w.Buildings.Any()) return false;
        DealRules.SendGuest(w, f);
        w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} почув про хворобу й шле до вас: {healer.Name}.", major: true);
        return true;
    }

    /// <summary>People who lost their homes ask for a new one, through the monastery that took them in.</summary>
    private static bool Refugees(GameWorld w, Faction f, double draw, int count)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (f.Stance != Stance.Peace || w.Day < s.RefugeesFromDay || w.Day - f.LastRefugeesDay < s.RefugeesEveryDays || draw >= s.RefugeesChancePerDay || !w.Buildings.Any()
            || w.Diplomacy.Requests.Any(r => r.Faction == f.Id) || DiplomacyRules.EnvoyUnderway(w, f.Id)) return false;
        f.LastRefugeesDay = w.Day;
        DiplomacySystem.SendEnvoy(w, f).Request = new DiplomaticRequest { Faction = f.Id, Kind = RequestKind.Refugees, Amount = count };
        return true;
    }

    /// <summary>Once a year: rumours before the season of harvest, an envoy with the demand when it begins.</summary>
    private static bool Horde(GameWorld w, Faction f)
    {
        var s = w.Defs.Diplomacy.Deals;
        var year = w.Defs.Calendar.DaysPerYear;
        if (!w.ThreatsEnabled || f.Stance != Stance.Peace || f.Protects || f.Alliance || f.Kin is not null || w.SettlerCount + w.AwayCount < s.HordeMinPeople) return false;
        var season = w.Defs.Climate.Seasons.FindIndex(x => x.Id == s.HordeSeason);
        var until = (int)(((w.Defs.SeasonStartDay(season) - w.Day) % year + year) % year); // days to the season's first day
        if (until > 0 && until <= s.HordeWarnDays && w.Day - f.WarnedDay > s.HordeWarnDays)
        {
            f.WarnedDay = w.Day;
            w.Log(LogEntry.Diplomacy, $"Чутки: восени прийде {DiplomacyRules.Name(w, f.Id)} по відкуп — {w.Defs.Resource(s.HordeResource).Name}, близько {DealRules.HordeDemand(w)}. Готуйте запас або військо.",
                bad: true, major: true);
            return true;
        }
        // The first days of the season: who grew big enough too late to be warned is spared until the next year.
        var since = (year - until) % year;
        if (since >= s.HordeWarnDays || w.Day - f.WarnedDay > 2 * s.HordeWarnDays || w.Day - f.LastTributeDay < year / 2
            || w.Diplomacy.Requests.Any(r => r.Faction == f.Id) || DiplomacyRules.EnvoyUnderway(w, f.Id)) return false;
        f.LastTributeDay = w.Day;
        DiplomacySystem.SendEnvoy(w, f).Request = new DiplomaticRequest { Faction = f.Id, Kind = RequestKind.Tribute, Resource = s.HordeResource, Amount = DealRules.HordeDemand(w) };
        return true;
    }

    /// <summary>Strangers are seen by the stores a day before thieves come; soldiers and towers may catch them.</summary>
    private static bool Thieves(GameWorld w, Faction f, double draw)
    {
        var s = w.Defs.Diplomacy.Deals;
        if (!w.ThreatsEnabled || !DealRules.Prowls(w, f) || DealRules.Guests(w).Any(g => g.Scout))
        {
            f.TheftDay = 0;
            return false;
        }
        var name = DiplomacyRules.Name(w, f.Id);
        if (f.TheftDay == 0)
        {
            if (w.Day < s.TheftFromDay || w.SettlerCount < s.TheftMinPeople || w.Day - f.LastTheftDay < s.TheftEveryDays || draw >= s.TheftChancePerDay) return false;
            f.TheftDay = w.Day + 1;
            w.Log(LogEntry.Diplomacy, $"Біля складів бачили чужих людей. Уночі можуть прийти злодії ({name}): солдати й вежі їх ловлять.", bad: true, major: true);
            return true;
        }
        if (w.Day < f.TheftDay) return false;
        (f.TheftDay, f.LastTheftDay) = (0, w.Day);
        if (draw < DealRules.CatchChance(w))
        {
            f.Strength = Math.Max(0, f.Strength - w.Defs.Diplomacy.StrengthPerKill);
            FactionLore.Remember(w, f, DeedKind.ThievesCaught, 0);
            w.Log(LogEntry.Diplomacy, $"Варта спіймала злодія біля складу ({name}). Нічого не вкрадено.", major: true);
            return true;
        }
        // From the biggest heap: it is missed the least, and the easiest to carry off.
        var heap = w.Defs.Resources.Select(r => (r.Id, r.Name, Stock: w.Storages().Sum(x => x.Storage.Available(r.Id)))).OrderByDescending(r => r.Stock).ThenBy(r => r.Id, StringComparer.Ordinal).First();
        var taken = w.TakeFromStorages(heap.Id, Math.Min(s.TheftMax, (int)Math.Ceiling(heap.Stock * s.TheftShare)), w.Map.StartPosition);
        if (taken == 0) return false;
        f.Wealth += (heap.Id == w.Defs.Trade.Currency ? 1 : w.Defs.Resource(heap.Id).Price) * taken;
        w.Log(LogEntry.Diplomacy, $"Уночі обікрали склад: {heap.Name} {taken} ({name}). Від них можна відкупитися або поставити варту.", bad: true, major: true);
        return true;
    }

    /// <summary>A guest who treats the sick cures the weakest of them, some every day.</summary>
    private static void TreatSick(SimContext c)
    {
        var w = c.World;
        var hands = DealRules.Guests(w).Sum(g => g.Treats);
        if (hands == 0) return;
        foreach (var sick in w.Settlers.Where(s => s.Disease is not null).OrderBy(s => s.Health).ThenBy(s => s.Id.Value).Take(hands).ToList())
        {
            if (!w.Cure(sick)) continue;
            c.Events.Publish(new SettlerRecovered(sick.Id, Treated: true));
            w.Log(LogEntry.Diplomacy, $"Гість-лікар вилікував: {sick.Name}.");
        }
    }

    /// <summary>Every few days those who love the forest weigh what was felled against what was planted.</summary>
    private static bool CountForest(GameWorld w)
    {
        var s = w.Defs.Diplomacy.Deals;
        var state = w.Diplomacy;
        if (w.Day % s.ForestDays != 0) return false;
        var net = state.Felled - state.Planted;
        (state.Felled, state.Planted) = (0, 0);
        var kind = net > s.ForestTolerance ? DeedKind.Felling : DeedKind.Planting;
        var change = net > s.ForestTolerance ? Math.Max(-s.MaxForestAttitude, (net - s.ForestTolerance) * s.FelledAttitude)
            : net < 0 ? Math.Min(s.MaxForestAttitude, -net * s.PlantedAttitude) : 0;
        if (change == 0) return false;
        foreach (var f in state.Factions.Where(f => f.Stance == Stance.Peace && DiplomacyRules.Def(w, f).LovesForest))
        {
            FactionLore.Remember(w, f, kind, change);
            w.Log(LogEntry.Diplomacy, change < 0 ? $"{DiplomacyRules.Name(w, f.Id)}: забагато вирубаного лісу! Садіть нові дерева." : $"{DiplomacyRules.Name(w, f.Id)} радіє молодому лісу.", bad: change < 0);
        }
        return true;
    }
}
