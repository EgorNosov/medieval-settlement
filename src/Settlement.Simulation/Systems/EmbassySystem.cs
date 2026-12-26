using Settlement.Core.Defs;
using Settlement.Core.Randomness;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Systems;

/// <summary>
/// The player's embassies (factions stage Ф3): they gather at the end of the road, travel for days with
/// what may befall them, speak in the capital, and come home. Draws come from the seed, the embassy and the
/// day of its journey, so a loaded game goes on the same way.
/// </summary>
public sealed class EmbassySystem : ISimulationSystem
{
    public int Interval => 10;

    public void Tick(SimContext c)
    {
        var w = c.World;
        if (w.Diplomacy.Embassies.Count == 0) return;
        var now = c.Tick * c.Dt / w.Defs.Calendar.SecondsPerDay;
        var changed = false;
        foreach (var e in w.Diplomacy.Embassies.ToList())
        {
            if (w.Diplomacy.Find(e.Faction) is not { } f) continue;
            changed |= Step(c, e, f, now);
        }
        if (changed) c.Events.Publish(new DiplomacyChanged());
    }

    private static bool Step(SimContext c, Embassy e, Faction f, double now)
    {
        var w = c.World;
        var s = w.Defs.Diplomacy.Embassy;
        switch (e.Phase)
        {
            case EmbassyPhase.Gathering:
                return Gather(c, e, f, now);
            case EmbassyPhase.Going:
                if (Adventures(c, e, f, now)) return true;
                if (now < e.End) return false;
                Arrive(c, e, f, now);
                return true;
            case EmbassyPhase.Staying:
                if (now < e.End) return false;
                if (e.Campaign && f.Towns.FirstOrDefault(t => t.Name == e.Town) is { } town) TownBattle.Fight(c, e, f, town);
                e.Phase = EmbassyPhase.Returning;
                (e.Start, e.End, e.Rolls) = (now, now + e.RoadDays, 0);
                return true;
            case EmbassyPhase.TurningBack:
                var reached = EmbassyRules.Reached(e, now);
                e.Phase = EmbassyPhase.Returning;
                e.Start = now - (1 - reached) * e.RoadDays;
                e.End = e.Start + e.RoadDays;
                e.Rolls = (int)Math.Floor(now - e.Start);
                return true;
            case EmbassyPhase.Returning:
                if (Adventures(c, e, f, now)) return true;
                if (now < e.End) return false;
                ComeHome(c, e, f);
                if (!e.Victory || e.People.Count == 0) return true;
                w.Diplomacy.FeastUntil = now + w.Defs.Diplomacy.Campaign.FeastDays;
                w.Log(LogEntry.Diplomacy, w.Famine ? "Переможці вдома, та в голод не до свята." : "Переможці вдома! Поселення святкує.", new EventPlace(w.SettlementHeart()), major: true);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whoever has reached the end of the road leaves the local map; when none is left behind they set out.</summary>
    private static bool Gather(SimContext c, Embassy e, Faction f, double now)
    {
        var w = c.World;
        var reach = w.Defs.Diplomacy.Embassy.GatherRadius;
        e.People.RemoveAll(id => w.GetSettler(new SettlerId(id)) is null && w.GetAway(new SettlerId(id)) is null); // died on the way
        var here = e.People.Select(id => w.GetSettler(new SettlerId(id))).OfType<Settler>().ToList();
        var late = e.Recalled || now >= e.End;
        foreach (var s in here.ToList())
        {
            if (s.Position.DistanceTo(f.Home) > reach || s.HasCargo || e.Recalled)
            {
                if (!late) continue;
                s.Embassy = null; // stays at home
                w.AbortPlan(s);
                e.People.Remove(s.Id.Value);
            }
            else
            {
                w.SendAway(s);
                c.Events.Publish(new SettlerDeparted(s.Id));
            }
            here.Remove(s);
        }
        if (here.Count > 0) return false;
        if (e.People.Count == 0 || e.Recalled)
        {
            w.Log(LogEntry.Diplomacy, e.Campaign ? $"Похід на місто {e.Town} не відбувся." : $"Посольство до «{DiplomacyRules.Name(w, f.Id)}» не вирушило.");
            ComeHome(c, e, f, quietly: true);
            return true;
        }
        e.Phase = EmbassyPhase.Going;
        (e.Start, e.End, e.Rolls) = (now, now + e.RoadDays, 0);
        w.Log(LogEntry.Diplomacy, e.Campaign ? $"Військо вирушило на місто {e.Town}, днів дороги: {e.RoadDays}." : $"Посольство до «{DiplomacyRules.Name(w, f.Id)}» вирушило, днів дороги: {e.RoadDays}.");
        return true;
    }

    /// <summary>Once for every day on the road something may happen; true when something did.</summary>
    private static bool Adventures(SimContext c, Embassy e, Faction f, double now)
    {
        if (e.Campaign || now - e.Start < e.Rolls + 0.5) return false; // nobody robs an army; around the middle of each day
        e.Rolls++;
        var w = c.World;
        var s = w.Defs.Diplomacy.Embassy;
        var leg = e.Phase == EmbassyPhase.Going ? 0UL : 1UL;
        var rng = new DeterministicRng(w.Seed ^ ((ulong)e.Id * 0x9FB21C651E98DF25UL) ^ ((ulong)e.Rolls * 0xC2B2AE3D27D4EB4FUL) ^ (leg << 40));
        var (danger, storm, meeting) = (rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
        var to = DiplomacyRules.Name(w, f.Id);
        if (w.ThreatsEnabled && danger < s.RobberyPerDay)
        {
            Robbers(c, e, rng, to);
            return true;
        }
        if (storm < s.StormPerDay)
        {
            e.End += s.StormDelay;
            w.Log(LogEntry.Diplomacy, $"Посольство («{to}») перечікує негоду й запізниться.");
            return true;
        }
        if (meeting >= s.MeetingPerDay) return false;
        // Merchants on the road tell of another faction.
        var others = w.Diplomacy.Factions.Where(o => o != f).ToList();
        if (others.Count == 0) return false;
        var told = others[rng.NextInt(0, others.Count)];
        FactionLore.Learn(w, told);
        w.Log(LogEntry.Diplomacy, $"Посольство («{to}») зустріло купців і дізналося новини: {DiplomacyRules.Name(w, told.Id)}.");
        return true;
    }

    private static void Robbers(SimContext c, Embassy e, DeterministicRng rng, string to)
    {
        var w = c.World;
        var s = w.Defs.Diplomacy.Embassy;
        if (e.Weapons >= e.People.Count && rng.NextDouble() >= s.ArmedRobbery)
        {
            w.Log(LogEntry.Diplomacy, $"Посольство («{to}») відбилося від грабіжників.");
            return;
        }
        var taken = Math.Min(e.Amount, (int)Math.Ceiling(e.Amount * s.RobbedShare));
        e.Amount -= taken;
        var text = $"На посольство («{to}») напали грабіжники!" + (taken > 0 ? $" Забрали: {w.Defs.Resource(e.Resource!).Name} {taken}." : "");
        if (EmbassyRules.People(w, e) is { Count: > 0 } people)
        {
            var hurt = people[rng.NextInt(0, people.Count)];
            hurt.Health -= s.Wound;
            hurt.HarmCause = s.RobberCause;
            if (hurt.Health > 0.05) text += $" Поранено: {hurt.Name}.";
            else
            {
                e.People.Remove(hurt.Id.Value);
                w.RemoveAway(hurt.Id);
                c.Events.Publish(new SettlerDied(hurt.Id, ClanRules.FullName(w, hurt), s.RobberCause, w.Diplomacy.Find(e.Faction)!.Home, w.AgeOf(hurt), hurt.Sex));
            }
        }
        w.Log(LogEntry.Diplomacy, text, bad: true, major: true);
        if (e.People.Count > 0) return;
        w.Diplomacy.Embassies.Remove(e);
        w.Log(LogEntry.Diplomacy, $"Посольство до «{to}» загинуло в дорозі.", bad: true, major: true);
    }

    private static void Arrive(SimContext c, Embassy e, Faction f, double now)
    {
        var w = c.World;
        var name = DiplomacyRules.Name(w, f.Id);
        if (e.Campaign)
        {
            e.Phase = EmbassyPhase.Staying;
            (e.Start, e.End) = (now, now + e.SiegeDays + w.Defs.Diplomacy.Campaign.StormDays);
            w.Log(LogEntry.Diplomacy, e.SiegeDays > 0 ? $"Ваше військо обложило місто {e.Town}: штурм за {e.SiegeDays} дн." : $"Ваше військо йде на штурм: {e.Town}.", major: true);
            return;
        }
        if (f.Stance == Stance.War && e.Purpose != EmbassyPurpose.Peace)
        {
            EmbassyRules.Seize(w, e, f);
            return;
        }
        e.Phase = EmbassyPhase.Staying;
        (e.Start, e.End) = (now, now + EmbassyRules.StayDays(w, e.Purpose));
        var tact = EmbassyRules.Tact(w, EmbassyRules.People(w, e));
        if (e.Purpose == EmbassyPurpose.Peace) MakePeace(c, e, f, tact);
        else if (DealRules.DealOf(e.Purpose) is not null) Deal(w, e, f, tact);
        else
        {
            if (e.Amount > 0)
            {
                var gain = EmbassyRules.Give(w, f, e.Resource!, e.Amount, EmbassyRules.GiftFactor(w, tact));
                w.Log(LogEntry.Diplomacy, $"Посольство вручило дарунок, «{name}»: {w.Defs.Resource(e.Resource!).Name} {e.Amount} (+{gain:0} до ставлення).");
                (e.Resource, e.Amount) = (null, 0);
            }
            if (e.Purpose != EmbassyPurpose.Gift)
            {
                var treaty = e.Purpose == EmbassyPurpose.TradeAgreement ? Treaty.TradeAgreement : Treaty.Alliance;
                if (EmbassyRules.Agrees(w, f, treaty, EmbassyRules.TreatyBonus(w, tact))) EmbassyRules.Sign(w, f, treaty);
                else if (treaty == Treaty.TradeAgreement ? !f.TradeAgreement : !f.Alliance)
                    w.Log(LogEntry.Diplomacy, $"{name} відмовляється від договору: замало довіри.", major: true);
            }
        }
        // They see the capital with their own eyes; at home it becomes known when they are back.
        e.News = FactionLore.Now(w, f);
    }

    /// <summary>The errand is one of the faction's own deals (Ф4). Refused, they bring home what they carried.</summary>
    private static void Deal(GameWorld w, Embassy e, Faction f, double tact)
    {
        var name = DiplomacyRules.Name(w, f.Id);
        var s = w.Defs.Diplomacy.Deals;
        var coins = w.Defs.Trade.Currency;
        if (!DealRules.Agrees(w, f, e.Purpose, EmbassyRules.TreatyBonus(w, tact)))
        {
            w.Log(LogEntry.Diplomacy, $"{name} відмовляє вашому посольству.", bad: true, major: true);
            return;
        }
        switch (e.Purpose)
        {
            case EmbassyPurpose.Fair:
                if (e.Amount == 0) return; // robbed of everything
                var price = DealRules.FairPrice(w, f, e.Resource!, tact);
                var sold = Math.Min(e.Amount, (int)Math.Floor(f.Wealth / price));
                var income = (int)Math.Floor(sold * price + 1e-9);
                f.LastFairDay = w.Day;
                f.Wealth -= income;
                FactionLore.Remember(w, f, DeedKind.Trade, w.Defs.Diplomacy.TradeVisitAttitude);
                w.Log(LogEntry.Diplomacy, $"Ярмарок, {name}: продано {w.Defs.Resource(e.Resource!).Name} {sold} за {income} монет.", major: true);
                (e.Product, e.Unsold) = (e.Resource, e.Amount - sold);
                (e.Resource, e.Amount) = (coins, income);
                break;
            case EmbassyPurpose.Loan:
                var lent = Math.Min(e.Wanted, (int)f.Wealth);
                if (lent < 1) { w.Log(LogEntry.Diplomacy, $"{name}: скарбниця порожня, позичити нічого.", bad: true, major: true); return; }
                f.Wealth -= lent;
                f.Loan = new Loan { Owed = DealRules.Debt(w, lent), Due = w.Day + s.LoanDays };
                (e.Resource, e.Amount) = (coins, lent);
                w.Log(LogEntry.Diplomacy, $"{name} позичає {lent} монет. Повернути {DealRules.Owed(f)} до дня {f.Loan.Due + 1}.", major: true);
                break;
            case EmbassyPurpose.Protection:
                if (!Pay(w, e, f, s.ProtectionPay)) return;
                DealRules.StartProtection(w, f);
                break;
            case EmbassyPurpose.Learn:
                if (!Pay(w, e, f, s.LearnPrice)) return;
                e.Learner = e.People[0];
                w.Log(LogEntry.Diplomacy, $"{name} вчить травництва: {EmbassyRules.People(w, e)[0].Name}.");
                break;
            case EmbassyPurpose.Marriage:
                if (EmbassyRules.People(w, e).FirstOrDefault(x => FamilyRules.MayMarry(w, x)) is not { } single) return;
                if (!Pay(w, e, f, s.MarriagePrice)) return;
                e.Betrothed = single.Id.Value;
                w.Log(LogEntry.Diplomacy, $"{name}: весілля! Пару собі знайшли: {single.Name}.", major: true);
                break;
            case EmbassyPurpose.Truce:
                if (!Pay(w, e, f, s.TrucePrice)) return;
                f.TruceUntil = w.Day + s.TruceDays;
                f.TheftDay = 0;
                FactionLore.Remember(w, f, DeedKind.Truce, 0);
                w.Log(LogEntry.Diplomacy, $"{name} обіцяє не красти й не нападати до дня {f.TruceUntil + 1}.", major: true);
                break;
            case EmbassyPurpose.Atone:
                if (FameRules.Sin(w) is not { } sin || !Pay(w, e, f, w.Defs.Diplomacy.Fame.AtonePrice)) return;
                FameRules.Atone(w, sin);
                w.Log(LogEntry.Diplomacy, $"{name} прийняв пожертву: ченці замовлять за вас слово, і лиха чутка важитиме менше.", major: true);
                break;
            case EmbassyPurpose.Invite:
                if (!Pay(w, e, f, s.InvitePrice)) return;
                DealRules.SendGuest(w, f);
                w.Log(LogEntry.Diplomacy, $"{name} відпускає до вас свою людину: {DiplomacyRules.Def(w, f).Specialist!.Name}.", major: true);
                break;
            case EmbassyPurpose.Order:
                // Robbed on the way they order as much as they can still pay for.
                var made = Math.Min(e.Wanted, (int)Math.Floor(e.Amount / DealRules.OrderPrice(w, e.Product!) + 1e-9));
                if (made < 1) { w.Log(LogEntry.Diplomacy, $"{name}: замало монет для замовлення.", bad: true, major: true); return; }
                f.Wealth += e.Amount;
                (e.Resource, e.Amount) = (e.Product, made);
                w.Log(LogEntry.Diplomacy, $"{name} кує на замовлення: {w.Defs.Resource(e.Product!).Name} {made}.");
                break;
        }
    }

    private static bool Pay(GameWorld w, Embassy e, Faction f, int price)
    {
        if (e.Amount < price)
        {
            w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} хоче {price} монет, а посольство має {e.Amount}.", bad: true, major: true);
            return false;
        }
        e.Amount -= price;
        f.Wealth += price;
        return true;
    }

    private static void MakePeace(SimContext c, Embassy e, Faction f, double tact)
    {
        var w = c.World;
        if (f.Stance == Stance.Peace) return; // made meanwhile: the coins go home
        var price = EmbassyRules.PeacePrice(w, f, tact);
        if (e.Amount < price)
        {
            w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} хоче за мир {price} монет, а посольство має {e.Amount}.", bad: true, major: true);
            return;
        }
        e.Amount -= price;
        f.Wealth += price;
        DiplomacyRules.MakePeace(w, f);
        if (EmbassyRules.People(w, e).OrderByDescending(s => EmbassyRules.Tact(w, s)).ThenBy(s => s.Id.Value).FirstOrDefault() is { } speaker) SkillRules.Did(w, speaker, "peace");
        c.Events.Publish(new PeaceMade(f.Id));
    }

    /// <summary>The bride or the groom comes along and stays: one more settler, kin to the faction.</summary>
    private static void Wed(SimContext c, Faction f, Settler s)
    {
        var w = c.World;
        var kin = w.AddSettler(DiplomacyRules.Def(w, f).Race, f.Home, s.Sex == Sex.Male ? Sex.Female : Sex.Male, w.Defs.Population.Life.KinAge);
        (kin.Spouse, s.Spouse, f.Kin) = (s.Id.Value, kin.Id.Value, kin.Id.Value);
        w.Stats.Arrived(1);
        c.Events.Publish(new SettlerSpawned(kin));
        c.Events.Publish(new SettlerArrived(kin));
        FactionLore.Remember(w, f, DeedKind.Marriage, 0);
        w.Log(LogEntry.Diplomacy, $"Молода пара вдома: {s.Name} і {kin.Name}. Тепер ви родичі: {DiplomacyRules.Name(w, f.Id)}.", new EventPlace(f.Home), major: true);
    }

    private static void ComeHome(SimContext c, Embassy e, Faction f, bool quietly = false)
    {
        var w = c.World;
        var rested = w.Defs.Diplomacy.Embassy.HomecomingNeeds;
        foreach (var id in e.People)
        {
            if (w.BringBack(new SettlerId(id), f.Home) is not { } s) continue;
            if (!quietly) for (var i = 0; i < s.Needs.Length; i++) s.Needs[i] = Math.Max(s.Needs[i], rested); // they ate what they had with them
            if (!quietly && e.News is not null) s.Journeys++; // saw a foreign capital: an experienced envoy
            if (e.Learner == id && !s.Herbalist)
            {
                s.Herbalist = true;
                w.Log(LogEntry.Diplomacy, $"{s.Name} тепер знає трави: хвороби минатимуть швидше.", major: true);
            }
            c.Events.Publish(new SettlerSpawned(s));
            if (e.Betrothed == id && f.Kin is null) Wed(c, f, s);
        }
        foreach (var (resource, n) in e.Loot)
            if (w.AddToStorages(resource, n, w.Map.StartPosition) is > 0 and var over) w.LogLost(resource, over, w.Map.StartPosition);
        foreach (var (resource, n) in new[] { (e.Resource, e.Amount), (e.Product, e.Unsold), (w.Defs.Diplomacy.Embassy.Weapon, e.Weapons) })
            if (n > 0 && w.AddToStorages(resource!, n, w.Map.StartPosition) is > 0 and var lost) w.LogLost(resource!, lost, w.Map.StartPosition);
        if (e.News is { } news && (f.News is null || f.News.Day <= news.Day)) f.News = news;
        w.Diplomacy.Embassies.Remove(e);
        if (!quietly && e.Campaign) w.Log(LogEntry.Diplomacy, $"Військо повернулося з походу на місто {e.Town}: {e.People.Count}.", new EventPlace(f.Home), major: true);
        else if (!quietly) w.Log(LogEntry.Diplomacy, $"Посольство повернулося: {DiplomacyRules.Name(w, f.Id)}." + (e.News is null ? "" : " Привезло свіжі новини."), new EventPlace(f.Home), major: true);
    }
}
