using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Commands;

/// <summary>
/// Sends some of the settlement's own people to a faction's capital with a gift, a proposal or coins for a
/// peace (factions stage Ф3). They take food for the whole journey and, if told to, weapons.
/// </summary>
public sealed record SendEmbassyCommand(string Faction, EmbassyPurpose Purpose, IReadOnlyList<int> People, string? Resource = null, int Amount = 0, bool Armed = false,
    string? Product = null, int Wanted = 0) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        var w = c.World;
        var people = People.Select(id => w.GetSettler(new SettlerId(id))).OfType<Settler>().ToList();
        if (people.Count != People.Count) { c.Reject(this, PlacementError.NotFound); return; }
        if (EmbassyRules.Check(w, f, Purpose, people, Resource, Amount, Armed, Product, Wanted) is not PlacementError.None and var why) { c.Reject(this, why); return; }

        var near = w.Map.StartPosition;
        foreach (var (food, n) in EmbassyRules.Provisions(w, people, EmbassyRules.DaysAway(w, f, Purpose))!) w.TakeFromStorages(food, n, near);
        if (Amount > 0) w.TakeFromStorages(Resource!, Amount, near);
        if (Armed) w.TakeFromStorages(w.Defs.Diplomacy.Embassy.Weapon, people.Count, near);
        var embassy = new Embassy
        {
            Id = w.Diplomacy.NextEmbassyId++, Faction = f.Id, Purpose = Purpose, People = people.Select(s => s.Id.Value).ToList(),
            Resource = Amount > 0 ? Resource : null, Amount = Amount, Product = Product, Wanted = Wanted, Weapons = Armed ? people.Count : 0, Phase = EmbassyPhase.Gathering,
            Start = w.Day, End = w.Day + 1 + w.Defs.Diplomacy.Embassy.GatherDays, RoadDays = WorldMapRules.DaysToPlayer(w, f.Capital), Place = f.Capital.Position,
        };
        w.Diplomacy.Embassies.Add(embassy);
        foreach (var s in people)
        {
            if (s.Workplace is { } work) w.GetState(work)?.Workers.Remove(s.Id);
            s.Workplace = null;
            s.Embassy = embassy.Id;
            w.AbortPlan(s);
        }
        w.Log(LogEntry.Diplomacy, $"Посольство до «{DiplomacyRules.Name(w, f.Id)}» збирається в дорогу: {string.Join(", ", people.Select(s => s.Name))}.", DiplomacyRules.RoadPlace(w, f.Id));
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Calls an embassy back before it reaches the capital.</summary>
public sealed record RecallEmbassyCommand(int Embassy) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.Diplomacy.Embassies.FirstOrDefault(e => e.Id == Embassy) is not { } e) { c.Reject(this, PlacementError.NotFound); return; }
        if (e.Phase == EmbassyPhase.Gathering) e.Recalled = true; // the system sends them home
        else if (e.Phase == EmbassyPhase.Going) e.Phase = EmbassyPhase.TurningBack;
        else if (e is { Phase: EmbassyPhase.Staying, Campaign: true }) CampaignRules.TurnBack(e); // the siege is raised
        else { c.Reject(this, PlacementError.NotAvailable); return; }
        w.Log(LogEntry.Diplomacy, e.Campaign ? $"Похід на місто {e.Town} відкликано." : $"Посольство до «{DiplomacyRules.Name(w, e.Faction)}» відкликано.");
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Buys the people of a seized embassy free.</summary>
public sealed record RansomEmbassyCommand(int Embassy) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        var w = c.World;
        if (w.Diplomacy.Embassies.FirstOrDefault(e => e.Id == Embassy) is not { } e || w.Diplomacy.Get(e.Faction) is not { } f) { c.Reject(this, PlacementError.NotFound); return; }
        if (e.Phase != EmbassyPhase.Held) { c.Reject(this, PlacementError.NotAvailable); return; }
        var price = EmbassyRules.Ransom(w, e);
        if (price > 0 && !DiplomacyGuard.Pay(c, this, w.Defs.Trade.Currency, price)) return;
        f.Wealth += price;
        e.Phase = EmbassyPhase.TurningBack;
        w.Log(LogEntry.Diplomacy, $"Полонених викуплено за {price} монет, вони йдуть додому.", major: true);
        DiplomacyGuard.Changed(c);
    }
}
