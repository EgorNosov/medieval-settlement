using System.IO;
using Godot;

namespace Settlement.Game.Bridge;

public static class DataPaths
{
    /// <summary>
    /// Locates data/defs. In the editor and when run from the repository it sits next to game/.
    /// TEMP: exported builds look next to the executable; copying data on export is set up in stage 6.
    /// </summary>
    public static string DefsDirectory()
    {
        var candidates = new[]
        {
            Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "data", "defs"),
            Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "data", "defs"),
        };
        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (Directory.Exists(full)) return full;
        }
        return Path.GetFullPath(candidates[0]);
    }
}
