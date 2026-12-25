using System.Text.Json;
using Settlement.Core.Defs;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Interface;

/// <summary>Colours of the interface (interface.json "colours").</summary>
public sealed record InterfaceColours(Rgb Ink, Rgb Faint, Rgb Paper, Rgb PaperStain, Rgb Wood, Rgb WoodText, Rgb Accent, Rgb Good, Rgb Bad, Rgb Scarce);

/// <summary>A need whose goods are marked in the top bar when they last fewer days than this.</summary>
/// <param name="Seasons">Season indices in which the rule holds; empty = always.</param>
public sealed record ScarceRule(string Need, double Days, IReadOnlyList<int> Seasons);

/// <summary>Look of the interface from data/visuals/interface.json (stage R12b); built-in defaults without the file.</summary>
public sealed record InterfaceLook(InterfaceColours Colours, double Night, int ResourceIcon, int BuildingIcon, IReadOnlyList<ScarceRule> Scarce)
{
    public const string FileName = "interface.json";

    /// <summary>Days in a row a stock must grow or shrink to get an arrow.</summary>
    public int TrendDays { get; init; } = 3;
    /// <summary>Messages of events shown at once.</summary>
    public int FeedLines { get; init; } = 4;
    /// <summary>Real seconds a message stays.</summary>
    public double FeedSeconds { get; init; } = 14;
    /// <summary>Width of the small map, pixels at 100 % interface scale.</summary>
    public int MinimapWidth { get; init; } = 250;
    /// <summary>Below this camera zoom bars and small captions go and near marks gather.</summary>
    public double FarZoom { get; init; } = 0.6;
    /// <summary>Marks nearer than this on the screen become one with a number.</summary>
    public double ClusterPixels { get; init; } = 60;
    /// <summary>Least real seconds between two turns of the camera to an alarm.</summary>
    public double AlarmSeconds { get; init; } = 20;

    /// <summary>Names of the years, the weightiest first, and the name of a year with nothing to tell.</summary>
    public IReadOnlyList<YearNameRule> YearNames { get; init; } = [];
    public string QuietYear { get; init; } = "Тихий рік";
    /// <summary>What grows around a faction's towns on the world map (faction id → landmark); others stand in open country.</summary>
    public IReadOnlyDictionary<string, Landmark> Lands { get; init; } = new Dictionary<string, Landmark>();
    /// <summary>The village behind the main menu.</summary>
    public MenuLook Menu { get; init; } = MenuLook.None;
    /// <summary>How the camera walks by itself in the show.</summary>
    public ShowRules Show { get; init; } = ShowRules.Default;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static readonly InterfaceLook Default = new(new InterfaceColours(
        Rgb.Parse("#35251a"), Rgb.Parse("#6a5536"), Rgb.Parse("#e3d2a8"), Rgb.Parse("#c9b07c"), Rgb.Parse("#6f4d30"), Rgb.Parse("#f4e8cb"),
        Rgb.Parse("#e0a93a"), Rgb.Parse("#4c6b2a"), Rgb.Parse("#a52f1e"), Rgb.Parse("#e0896c")), 0.74, 24, 48, []);

    public static InterfaceLook Parse(string json, DefDatabase defs)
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
        var d = Default.Colours;
        var c = file.Colours ?? new Dictionary<string, string>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        Rgb Colour(string key, Rgb fallback)
        {
            known.Add(key);
            if (!c.TryGetValue(key, out var hex)) return fallback;
            if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
            errors.Add($"{FileName}: colour '{key}' needs #rrggbb");
            return fallback;
        }
        var colours = new InterfaceColours(Colour("ink", d.Ink), Colour("faint", d.Faint), Colour("paper", d.Paper), Colour("paperStain", d.PaperStain),
            Colour("wood", d.Wood), Colour("woodText", d.WoodText), Colour("accent", d.Accent), Colour("good", d.Good), Colour("bad", d.Bad), Colour("scarce", d.Scarce));
        foreach (var key in c.Keys.Where(k => !known.Contains(k)).Order(StringComparer.Ordinal)) errors.Add($"{FileName}: unknown colour '{key}'");

