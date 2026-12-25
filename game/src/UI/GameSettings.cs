using System;
using System.IO;
using System.Text.Json;
using Godot;
using Settlement.Presentation.Interface;

namespace Settlement.Game.UI;

/// <summary>
/// Player preferences (presentation only, not part of saves): window, interface scale, camera speed
/// autosave interval and how dark the night is. Stored as JSON in user://settings.json.
/// </summary>
public sealed class GameSettings
{
    public static readonly int[] AutosaveChoices = [0, 1, 2, 5];
    public static readonly float[] UiScaleChoices = [1f, 1.25f, 1.5f];
    public static readonly float[] CameraSpeedChoices = [600f, 900f, 1400f];
    /// <summary>How dark the night is compared with light.json (1 = as designed; dawn and dusk change in proportion, the colour stays).</summary>
    public static readonly float[] NightDarknessChoices = [0.6f, 0.8f, 1f, 1.2f, 1.4f];

    /// <summary>Strength of lightning flashes (for those whom flashing light harms or annoys): as designed, soft, none.</summary>
    public static readonly float[] LightningChoices = [1f, 0.35f, 0f];

    /// <summary>Volumes: silent, then in quarters.</summary>
    public static readonly float[] VolumeChoices = [1f, 0.75f, 0.5f, 0.25f, 0f];

    public bool Fullscreen { get; set; }
    /// <summary>Loudness of everything, and of each kind of sound (stage Z1).</summary>
    public float Volume { get; set; } = 1f;
    public float VolumeNature { get; set; } = 1f;
    public float VolumeSettlement { get; set; } = 1f;
    public float VolumeEvents { get; set; } = 1f;
    public float VolumeInterface { get; set; } = 1f;
    /// <summary>Autosave every N game days; 0 = off.</summary>
    public int AutosaveDays { get; set; } = 1;
    public float UiScale { get; set; } = 1f;
    public float CameraSpeed { get; set; } = 900f;
    public float NightDarkness { get; set; } = 1f;
    public float LightningFlash { get; set; } = 1f;
    /// <summary>The selected building opens to show its room (stage R11b).</summary>
    public bool Interiors { get; set; } = true;
    /// <summary>The small map in the corner (stage R12d).</summary>
    public bool Minimap { get; set; } = true;
    /// <summary>The camera turns to raids and fires by itself.</summary>
    public bool FollowAlarms { get; set; }
    /// <summary>Id of the picture's quality level (graphics.json); an unknown one means the best.</summary>
    public string Quality { get; set; } = "";
    /// <summary>Keys the player changed, by action.</summary>
    public SortedDictionary<string, string> Keys { get; set; } = [];
    /// <summary>Remembered views of the maps.</summary>
    public List<MapBookmarks> Bookmarks { get; set; } = [];
    /// <summary>Written to disk on change (false for the autotest, which must not touch the player's settings).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Persistent { get; set; }

    private static string FilePath => ProjectSettings.GlobalizePath("user://settings.json");

    public static GameSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(FilePath)) is { } saved)
                return saved.Sanitized();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            GD.PushWarning("Settings file ignored: " + ex.Message);
        }
        return new GameSettings { Persistent = true };
    }

    public void Save()
    {
        if (!Persistent) return;
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException ex)
        {
            GD.PushWarning("Settings not saved: " + ex.Message);
        }
    }

    private GameSettings Sanitized()
    {
        if (Array.IndexOf(AutosaveChoices, AutosaveDays) < 0) AutosaveDays = 1;
        if (Array.IndexOf(UiScaleChoices, UiScale) < 0) UiScale = 1f;
        if (Array.IndexOf(CameraSpeedChoices, CameraSpeed) < 0) CameraSpeed = 900f;
        if (Array.IndexOf(NightDarknessChoices, NightDarkness) < 0) NightDarkness = 1f;
        if (Array.IndexOf(LightningChoices, LightningFlash) < 0) LightningFlash = 1f;
        (Volume, VolumeNature, VolumeSettlement) = (Known(Volume), Known(VolumeNature), Known(VolumeSettlement));
        (VolumeEvents, VolumeInterface) = (Known(VolumeEvents), Known(VolumeInterface));
        Quality ??= "";
        Keys ??= [];
        Bookmarks = [.. (Bookmarks ?? []).Where(m => m?.Places is not null)];
        Persistent = true;
        return this;
    }

    private static float Known(float volume) => Array.IndexOf(VolumeChoices, volume) < 0 ? 1f : volume;

    /// <summary>The next value in a list of choices, wrapping around.</summary>
    public static T Next<T>(T[] choices, T current)
    {
        var i = Array.IndexOf(choices, current);
        return choices[(i + 1) % choices.Length];
    }
}
