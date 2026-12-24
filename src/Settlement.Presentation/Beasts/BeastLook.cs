using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Core.Geometry;
using Settlement.Presentation.Colour;
using Settlement.Presentation.Noise;
using Settlement.Presentation.People;
using Settlement.Simulation.Military;
using Settlement.Simulation.World;

namespace Settlement.Presentation.Beasts;

/// <summary>
/// One pose (degrees; see beasts.json). Legs of a beast on four: front left, front right, hind left, hind
/// right; of a giant: left arm, right arm, left leg, right leg. Grip: where its weapon points, from straight down.
/// </summary>
public sealed record BeastPose(IReadOnlyList<double> Legs, IReadOnlyList<double> Bend, double Pitch, double Head, double Jaw, double Tail, double Bob, double Reach, double Grip);

public sealed record BeastAnimation(string Name, double Stride, double Fps, IReadOnlyList<BeastPose> Frames);

/// <summary>How a beast's body is put together.</summary>
public enum BeastShape { Quadruped, Giant }

/// <summary>How one kind of beast is built and coloured. Weapons: what it may carry (one of them each), empty = nothing.</summary>
public sealed record BeastLook(string Id, int Index, BeastShape Shape, double Height, double Length, double Girth, double Radius, double SizeJitter,
    Rgb Fur, Rgb Back, Rgb Belly, Rgb Nose, Rgb Eyes, Rgb Mouth, IReadOnlyList<Rgb> Coats, IReadOnlyList<string> Weapons, bool EyesGlow, IReadOnlyList<BeastAnimation> Animations)
{
    /// <summary>Different bodies painted: one per weapon.</summary>
    public int Variants => Math.Max(1, Weapons.Count);

    public int AnimationIndex(string name)
    {
        for (var i = 0; i < Animations.Count; i++) if (Animations[i].Name == name) return i;
        return -1;
    }
}

/// <summary>One beast: its kind, coat, size against the kind's, phase of its steps and which weapon it carries.</summary>
public sealed record BeastFigure(BeastLook Look, Rgb Coat, double Size, double Phase, int Variant);

/// <summary>How beasts are drawn (data/visuals/beasts.json). Looks only: the simulation never reads it.</summary>
public sealed class BeastLooks
{
    public const string FileName = "beasts.json";
    /// <summary>Beasts are long: they turn by eighths of a circle, not by quarters like people.</summary>
    public const int Facings = 8;
    /// <summary>What every beast can do ("run" is optional); "strike" has the three frames of a blow.</summary>
    public static readonly IReadOnlyList<string> Required = ["idle", "walk", "strike"];
    /// <summary>What a giant may carry.</summary>
    public static readonly IReadOnlyList<string> WeaponKinds = ["tree", "rock"];

    private readonly Dictionary<string, BeastLook> _byId;

    private BeastLooks(int spriteScale, int supersample, IReadOnlyList<BeastLook> beasts)
    {
        SpriteScale = spriteScale;
        Supersample = supersample;
        Beasts = beasts;
        _byId = beasts.ToDictionary(b => b.Id);
    }

    public int SpriteScale { get; }
    public int Supersample { get; }
    public IReadOnlyList<BeastLook> Beasts { get; }
    public BeastLook? Beast(string enemy) => _byId.GetValueOrDefault(enemy);

    /// <summary>The beast an enemy is drawn as (coat and size from the seed and its id); null for people and monsters.</summary>
    public BeastFigure? For(GameWorld w, Enemy e) => Beast(e.DefId) is { } kind ? Figure(kind, w.Seed, EnemyLooks.Key(e.Id)) : null;

    public static BeastFigure Figure(BeastLook kind, ulong seed, long key)
    {
        double Roll(int salt) => LatticeHash.Unit(key, salt, seed ^ 0xBEA5_7000_0000_0B2FUL);
        return new(kind, kind.Coats[Math.Min(kind.Coats.Count - 1, (int)(Roll(0) * kind.Coats.Count))], 1 + (Roll(1) * 2 - 1) * kind.SizeJitter, Roll(2),
            Math.Min(kind.Variants - 1, (int)(Roll(3) * kind.Variants)));
    }

    /// <summary>What the beast is seen doing: striking, running down its prey, walking or standing.</summary>
    public static string Action(BeastLook look, Enemy e) => EnemyLooks.IsMoving(e)
        ? look.AnimationIndex("run") >= 0 && (e.TargetSettler is not null || e.Leaving) ? "run" : "walk"
        : EnemyLooks.IsFighting(e) ? "strike" : "idle";

    /// <summary>Eighth of a circle a ground direction points to; keeps <paramref name="current"/> for one too short to tell.</summary>
    public static int FacingOf(Vec2 direction, int current)
    {
        if (direction.Length < 1e-4) return current;
        var eighth = (int)Math.Round(Math.Atan2(direction.Y, direction.X) / (Math.PI / 4));
        return ((eighth % Facings) + Facings) % Facings;
    }

