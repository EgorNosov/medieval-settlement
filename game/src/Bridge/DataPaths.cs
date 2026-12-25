using System.IO;
using Godot;

namespace Settlement.Game.Bridge;

public static class DataPaths
{
    /// <summary>
    /// Locates data/defs. In the editor and when run from the repository it sits next to game/.
    /// A released game has them beside its executable: tools/release/build.sh puts them there.
    /// </summary>
    public static string DefsDirectory() => DataDirectory("defs");

    /// <summary>Locates data/visuals (how things look), next to data/defs.</summary>
    public static string VisualsDirectory() => DataDirectory("visuals");

    /// <summary>Locates data/sounds (recordings, see SOURCES.md there).</summary>
    public static string SoundsDirectory() => DataDirectory("sounds");

    private static string DataDirectory(string name)
    {
        var beside = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "data", name);
        // "template" = a released build: there res:// is no folder, and a "../data" of somebody else must not be taken.
        if (OS.HasFeature("template")) return Path.GetFullPath(beside);
        string[] candidates = [Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "data", name), beside];
        foreach (var c in candidates)
        {
            var full = Path.GetFullPath(c);
            if (Directory.Exists(full)) return full;
        }
        return Path.GetFullPath(candidates[0]);
    }
}
