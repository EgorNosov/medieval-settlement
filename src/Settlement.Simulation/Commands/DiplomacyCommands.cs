using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Commands;

// The player's diplomacy (GDD §9). Rejections: NotFound (no such faction, request or offer),
// NotAvailable (not possible now: wrong stance, too little trust, cooldown), NotEnoughResources.

internal static class DiplomacyGuard
{
    public static Faction? Faction(CommandContext c, IGameCommand command, string id)
    {
        if (c.World.Defs.Diplomacy.Enabled && c.World.Diplomacy.Get(id) is { } f) return f;
        c.Reject(command, PlacementError.NotFound);
        return null;
    }

    public static void Changed(CommandContext c) => c.Events.Publish(new DiplomacyChanged());

    /// <summary>Takes goods from the storages nearest to the start; false (nothing taken) if there is not enough.</summary>
    public static bool Pay(CommandContext c, IGameCommand command, string resource, int amount)
    {
        var w = c.World;
        if (amount <= 0 || !w.Defs.HasResource(resource)) { c.Reject(command, PlacementError.UnknownDefinition); return false; }
        if (!DiplomacyRules.HasGoods(w, resource, amount)) { c.Reject(command, PlacementError.NotEnoughResources); return false; }
        w.TakeFromStorages(resource, amount, w.Map.StartPosition);
        return true;
    }
}

/// <summary>Breaks a treaty (an alliance goes with the trade agreement it rests on): the faction is offended.</summary>
public sealed record BreakTreatyCommand(string Faction, Treaty Treaty) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        var has = Treaty == Treaty.TradeAgreement ? f.TradeAgreement : f.Alliance;
        if (!has) { c.Reject(this, PlacementError.NotAvailable); return; }
        f.Alliance = false;
        if (Treaty == Treaty.TradeAgreement) f.TradeAgreement = false;
        FactionLore.Remember(c.World, f, DeedKind.TreatyBroken, c.World.Defs.Diplomacy.BreakTreatyAttitude);
        FameRules.Tell(c.World, TaleKind.TreatyBroken, f);
        c.World.Log(LogEntry.Diplomacy, $"Ви розірвали {(Treaty == Treaty.TradeAgreement ? "торговий договір" : "союз")}: {DiplomacyRules.Name(c.World, f.Id)}.", major: true);
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Pays a debt back in full; in time, the lender is pleased (Ф4).</summary>
public sealed record RepayLoanCommand(string Faction) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        var w = c.World;
        if (f.Loan is null || f.Stance == Stance.War) { c.Reject(this, PlacementError.NotAvailable); return; }
        var owed = DealRules.Owed(f);
        if (!DiplomacyGuard.Pay(c, this, w.Defs.Trade.Currency, owed)) return;
        var late = DealRules.Overdue(w, f) > 0;
        f.Wealth += owed;
        f.Loan = null;
        FactionLore.Remember(w, f, DeedKind.LoanRepaid, late ? 0 : w.Defs.Diplomacy.Deals.LoanRepaidAttitude);
        if (!late) FameRules.Tell(w, TaleKind.LoanRepaid, f);
        w.Log(LogEntry.Diplomacy, $"Борг повернуто: {DiplomacyRules.Name(w, f.Id)}, {owed} монет.", major: true);
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Gives up a faction's protection; it takes no offence (Ф4).</summary>
public sealed record EndProtectionCommand(string Faction) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        if (!f.Protects) { c.Reject(this, PlacementError.NotAvailable); return; }
        f.Protects = false;
        FactionLore.Remember(c.World, f, DeedKind.ProtectionEnded, 0);
        c.World.Log(LogEntry.Diplomacy, $"Ви відмовилися від захисту: {DiplomacyRules.Name(c.World, f.Id)}.", major: true);
        DiplomacyGuard.Changed(c);
    }
}

