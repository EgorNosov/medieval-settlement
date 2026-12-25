using System.IO;
using Godot;

namespace Settlement.Game.Bridge;

public static class DataPaths
{
    /// <summary>
    /// Locates data/defs. In the editor and when run from the repository it sits next to game/.
    /// TEMP: exported builds look next to the executable; copying data on export is set up in stage 6.
    /// </summary>
    public static string DefsDirectory() => DataDirectory("defs");

    /// <summary>Locates data/visuals (how things look), next to data/defs.</summary>
    public static string VisualsDirectory() => DataDirectory("visuals");

    /// <summary>Locates data/sounds (recordings, see SOURCES.md there).</summary>
    public static string SoundsDirectory() => DataDirectory("sounds");

    private static string DataDirectory(string name)
    {
        var candidates = new[]
        {
            Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "data", name),
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "data", name),
        };
        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (Directory.Exists(full)) return full;
        }
        return Path.GetFullPath(candidates[0]);
    }
}
