using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Military;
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
            || w.Day - f.LastGuestDay < s.GuestEveryDays || draw >= s.GuestChancePerDay || !w.Buildings.Any()) return false;
        f.LastGuestDay = w.Day;
        w.Diplomacy.Journeys.Add(new Journey
        {
            Faction = f.Id, Kind = PartyKind.Guest, Count = 1, From = f.Capital.Position, To = WorldMapRules.PlayerPlace(w.Defs), ToPlayer = true,
            StartDay = w.Day, ArrivesDay = w.Day + WorldMapRules.DaysToPlayer(w, f.Capital),
        });
        w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} шле вам на поміч свою людину: {guest.Name}.");
        return true;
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
