using Settlement.Core.Geometry;
using Settlement.Simulation.Buildings;
using Settlement.Simulation.Population;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Interface;

/// <summary>Where something happened: a point, and what to follow from there while it still exists.</summary>
public sealed record FeedPlace(Vec2 At, BuildingId? Building = null, SettlerId? Settler = null, int? Raid = null)
{
    /// <summary>Where to look now: raiders and people walk on.</summary>
    public Vec2 Now(GameWorld w)
    {
        if (Settler is { } s && w.GetSettler(s) is { } settler) return settler.Position;
        if (Raid is { } raid && w.Enemies.Where(e => e.Raid == raid).OrderBy(e => e.Id).FirstOrDefault() is { } enemy) return enemy.Position;
        if (Building is { } b && w.GetBuilding(b) is { } building) return building.Position;
        return At;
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
    public FeedPlace? Place { get; internal set; }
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
    /// takes the new words and place and stays for the whole time again. When there is no room the
    /// oldest harmless line goes first.
    /// </summary>
    public void Add(string key, string text, FeedPlace? place = null, bool bad = false)
    {
        if (_items.FirstOrDefault(m => m.Key == key) is { } same)
        {
            same.Text = text;
            same.Place = place ?? same.Place;
            same.Count++;
            same.SecondsLeft = seconds;
            return;
        }
        while (_items.Count >= lines) _items.Remove(_items.FirstOrDefault(m => !m.Bad) ?? _items[0]);
        _items.Add(new FeedMessage(_nextId++, key, text, bad) { SecondsLeft = seconds, Place = place });
    }

    public void Remove(int id) => _items.RemoveAll(m => m.Id == id);
    public void Clear() => _items.Clear();

    /// <summary>Lets time pass; old messages go.</summary>
    public void Advance(double dt)
    {
        foreach (var m in _items) m.SecondsLeft -= dt;
        _items.RemoveAll(m => m.SecondsLeft <= 0);
    }
}