public sealed record DeclareWarCommand(string Faction) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        if (f.Stance == Stance.War) { c.Reject(this, PlacementError.NotAvailable); return; }
        DiplomacyRules.DeclareWar(c.World, f, byPlayer: true);
        c.Events.Publish(new WarDeclared(f.Id, ByPlayer: true));
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Asks an ally for help: it sends the aid goods of diplomacy.json (with a cooldown, at some cost of attitude).</summary>
public sealed record AskAidCommand(string Faction) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (!f.Alliance || f.Attitude < d.AidMinAttitude || w.Day - f.LastAidDay < d.AidCooldownDays)
        {
            c.Reject(this, PlacementError.NotAvailable);
            return;
        }
        f.LastAidDay = w.Day;
        FactionLore.Remember(w, f, DeedKind.AskedAid, -d.AidAttitudeCost);
        foreach (var (res, n) in d.AidGoods.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (w.AddToStorages(res, n, w.Map.StartPosition) is > 0 and var lost) w.LogLost(res, lost, w.Map.StartPosition);
        w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, f.Id)} надсилає допомогу: " +
                           string.Join(", ", d.AidGoods.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{w.Defs.Resource(kv.Key).Name} {kv.Value}")) + ".");
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Answers a faction's request: hand over the goods / take its side, or refuse. A tribute may be paid with other goods (<paramref name="Pay"/>) if the faction takes them.</summary>
public sealed record AnswerRequestCommand(int Request, bool Accept, string? Pay = null) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        var d = w.Defs.Diplomacy;
        if (w.Diplomacy.Requests.FirstOrDefault(r => r.Id == Request) is not { } r || w.Diplomacy.Find(r.Faction) is not { } f)
        {
            c.Reject(this, PlacementError.NotFound);
            return;
        }
        var name = DiplomacyRules.Name(w, f.Id);
        if (!Accept)
        {
            if (r.Kind == RequestKind.Tribute) DealRules.RefuseTribute(w, f);
            else if (r.Kind == RequestKind.Refugees) FactionLore.Remember(w, f, DeedKind.RefugeesRefused, d.Deals.RefugeesRefusedAttitude);
            else if (r.Kind != RequestKind.Song) FactionLore.Remember(w, f, DeedKind.RequestRefused, d.RequestRefusedAttitude);
            w.Log(LogEntry.Diplomacy, $"Ви відмовили: {name}.");
        }
        else if (r.Kind == RequestKind.Tribute)
        {
            var (goods, amount) = DealRules.TributeChoices(w, r).FirstOrDefault(x => x.Resource == (Pay ?? r.Resource));
            if (goods is null) { c.Reject(this, PlacementError.NotAvailable); return; }
            if (!DiplomacyGuard.Pay(c, this, goods, amount)) return;
            f.Wealth += amount * (goods == w.Defs.Trade.Currency ? 1 : w.Defs.Resource(goods).Price);
            w.Log(LogEntry.Diplomacy, $"Данину сплачено: {name}, {w.Defs.Resource(goods).Name} {amount}.");
            DealRules.PayTribute(w, f);
        }
        else if (r.Kind == RequestKind.Refugees)
        {
            var human = w.Defs.Factions.First(x => x.Id == f.Id).Race;
            for (var i = 0; i < r.Amount; i++)
            {
                var s = w.AddSettler(human, f.Home);
                for (var n = 0; n < s.Needs.Length; n++) s.Needs[n] = d.Deals.RefugeeNeeds;
                s.Health = d.Deals.RefugeeHealth;
                c.Events.Publish(new SettlerSpawned(s));
                c.Events.Publish(new SettlerArrived(s));
            }
            w.Stats.Arrived(r.Amount);
            FactionLore.Remember(w, f, DeedKind.RefugeesTaken, d.Deals.RefugeesTakenAttitude);
            FameRules.Tell(w, TaleKind.RefugeesTaken, f);
            w.Log(LogEntry.Diplomacy, $"Біженців прийнято, людей: {r.Amount}. {name} дякує вам.", DiplomacyRules.RoadPlace(w, f.Id), major: true);
        }
        else if (r.Kind == RequestKind.Song)
        {
            if (FameRules.Song(w) is not { } tale) { c.Reject(this, PlacementError.NotAvailable); return; }
            if (EmbassyRules.Food(w, d.Fame.BardMeal) is not { } supper) { c.Reject(this, PlacementError.NotEnoughResources); return; }
            foreach (var (food, n) in supper) w.TakeFromStorages(food, n, w.Map.StartPosition);
            tale.Sung = w.Day;
            w.Log(LogEntry.Diplomacy, "Кобзаря нагодовано. Завтра пісню про вашу добру справу знатимуть усюди.", major: true);
        }
        else if (r.Kind == RequestKind.Goods)
        {
            if (!DiplomacyGuard.Pay(c, this, r.Resource!, r.Amount)) return;
            var pay = (int)Math.Floor(w.Defs.Resource(r.Resource!).Price * r.Amount * d.RequestPayShare);
            if (pay > 0 && w.AddToStorages(w.Defs.Trade.Currency, pay, w.Map.StartPosition) is > 0 and var lost) w.LogLost(w.Defs.Trade.Currency, lost, w.Map.StartPosition);
            FactionLore.Remember(w, f, DeedKind.RequestDone, d.RequestDoneAttitude, r.Resource, r.Amount);
            w.Log(LogEntry.Diplomacy, $"Прохання виконано: {name} дякує й платить {pay} монет.");
        }
        else
        {
            FactionLore.Remember(w, f, DeedKind.SupportedUs, d.SupportAttitude, r.Against);
            if (r.Against is { } against && w.Diplomacy.Get(against) is { } enemy) FactionLore.Remember(w, enemy, DeedKind.SupportedEnemy, d.OpposeAttitude, f.Id);
            w.Log(LogEntry.Diplomacy, $"Ви підтримали: {name}" + (r.Against is { } a ? $" проти «{DiplomacyRules.Name(w, a)}»." : "."));
        }
        w.Diplomacy.Requests.Remove(r);
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Accepts or declines a faction's offer (trade agreement, alliance, peace).</summary>
public sealed record AnswerOfferCommand(int Offer, bool Accept) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.Diplomacy.Offers.FirstOrDefault(o => o.Id == Offer) is not { } o || w.Diplomacy.Get(o.Faction) is not { } f)
        {
            c.Reject(this, PlacementError.NotFound);
            return;
        }
        w.Diplomacy.Offers.Remove(o);
        if (Accept)
        {
            switch (o.Kind)
            {
                case OfferKind.Peace when f.Stance == Stance.War:
                    if (o.Tribute > 0 && !DiplomacyGuard.Pay(c, this, w.Defs.Trade.Currency, o.Tribute)) { w.Diplomacy.Offers.Add(o); return; }
                    DiplomacyRules.MakePeace(w, f);
                    c.Events.Publish(new PeaceMade(f.Id));
                    break;
                case OfferKind.TradeAgreement when f.Stance == Stance.Peace:
                    EmbassyRules.Sign(w, f, Treaty.TradeAgreement);
                    break;
                case OfferKind.Alliance when f.Stance == Stance.Peace:
                    f.TradeAgreement = true;
                    EmbassyRules.Sign(w, f, Treaty.Alliance);
                    break;
            }
        }
        else w.Log(LogEntry.Diplomacy, $"Пропозицію відхилено: {DiplomacyRules.Name(w, f.Id)}.");
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>
/// Sends a squad against a faction's party on the map (stage 8). A party of a faction at peace can be
/// attacked only with <paramref name="Confirmed"/>: that is a declaration of war. The party turns into
/// enemies on the next tick and the squad goes for them.
/// </summary>
public sealed record AttackPartyCommand(int Squad, int Party, bool Confirmed = false) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.Squads.GetValueOrDefault(Squad) is null || w.Diplomacy.Parties.FirstOrDefault(p => p.Id == Party) is not { } party
            || w.Diplomacy.Get(party.Faction) is not { } f)
        {
            c.Reject(this, PlacementError.NotFound);
            return;
        }
        if (f.Stance == Stance.Peace)
        {
            if (!Confirmed) { c.Reject(this, PlacementError.NotAvailable); return; }
            DiplomacyRules.DeclareWar(w, f, byPlayer: true);
            c.Events.Publish(new WarDeclared(f.Id, ByPlayer: true));
            DiplomacyGuard.Changed(c);
        }
        party.Hostile = true;
        party.AttackedBySquad = Squad;
    }
}
