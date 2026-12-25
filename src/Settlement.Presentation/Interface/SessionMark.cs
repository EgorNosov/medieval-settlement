namespace Settlement.Presentation.Interface;

/// <summary>
/// Knows whether the game was closed properly last time: a small file lies in the player's folder
/// while the game runs. Found at the start, with the game that wrote it gone, it tells of a crash
/// (or of a computer switched off). A second copy of the game leaves the mark of the first alone.
/// </summary>
public sealed class SessionMark(string folder, int process, Func<int, bool> runs)
{
    private readonly string _file = Path.Combine(folder, "running.txt");
    private bool _ours;

    /// <summary>Marks the start; true when the last session was cut short. A folder that cannot be written means no mark and no report.</summary>
    public bool Begin()
    {
        try
        {
            var left = File.Exists(_file);
            // Our own number may be that of the crashed game: numbers are used again.
            if (left && int.TryParse(File.ReadAllText(_file), out var other) && other != process && runs(other)) return false;
            Directory.CreateDirectory(folder);
            File.WriteAllText(_file, process.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _ours = true;
            return left;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void End()
    {
        if (!_ours) return;
        _ours = false;
        try
        {
            File.Delete(_file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start will ask once for nothing: no harm.
        }
    }

    /// <summary>The log of the session before this one: the newest in the folder but the one being written; null when there is none.</summary>
    public static string? LastLog(string logs, string current)
    {
        try
        {
            return !Directory.Exists(logs) ? null : new DirectoryInfo(logs).GetFiles("*.log")
                .Where(f => !f.Name.Equals(current, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).FirstOrDefault()?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