    public static BeastLooks LoadFromFile(string path, DefDatabase defs) => Parse(File.ReadAllText(path), defs);

    public static BeastLooks Parse(string json, DefDatabase defs)
    {
        FileData file;
        try
        {
            file = JsonSerializer.Deserialize<FileData>(json, JsonOptions) ?? new FileData();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var errors = new List<string>();
        if (file.SpriteScale is < 1 or > 8) errors.Add($"{FileName}: spriteScale must be 1..8");
        if (file.Supersample is < 1 or > 4) errors.Add($"{FileName}: supersample must be 1..4");
        var beasts = new List<BeastLook>();
        foreach (var (id, b) in file.Beasts ?? [])
        {
            var where = $"{FileName}: '{id}'";
            Rgb Colour(string? hex)
            {
                try { return Rgb.Parse(hex ?? ""); }
                catch (Exception e) when (e is FormatException or ArgumentException) { errors.Add($"{where}: bad colour '{hex}'"); return Rgb.White; }
            }
            if (defs.Threats.Enemies.All(e => e.Id != id)) errors.Add($"{where} is not in threats.json");
            if (b.Height is < 0.2 or > 4 || b.Length is < 0.2 or > 6 || b.Girth <= 0 || b.Girth > b.Height || b.Radius <= 0) errors.Add($"{where}: impossible size");
            if (b.SizeJitter is < 0 or > 0.3) errors.Add($"{where}: sizeJitter must be 0..0.3");
            if (b.Coats is not { Count: > 0 }) errors.Add($"{where}: needs at least one coat");
            var animations = new List<BeastAnimation>();
            foreach (var (name, a) in b.Animations ?? [])
            {
                if (a.Frames is not { Count: > 0 }) { errors.Add($"{where}: animation '{name}' has no frames"); continue; }
                if (a.Frames.Any(f => f.Legs?.Count != 4 || f.Bend is { Count: not 4 })) { errors.Add($"{where}: animation '{name}' needs four legs in every frame"); continue; }
                if (a.Stride < 0 || a.Fps < 0) errors.Add($"{where}: animation '{name}' has a negative speed");
                animations.Add(new(name, a.Stride, a.Fps, [.. a.Frames.Select(f => new BeastPose(f.Legs!, f.Bend ?? [0, 0, 0, 0], f.Pitch, f.Head, f.Jaw, f.Tail, f.Bob, f.Reach, f.Grip))]));
            }
            foreach (var weapon in b.Weapons ?? [])
                if (!WeaponKinds.Contains(weapon)) errors.Add($"{where}: unknown weapon '{weapon}'");
            foreach (var name in Required)
                if (animations.All(a => a.Name != name)) errors.Add($"{where}: animation '{name}' is required");
            beasts.Add(new(id, beasts.Count, b.Shape, b.Height, b.Length, b.Girth, b.Radius, b.SizeJitter, Colour(b.Fur), Colour(b.Back), Colour(b.Belly),
                Colour(b.Nose), Colour(b.Eyes), Colour(b.Mouth), [.. (b.Coats ?? []).Select(Colour)], b.Weapons ?? [], b.EyesGlow, animations));
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        return new BeastLooks(file.SpriteScale, file.Supersample, beasts);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed class FileData
    {
        public int SpriteScale { get; set; } = 4;
        public int Supersample { get; set; } = 3;
        public Dictionary<string, BeastData>? Beasts { get; set; }
    }

    private sealed class BeastData
    {
        public double Height { get; set; }
        public double Length { get; set; }
        public double Girth { get; set; }
        public double Radius { get; set; }
        public double SizeJitter { get; set; }
        public string? Fur { get; set; }
        public string? Back { get; set; }
        public string? Belly { get; set; }
        public string? Nose { get; set; }
        public string? Eyes { get; set; }
        public string? Mouth { get; set; }
        public List<string>? Coats { get; set; }
        public BeastShape Shape { get; set; }
        public List<string>? Weapons { get; set; }
        public bool EyesGlow { get; set; }
        public Dictionary<string, AnimData>? Animations { get; set; }
    }

    private sealed class AnimData
    {
        public double Stride { get; set; }
        public double Fps { get; set; }
        public List<PoseData>? Frames { get; set; }
    }

    private sealed class PoseData
    {
        public List<double>? Legs { get; set; }
        public List<double>? Bend { get; set; }
        public double Pitch { get; set; }
        public double Head { get; set; }
        public double Jaw { get; set; }
        public double Tail { get; set; }
        public double Bob { get; set; }
        public double Reach { get; set; }
        public double Grip { get; set; }
    }
}
