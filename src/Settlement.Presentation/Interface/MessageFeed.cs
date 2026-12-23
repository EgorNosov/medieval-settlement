using Settlement.Core.Geometry;
using Settlement.Simulation.Threats;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>Following what an event was about.</summary>
public static class EventPlaces
{
    /// <summary>Where to look now: raiders and people walk on.</summary>
    public static Vec2 Now(this EventPlace place, GameWorld w)
    {
        if (place.Settler is { } s && w.GetSettler(s) is { } settler) return settler.Position;
        if (place.Raid is { } raid && w.Enemies.Where(e => e.Raid == raid).OrderBy(e => e.Id).FirstOrDefault() is { } enemy) return enemy.Position;
        if (place.Building is { } b && w.GetBuilding(b) is { } building) return building.Position;
        return place.At;
    }
}

/// <summary>What the history has gained since it was last asked (stage R12d).</summary>
public sealed class HistoryReader(GameWorld world)
{
    private long _seen = world.LogSerial;

    /// <summary>New lines, oldest first. A line that only counted up again is new too.</summary>
    public IReadOnlyList<LogEntry> News()
    {
        if (world.LogSerial == _seen) return [];
        var news = new List<LogEntry>();
        for (var i = world.EventLog.Count - 1; i >= 0 && world.EventLog[i].Serial > _seen; i--) news.Add(world.EventLog[i]);
        news.Reverse();
        _seen = world.LogSerial;
        return news;
    }
}

/// <summary>A message on the screen. Equal events become one line with a count.</summary>
public sealed class FeedMessage(int id, string key, string text, bool bad)
{
    public int Id { get; } = id;
    public string Key { get; } = key;
    public string Text { get; internal set; } = text;
    /// <summary>Something to worry about.</summary>
    public bool Bad { get; } = bad;
    public int Count { get; internal set; } = 1;
    public double SecondsLeft { get; internal set; }
    public EventPlace? Place { get; internal set; }
}

/// <summary>
/// The latest events for the player (stage R12c): a few lines, each for a while. Time is real
/// time given by the caller; nothing of this is part of the simulation.
/// </summary>
public sealed class MessageFeed(int lines, double seconds)
{
    private readonly List<FeedMessage> _items = [];
    private int _nextId;

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<FeedMessage> Items => _items;

    /// <summary>
    /// Adds a message. One with the same <paramref name="key"/> still on the screen is counted up,
    /// takes the new words and place and stays for the whole time again (<paramref name="count"/>: the
    /// number is known already). When there is no room the
    /// oldest harmless line goes first.
    /// </summary>
    public void Add(string key, string text, EventPlace? place = null, bool bad = false, int? count = null)
    {
        if (_items.FirstOrDefault(m => m.Key == key) is { } same)
        {
            same.Text = text;
            same.Place = place ?? same.Place;
            same.Count = count ?? same.Count + 1;
            same.SecondsLeft = seconds;
            return;
        }
        while (_items.Count >= lines) _items.Remove(_items.FirstOrDefault(m => !m.Bad) ?? _items[0]);
        _items.Add(new FeedMessage(_nextId++, key, text, bad) { SecondsLeft = seconds, Place = place, Count = count ?? 1 });
    }

    /// <summary>Tells a line of the history. Lines that may share one there share one here.</summary>
    public void Add(LogEntry entry) =>
        Add(entry.Joins ? entry.EventId : entry.EventId + entry.Text, entry.Text, entry.Place, entry.Bad, entry.Joins ? entry.Count : null);

    public void Remove(int id) => _items.RemoveAll(m => m.Id == id);
    public void Clear() => _items.Clear();

    /// <summary>Lets time pass; old messages go.</summary>
    public void Advance(double dt)
    {
        foreach (var m in _items) m.SecondsLeft -= dt;
        _items.RemoveAll(m => m.SecondsLeft <= 0);
    }
}
