using System.Text.Json;

namespace Settlement.Presentation.Interface;

/// <summary>One level of the picture's quality; see data/visuals/graphics.json for what each switch does.</summary>
public sealed record GraphicsLevel(string Id, string Name, double Grass = 1, bool SeasonColours = true, bool PlantShadows = true, bool Silhouettes = true, double MinPixels = 2);

/// <summary>Quality levels the player chooses from (graphics.json, stage R12e), best first.</summary>
public sealed class GraphicsLook(IReadOnlyList<GraphicsLevel> levels)
{
    public const string FileName = "graphics.json";

    public static readonly GraphicsLook Default = new([new GraphicsLevel("high", "висока")]);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public IReadOnlyList<GraphicsLevel> Levels => levels;

    /// <summary>The level by its id; the first one for an unknown id (an older settings file).</summary>
    public GraphicsLevel Level(string? id) => levels.FirstOrDefault(l => l.Id == id) ?? levels[0];

    /// <summary>The level after this one, round and round.</summary>
    public GraphicsLevel After(string? id)
    {
        var at = levels.ToList().IndexOf(Level(id));
        return levels[(at + 1) % levels.Count];
    }

    public static GraphicsLook Parse(string json)
    {
        FileData file;
        try
        {
            file = JsonSerializer.Deserialize<FileData>(json, JsonOptions) ?? throw new InvalidDataException($"{FileName} is empty");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var found = file.Levels ?? [];
        var errors = new List<string>();
        if (found.Length == 0) errors.Add($"{FileName}: needs at least one level");
        foreach (var l in found)
        {
            if (string.IsNullOrEmpty(l.Id) || string.IsNullOrEmpty(l.Name)) errors.Add($"{FileName}: a level needs an id and a name");
            if (l.Grass is < 0 or > 1) errors.Add($"{FileName}: '{l.Id}' needs grass within 0..1");
            if (l.MinPixels is < 0 or > 50) errors.Add($"{FileName}: '{l.Id}' needs minPixels within 0..50");
        }
        if (found.Select(l => l.Id).Distinct().Count() != found.Length) errors.Add($"{FileName}: level ids must differ");
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new GraphicsLook(found);
    }

    private sealed class FileData
    {
        public GraphicsLevel[]? Levels { get; set; }
    }
}
