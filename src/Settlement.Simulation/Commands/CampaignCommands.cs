using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Population;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Simulation.Commands;

/// <summary>
/// Sends soldiers against a town of a faction at war with the player, with those of the named allies who
/// agree to come (factions stage Ф6). They take food for the whole way and the siege.
/// </summary>
public sealed record SendCampaignCommand(string Faction, string Town, IReadOnlyList<int> People, int SiegeDays, CampaignAim Aim, IReadOnlyList<string> Allies) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (DiplomacyGuard.Faction(c, this, Faction) is not { } f) return;
        var w = c.World;
        var people = People.Select(id => w.GetSettler(new SettlerId(id))).OfType<Settler>().ToList();
        var town = f.Towns.FirstOrDefault(t => t.Name == Town);
        if (people.Count != People.Count || town is null) { c.Reject(this, PlacementError.NotFound); return; }
        if (CampaignRules.Check(w, f, town, people, SiegeDays, Aim) is not PlacementError.None and var why) { c.Reject(this, why); return; }

        // Every ally looks at the others who come: one alone may be afraid, two together are not.
        var asked = Allies.Distinct().Order(StringComparer.Ordinal).Select(w.Diplomacy.Get).OfType<Faction>().Where(a => a != f).ToList();
        double Side(Faction a) => CampaignRules.MenOf(w, a) * w.Defs.Diplomacy.StrengthPerWarrior;
        var (own, wall) = (CampaignRules.Worth(w, people), CampaignRules.Defence(w, f, town, SiegeDays));
        var willing = asked.Where(a => CampaignRules.Refuses(w, a, f, double.MaxValue / 4, wall) == AllyRefusal.None).ToList();
        var forces = willing.Where(a => CampaignRules.Refuses(w, a, f, own + willing.Where(o => o != a).Sum(Side), wall) == AllyRefusal.None).ToList();
        foreach (var a in asked.Except(forces)) w.Log(LogEntry.Diplomacy, $"{DiplomacyRules.Name(w, a.Id)} відмовляється йти у похід.", bad: true);

        foreach (var (food, n) in EmbassyRules.Provisions(w, people, CampaignRules.DaysAway(w, town, SiegeDays))!) w.TakeFromStorages(food, n, w.Map.StartPosition);
        var campaign = new Embassy
        {
            Id = w.Diplomacy.NextEmbassyId++, Faction = f.Id, Purpose = EmbassyPurpose.Assault, People = people.Select(s => s.Id.Value).ToList(), Phase = EmbassyPhase.Gathering,
            Start = w.Day, End = w.Day + 1 + w.Defs.Diplomacy.Embassy.GatherDays, RoadDays = WorldMapRules.DaysToPlayer(w, town), Place = town.Position,
            Town = town.Name, SiegeDays = SiegeDays, Aim = Aim, Allies = forces.Select(a => new AllyForce { Faction = a.Id, Men = CampaignRules.MenOf(w, a) }).ToList(),
        };
        w.Diplomacy.Embassies.Add(campaign);
        foreach (var s in people)
        {
            w.StandDown(s);
            s.Embassy = campaign.Id;
        }
        foreach (var a in forces) DiplomacyRules.ChangeRelation(a, f, w.Defs.Diplomacy.Campaign.AllyAnger);
        w.Log(LogEntry.Diplomacy, $"Похід на місто {town.Name} ({DiplomacyRules.Name(w, f.Id)}): солдатів {people.Count}"
            + string.Concat(campaign.Allies.Select(a => $", {DiplomacyRules.Name(w, a.Faction)} дає воїнів {a.Men}")) + ".", DiplomacyRules.RoadPlace(w, f.Id), major: true);
        DiplomacyGuard.Changed(c);
    }
}

/// <summary>Changes what is wanted of the town while it still stands.</summary>
public sealed record SetCampaignAimCommand(int Campaign, CampaignAim Aim) : IGameCommand
{
    public void Execute(CommandContext c)
    {
        if (c.World.Diplomacy.Embassies.FirstOrDefault(e => e.Id == Campaign && e.Campaign) is not { } e) { c.Reject(this, PlacementError.NotFound); return; }
        if (e.Phase is not (EmbassyPhase.Gathering or EmbassyPhase.Going or EmbassyPhase.Staying)) { c.Reject(this, PlacementError.NotAvailable); return; }
        e.Aim = Aim;
        DiplomacyGuard.Changed(c);
    }
}
