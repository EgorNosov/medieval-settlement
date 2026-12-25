namespace Settlement.Presentation.Interface;

/// <summary>
/// What a player pastes into a message about a problem: the version, the computer and the map, and nothing
/// that names the player (no paths, no user name). The game itself sends nothing.
/// </summary>
public sealed record ProblemReport
{
    public required string Version { get; init; }
    public required string System { get; init; }
    public required string Video { get; init; }
    public required string Driver { get; init; }
    public required string Window { get; init; }
    public required string Quality { get; init; }
    /// <summary>The game being played, or the one saved last; null when there is none.</summary>
    public PlayedGame? Game { get; init; }

    /// <param name="Saved">Known from the newest save only, so the difficulty is not told.</param>
    public sealed record PlayedGame(ulong Seed, string Day, int People, bool Creative, string Difficulty = "", bool Saved = false);

    public string Text()
    {
        var lines = new List<string>
        {
            $"Гра: Сполох {Version}", $"Система: {System}", $"Відеокарта: {Video}", $"Графіка: {Driver}, якість «{Quality}», вікно {Window}",
        };
        if (Game is { } g)
        {
            var mode = g.Creative ? ", творчість" : g.Difficulty == "" ? "" : $", складність «{g.Difficulty}»";
            lines.Add($"{(g.Saved ? "Останнє збереження" : "Поселення")}: карта {g.Seed}, {g.Day}, мешканців {g.People}{mode}");
        }
        else lines.Add("Поселення: немає");
        return string.Join("\n", lines) + "\n";
    }
}
