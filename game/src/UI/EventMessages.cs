using Settlement.Core.Defs;
using Settlement.Presentation.Interface;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Diplomacy;
using Settlement.Simulation.Economy;
using Settlement.Simulation.Engine;
using Settlement.Simulation.Farming;
using Settlement.Simulation.Military;
using Settlement.Simulation.Population;
using Settlement.Simulation.Research;
using Settlement.Simulation.Threats;
using Settlement.Simulation.Trade;
using Settlement.Simulation.World;

namespace Settlement.Game.UI;

/// <summary>Words and places of the events that go to the <see cref="MessageFeed"/> (stage R12c).</summary>
public static class EventMessages
{
    /// <summary>Starts telling the events of a game; dispose what it returns to stop.</summary>
    public static List<IDisposable> Subscribe(GameSimulation sim, MessageFeed feed)
    {
        var w = sim.World;
        var events = sim.Events;
        var raids = new Dictionary<string, int>(); // event id → its raid, known just before the event is told
        BuildingId? struck = null;
        string Name(string def) => w.Defs.Building(def).Name;
        FeedPlace? At(BuildingId id) => w.GetBuilding(id) is { } b ? new FeedPlace(b.Position, id) : w.GetRuin(id) is { } r ? new FeedPlace(r.Position, id) : null;
        FeedPlace? Camp(string faction) => w.Outposts.TryGetValue(faction, out var camp) ? new FeedPlace(camp.Center) : null;
        FeedPlace? Raid(int id) => w.Enemies.Where(e => e.Raid == id).OrderBy(e => e.Id).FirstOrDefault() is { } e ? new FeedPlace(e.Position, Raid: id) : null;

        return
        [
            events.Subscribe<RaidArrived>(e =>
            {
                raids[e.EventId] = e.Raid;
                if (w.Defs.Threats.Events.All(x => x.Id != e.EventId)) feed.Add("raid", "Ворожий загін іде на поселення!", Raid(e.Raid), bad: true);
            }),
            events.Subscribe<ThreatStarted>(e =>
            {
                var kind = w.Defs.Threats.Events.First(x => x.Id == e.EventId).Kind;
                if (kind == ThreatKind.Fire) return; // the burning building is told about below
                feed.Add("event:" + e.EventId, e.Text, kind == ThreatKind.Raid && raids.TryGetValue(e.EventId, out var raid) ? Raid(raid) : null, bad: kind != ThreatKind.Migrants);
            }),
            events.Subscribe<RaidEnded>(_ => feed.Add("raid_end", w.EventLog.LastOrDefault()?.Text ?? "Напад відбито")),
            events.Subscribe<LightningStruck>(e =>
            {
                struck = e.Id;
                if (w.GetBuilding(e.Id) is { } b) feed.Add("fire", $"Блискавка підпалила: {Name(b.DefId)}", At(e.Id), bad: true);
            }),
            events.Subscribe<FireStarted>(e =>
            {
                if (struck == e.Id) { struck = null; return; }
                if (w.GetBuilding(e.Id) is { } b) feed.Add("fire", $"Пожежа: {Name(b.DefId)}", At(e.Id), bad: true);
            }),
            events.Subscribe<BuildingDestroyed>(e => feed.Add("destroyed", $"Знищено: {Name(e.DefId)} ({Names.Cause(w, e.Cause)})", At(e.Id), bad: true)),
            events.Subscribe<SettlerDied>(e => feed.Add("died", $"Помер(ла) {e.Name}: {Names.Cause(w, e.Cause)}", new FeedPlace(e.Position), bad: true)),
            events.Subscribe<SettlerFellSick>(e =>
            {
                if (w.GetSettler(e.Id) is { } s) feed.Add("sick", $"Хворіє {s.Name}: {w.Defs.Disease(e.Disease).Name.ToLowerInvariant()}", new FeedPlace(s.Position, Settler: s.Id), bad: true);
            }),
            events.Subscribe<FamineChanged>(e => { if (e.Famine) feed.Add("famine", "Голод! Їжі не вистачає", bad: true); }),
            events.Subscribe<SettlerArrived>(e => feed.Add("arrived", $"Новий мешканець: {e.Settler.Name}", new FeedPlace(e.Settler.Position, Settler: e.Settler.Id))),
            events.Subscribe<SoldierTrained>(e =>
            {
                if (w.GetSettler(e.Settler) is { } s) feed.Add("trained", $"Навчено: {s.Name} ({w.Defs.Unit(e.Unit).Name.ToLowerInvariant()})", new FeedPlace(s.Position, Settler: s.Id));
            }),
            events.Subscribe<BuildingCompleted>(e =>
            {
                // In the creative game everything stands at once: no news.
                if (!w.Creative.Enabled && w.GetBuilding(e.Id) is { } b) feed.Add("built:" + b.DefId, $"Збудовано: {Name(b.DefId)}", At(e.Id));
            }),
            events.Subscribe<BuildingUpgraded>(e =>
            {
                if (!w.Creative.Enabled && w.GetBuilding(e.Id) is { } b) feed.Add("upgraded:" + b.DefId, $"Покращено до рівня {e.Level}: {Name(b.DefId)}", At(e.Id));
            }),
            events.Subscribe<CropRipe>(e => feed.Add("ripe:" + e.Crop, $"Дозріло: {w.Defs.Crop(e.Crop).Name}", At(e.Field))),
            events.Subscribe<CropLost>(e => feed.Add("lost:" + e.Crop, $"Урожай загинув: {w.Defs.Crop(e.Crop).Name}", At(e.Field), bad: true)),
            events.Subscribe<TechResearched>(e => feed.Add("tech", $"Досліджено: {w.Defs.Tech(e.Tech).Name}")),
            events.Subscribe<CaravanSpawned>(e => feed.Add("caravan", "Іде торговий караван", new FeedPlace(e.Caravan.Position, e.Caravan.Post))),
            events.Subscribe<WarDeclared>(e => feed.Add("war:" + e.Faction,
                e.ByPlayer ? $"Війну оголошено: {Names.Faction(w, e.Faction)}" : $"{Names.Faction(w, e.Faction)} оголошує вам війну!", Camp(e.Faction), bad: true)),
            events.Subscribe<PeaceMade>(e => feed.Add("peace:" + e.Faction, $"Мир: {Names.Faction(w, e.Faction)}", Camp(e.Faction))),
            events.Subscribe<RequestReceived>(_ => feed.Add("request", "Нове звернення (Дипломатія)")),
            events.Subscribe<OfferReceived>(_ => feed.Add("offer", "Нова пропозиція (Дипломатія)")),
        ];
    }
}
