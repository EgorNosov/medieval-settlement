using System.Text.Json;
using Settlement.Core.Defs;

namespace Settlement.Presentation.Sound;

/// <summary>What the player sets the volume of.</summary>
public enum SoundGroup { Nature, Settlement, Events, Interface }

/// <summary>One sound of sound.json; the file explains the numbers.</summary>
public sealed record SoundDef(string Id, SoundGroup Group, IReadOnlyList<string> Files, string? Synth, bool Loop, double Volume, double Reach, int Most, double Pitch, double Spread, double Gap)
{
    /// <summary>Recordings to draw from (one for a sound the game makes itself).</summary>
    public int Variants => Math.Max(1, Files.Count);
}

/// <summary>A tool lands in this frame of an animation and sounds so.</summary>
public sealed record BlowRule(string Anim, IReadOnlyList<string> Buildings, int Frame, string Sound);

/// <summary>Everything about sound from data/visuals/sound.json (stage Z1); silence without the file.</summary>
public sealed class SoundLook
{
    public const string FileName = "sound.json";

    public static readonly SoundLook Silent = new();

    private readonly Dictionary<string, SoundDef> _byId = new(StringComparer.Ordinal);

    /// <summary>All sounds, in file order.</summary>
    public IReadOnlyList<SoundDef> Sounds { get; private init; } = [];
    public IReadOnlyList<BlowRule> Blows { get; private init; } = [];
    public double Fade { get; private init; } = 0.7;
    public int Voices { get; private init; } = 24;
    public double Paused { get; private init; } = 0.5;
    public (double Gone, double Full) Near { get; private init; } = (0.3, 0.85);
    public double Indoors { get; private init; } = 0.7;
    public double CrowdOf { get; private init; } = 14;
    public IReadOnlyList<string> LoudHouses { get; private init; } = [];
    public IReadOnlyList<string> Mills { get; private init; } = [];
    public (double Delay, double Strength) Bolt { get; private init; } = (0.5, 1);
    public (double Delay, double Strength) Cloud { get; private init; } = (2, 0.5);

    public SoundDef? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>The blow of a worker in this animation at this building; null = a quiet work.</summary>
    public BlowRule? Blow(string anim, string? building)
    {
        foreach (var b in Blows)
            if (b.Anim == anim && (b.Buildings.Count == 0 || building is not null && b.Buildings.Contains(building))) return b;
        return null;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static SoundLook Parse(string json, DefDatabase defs)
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
        var errors = new List<string>();
        void Check(bool ok, string what) { if (!ok) errors.Add($"{FileName}: {what}"); }
        (double, double) Pair(double[]? v, string what, (double, double) fallback)
        {
            if (v is null) return fallback;
            Check(v.Length == 2 && v.All(x => x >= 0), $"{what} must be two numbers of 0 or more");
            return v.Length == 2 ? (v[0], v[1]) : fallback;
        }

        var sounds = new List<SoundDef>();
        foreach (var (id, s) in file.Sounds ?? [])
        {
            Check(Enum.TryParse<SoundGroup>(s.Group, true, out var group), $"'{id}' names unknown group '{s.Group}'");
            Check((s.Files is { Length: > 0 }) != (s.Synth is not null), $"'{id}' needs either files or a synth");
            Check(s.Synth is null || SoundSynth.Names.Contains(s.Synth), $"'{id}' names unknown synth '{s.Synth}'");
            Check(s.Files is null || s.Files.All(f => f.Length > 0 && f.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')), $"'{id}' has a bad file name");
            Check(!s.Loop || (s.Files?.Length ?? 1) == 1, $"'{id}' lasts, so it has one file");
            Check(s.Volume is >= 0 and <= 1 && s.Reach >= 0 && s.Most >= 1 && s.Gap >= 0, $"'{id}' needs volume 0..1, reach and gap of 0 or more, most of 1 or more");
            Check(s.Pitch is >= 0 and <= 0.5 && s.Spread is >= 0 and <= 1, $"'{id}' needs pitch 0..0.5 and spread 0..1");
            sounds.Add(new SoundDef(id, group, s.Files ?? [], s.Synth, s.Loop, s.Volume, s.Reach, s.Most, s.Pitch, s.Spread, s.Gap));
        }
        var ids = sounds.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var buildings = defs.Buildings.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var blows = new List<BlowRule>();
        foreach (var b in file.Blows ?? [])
        {
            Check(b.Sound is not null && ids.Contains(b.Sound), $"a blow names unknown sound '{b.Sound}'");
            Check(!string.IsNullOrEmpty(b.Anim) && b.Frame >= 0, "a blow needs an animation and a frame");
            foreach (var id in b.Buildings ?? []) Check(buildings.Contains(id), $"a blow names unknown building '{id}'");
            blows.Add(new BlowRule(b.Anim ?? "", b.Buildings ?? [], b.Frame, b.Sound ?? ""));
        }
        foreach (var id in (file.LoudHouses ?? []).Concat(file.Mills ?? [])) Check(buildings.Contains(id), $"unknown building '{id}'");
        var near = Pair(file.Near, "near", (0.3, 0.85));
        Check(near.Item1 < near.Item2, "near must grow");
        Check(file.Fade > 0 && file.Voices >= 1 && file.Paused is >= 0 and <= 1 && file.Indoors is >= 0 and <= 1 && file.CrowdOf > 0,
            "needs fade and crowdOf above 0, voices of 1 or more, paused and indoors within 0..1");
        var look = new SoundLook
        {
            Sounds = sounds, Blows = blows, Fade = file.Fade, Voices = file.Voices, Paused = file.Paused, Near = near, Indoors = file.Indoors, CrowdOf = file.CrowdOf,
            LoudHouses = file.LoudHouses ?? [], Mills = file.Mills ?? [],
            Bolt = Pair(file.Thunder?.Bolt, "thunder.bolt", (0.5, 1)), Cloud = Pair(file.Thunder?.Cloud, "thunder.cloud", (2, 0.5)),
        };
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        foreach (var s in sounds) look._byId[s.Id] = s;
        return look;
    }

    private sealed class FileData
    {
        public double Fade { get; set; } = 0.7;
        public int Voices { get; set; } = 24;
        public double Paused { get; set; } = 0.5;
        public double[]? Near { get; set; }
        public Dictionary<string, SoundData>? Sounds { get; set; }
        public BlowData[]? Blows { get; set; }
        public double Indoors { get; set; } = 0.7;
        public double CrowdOf { get; set; } = 14;
        public string[]? LoudHouses { get; set; }
        public string[]? Mills { get; set; }
        public ThunderData? Thunder { get; set; }
    }

    private sealed class SoundData
    {
        public string? Group { get; set; }
        public string[]? Files { get; set; }
        public string? Synth { get; set; }
        public bool Loop { get; set; }
        public double Volume { get; set; } = 1;
        public double Reach { get; set; }
        public int Most { get; set; } = 1;
        public double Pitch { get; set; }
        public double Spread { get; set; }
        public double Gap { get; set; }
    }

    private sealed class BlowData
    {
        public string? Anim { get; set; }
        public string[]? Buildings { get; set; }
        public int Frame { get; set; }
        public string? Sound { get; set; }
    }

    private sealed class ThunderData
    {
        public double[]? Bolt { get; set; }
        public double[]? Cloud { get; set; }
    }
}
