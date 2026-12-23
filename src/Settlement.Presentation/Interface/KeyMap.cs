namespace Settlement.Presentation.Interface;

/// <summary>Something a key does, with the key it has at first. Keys are names; what they mean the game knows.</summary>
public sealed record KeyAction(string Id, string Name, string Key);

/// <summary>
/// Which key does what (stage R12e). Every action always has exactly one key and no key does two
/// things: an action that takes another one's key gives its own in exchange.
/// </summary>
/// <param name="reserved">Keys that cannot be given away (Esc, the arrows).</param>
public sealed class KeyMap(IReadOnlyList<KeyAction> actions, IEnumerable<string> reserved)
{
    private readonly HashSet<string> _reserved = new(reserved, StringComparer.Ordinal);
    private readonly Dictionary<string, string> _keys = actions.ToDictionary(a => a.Id, a => a.Key, StringComparer.Ordinal);

    public IReadOnlyList<KeyAction> Actions => actions;

    public string this[string action] => _keys[action];

    public bool IsReserved(string key) => _reserved.Contains(key);

    /// <summary>Gives a key to an action. False when the key is reserved; <paramref name="swapped"/> got the old key.</summary>
    public bool Bind(string action, string key, out KeyAction? swapped)
    {
        swapped = null;
        if (IsReserved(key) || !_keys.TryGetValue(action, out var old)) return false;
        if (old == key) return true;
        swapped = actions.FirstOrDefault(a => _keys[a.Id] == key);
        if (swapped is not null) _keys[swapped.Id] = old;
        _keys[action] = key;
        return true;
    }

    public void Reset()
    {
        foreach (var a in actions) _keys[a.Id] = a.Key;
    }

    /// <summary>What differs from the first keys, for the settings file.</summary>
    public SortedDictionary<string, string> Changes() =>
        new(actions.Where(a => _keys[a.Id] != a.Key).ToDictionary(a => a.Id, a => _keys[a.Id]), StringComparer.Ordinal);

    /// <summary>
    /// Takes the changes of a settings file. Unknown actions and keys are skipped; when the rest
    /// leaves one key with two actions, all keys go back to the first ones.
    /// </summary>
    public void Load(IReadOnlyDictionary<string, string>? changes, Func<string, bool> known)
    {
        Reset();
        if (changes is null) return;
        foreach (var a in actions)
            if (changes.TryGetValue(a.Id, out var key) && !IsReserved(key) && known(key)) _keys[a.Id] = key;
        if (_keys.Values.Distinct(StringComparer.Ordinal).Count() != _keys.Count) Reset();
    }
}