        var night = file.Night ?? Default.Night;
        if (night is < 0.3 or > 1) errors.Add($"{FileName}: night must be within 0.3..1");
        var (resource, building) = (file.ResourceIcon ?? Default.ResourceIcon, file.BuildingIcon ?? Default.BuildingIcon);
        if (resource is < 8 or > 128 || building is < 8 or > 256) errors.Add($"{FileName}: icons must be 8..128 (resources) and 8..256 (buildings) pixels");

        var rules = new List<ScarceRule>();
        foreach (var r in file.Scarce ?? [])
        {
            if (defs.Needs.All(n => n.Id != r.Need)) { errors.Add($"{FileName}: scarce rule for unknown need '{r.Need}'"); continue; }
            if (r.Days <= 0) errors.Add($"{FileName}: scarce '{r.Need}' needs days > 0");
            var seasons = new List<int>();
            foreach (var id in r.Seasons ?? [])
            {
                var at = defs.Seasons.ToList().FindIndex(s => s.Id == id);
                if (at < 0) errors.Add($"{FileName}: scarce '{r.Need}' names unknown season '{id}'");
                else seasons.Add(at);
            }
            rules.Add(new ScarceRule(r.Need!, r.Days, seasons));
        }
        var trend = file.TrendDays ?? Default.TrendDays;
        if (trend < 1) errors.Add($"{FileName}: trendDays must be at least 1");
        var (lines, seconds) = (file.Feed?.Lines ?? Default.FeedLines, file.Feed?.Seconds ?? Default.FeedSeconds);
        if (lines is < 1 or > 10 || seconds <= 0) errors.Add($"{FileName}: feed needs 1..10 lines and seconds > 0");
        var m = file.Map ?? new MapData();
        var (mini, far, cluster, alarm) = (m.Minimap ?? Default.MinimapWidth, m.FarZoom ?? Default.FarZoom, m.ClusterPixels ?? Default.ClusterPixels, m.AlarmSeconds ?? Default.AlarmSeconds);
        if (mini is < 100 or > 600 || far < 0 || cluster < 0 || alarm < 0) errors.Add($"{FileName}: map needs minimap 100..600 and no negative numbers");
        var names = new List<YearNameRule>();
        foreach (var n in file.Years?.Names ?? [])
        {
            if (string.IsNullOrWhiteSpace(n.Event) || string.IsNullOrWhiteSpace(n.Name) || n.Least < 1) errors.Add($"{FileName}: a name of a year needs event, name and least >= 1");
            else names.Add(new YearNameRule(n.Event, n.Name, n.Least, n.Bad));
        }
        var quiet = file.Years?.Quiet ?? Default.QuietYear;
        if (string.IsNullOrWhiteSpace(quiet)) errors.Add($"{FileName}: the quiet year needs a name");
        var (s, ds) = (file.Show ?? new ShowData(), ShowRules.Default);
        var show = new ShowRules(s.Seconds ?? ds.Seconds, s.NewsSeconds ?? ds.NewsSeconds, s.Smooth ?? ds.Smooth,
            s.OverviewZoom ?? ds.OverviewZoom, s.BuildingZoom ?? ds.BuildingZoom, s.PersonZoom ?? ds.PersonZoom, s.NewsZoom ?? ds.NewsZoom);
        if (new[] { show.Seconds, show.NewsSeconds, show.Smooth, show.OverviewZoom, show.BuildingZoom, show.PersonZoom, show.NewsZoom }.Any(v => v <= 0))
            errors.Add($"{FileName}: show needs positive numbers");
        var (md, none) = (file.Menu ?? new MenuData(), MenuLook.None);
        var menu = new MenuLook([.. (md.Seasons ?? []).Select(x => new MenuSeason(x.Months ?? [], x.Pictures ?? []))], md.Hold ?? none.Hold, md.Turn ?? none.Turn, md.Sway ?? none.Sway, md.SwaySeconds ?? none.SwaySeconds,
            md.Focus is [var fx, _] ? fx : none.FocusX, md.Focus is [_, var fy] ? fy : none.FocusY, md.Shade ?? none.Shade, md.SmokeHeight ?? none.SmokeHeight,
            [.. (md.Smoke ?? []).Where(p => p.Length == 2).Select(p => new PicturePoint(p[0], p[1]))]);
        if (menu.Hold < 0 || menu.Turn <= 0 || menu.SwaySeconds <= 0 || menu.Sway is < 0 or > 0.5 || menu.Shade is < 0 or > 1 || menu.SmokeHeight is <= 0 or > 1)
            errors.Add($"{FileName}: menu needs hold >= 0, turn and swaySeconds > 0, sway 0..0.5, shade 0..1, smokeHeight up to 1");
        if (menu.Seasons.Count > 0 && !menu.Seasons.SelectMany(x => x.Months).Order().SequenceEqual(Enumerable.Range(1, 12)) || menu.Seasons.Any(x => x.Pictures.Count == 0))
            errors.Add($"{FileName}: menu seasons need pictures, and each month 1..12 in one of them");
        if (md.Focus is { Length: not 2 } || (md.Smoke ?? []).Any(p => p.Length != 2) || menu.Smoke.Append(new PicturePoint(menu.FocusX, menu.FocusY)).Any(p => p.X is < 0 or > 1 || p.Y is < 0 or > 1))
            errors.Add($"{FileName}: menu focus and smoke are [x, y] within 0..1");
        var lands = new Dictionary<string, Landmark>(StringComparer.Ordinal);
        foreach (var (id, land) in file.Lands ?? [])
        {
            if (defs.Factions.All(f => f.Id != id)) errors.Add($"{FileName}: lands name unknown faction '{id}'");
            else if (!Enum.TryParse<Landmark>(land, ignoreCase: true, out var kind) || !Enum.IsDefined(kind)) errors.Add($"{FileName}: unknown landmark '{land}' of '{id}'");
            else lands[id] = kind;
        }
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return new InterfaceLook(colours, night, resource, building, rules) { TrendDays = trend, FeedLines = lines, FeedSeconds = seconds, MinimapWidth = mini, FarZoom = far, ClusterPixels = cluster, AlarmSeconds = alarm, YearNames = names, QuietYear = quiet, Show = show, Lands = lands, Menu = menu };
    }

    private sealed class FileData
    {
        public Dictionary<string, string>? Colours { get; set; }
        public double? Night { get; set; }
        public int? ResourceIcon { get; set; }
        public int? BuildingIcon { get; set; }
        public ScarceData[]? Scarce { get; set; }
        public int? TrendDays { get; set; }
        public FeedData? Feed { get; set; }
        public MapData? Map { get; set; }
        public YearsData? Years { get; set; }
        public ShowData? Show { get; set; }
        public MenuData? Menu { get; set; }
        public Dictionary<string, string>? Lands { get; set; }
    }

    private sealed class MenuSeasonData
    {
        public int[]? Months { get; set; }
        public string[]? Pictures { get; set; }
    }

    private sealed class MenuData
    {
        public MenuSeasonData[]? Seasons { get; set; }
        public double? Hold { get; set; }
        public double? Turn { get; set; }
        public double? Sway { get; set; }
        public double? SwaySeconds { get; set; }
        public double[]? Focus { get; set; }
        public double? Shade { get; set; }
        public double? SmokeHeight { get; set; }
        public double[][]? Smoke { get; set; }
    }

    private sealed class YearsData
    {
        public string? Quiet { get; set; }
        public YearNameData[]? Names { get; set; }
    }

    private sealed class YearNameData
    {
        public string? Event { get; set; }
        public string? Name { get; set; }
        public int Least { get; set; } = 1;
        public bool Bad { get; set; }
    }

    private sealed class ShowData
    {
        public double? Seconds { get; set; }
        public double? NewsSeconds { get; set; }
        public double? Smooth { get; set; }
        public double? OverviewZoom { get; set; }
        public double? BuildingZoom { get; set; }
        public double? PersonZoom { get; set; }
        public double? NewsZoom { get; set; }
    }

    private sealed class MapData
    {
        public int? Minimap { get; set; }
        public double? FarZoom { get; set; }
        public double? ClusterPixels { get; set; }
        public double? AlarmSeconds { get; set; }
    }

    private sealed class FeedData
    {
        public int? Lines { get; set; }
        public double? Seconds { get; set; }
    }

    private sealed class ScarceData
    {
        public string? Need { get; set; }
        public double Days { get; set; }
        public string[]? Seasons { get; set; }
    }
}
