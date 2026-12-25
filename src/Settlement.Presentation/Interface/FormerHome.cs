namespace Settlement.Presentation.Interface;

/// <summary>
/// The game was called Medieval Settlement once, and the engine kept its files in a folder of that name.
/// The villages and settings left there are copied into the folder of the new name; the old ones stay.
/// </summary>
public static class FormerHome
{
    private const string Saves = "saves", Settings = "settings.json";

    /// <summary>Copies what is there unless the new folder has saves or settings of its own; true when something was brought.</summary>
    public static bool Bring(string former, string home)
    {
        try
        {
            if (!Directory.Exists(former) || Directory.Exists(Path.Combine(home, Saves)) || File.Exists(Path.Combine(home, Settings))) return false;
            var saves = Path.Combine(former, Saves);
            var files = Directory.Exists(saves) ? Directory.GetFiles(saves) : [];
            var settings = Path.Combine(former, Settings);
            if (files.Length == 0 && !File.Exists(settings)) return false;
            if (files.Length > 0)
            {
                // Under another name first: a copy cut short must not pass for the whole.
                var part = Path.Combine(home, Saves + ".part");
                Directory.CreateDirectory(part);
                foreach (var file in files) File.Copy(file, Path.Combine(part, Path.GetFileName(file)), true);
                Directory.Move(part, Path.Combine(home, Saves));
            }
            Directory.CreateDirectory(home);
            if (File.Exists(settings)) File.Copy(settings, Path.Combine(home, Settings));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // the old files are where they were
        }
    }
}
