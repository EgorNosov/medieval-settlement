using System.Text.Json;
using Settlement.Presentation.Colour;

namespace Settlement.Presentation.Roads;

/// <summary>
/// How roads are drawn (data/visuals/roads.json): how segments join, how corners round, where
/// cobbles give way to dirt, and the colours of both surfaces.
/// </summary>
public sealed record RoadLook(
    double JoinTolerance,
    double TurnRadius,
    double JunctionScale,
    double SoftEdge,
    double PavedRadius,
    double PavedFade,
    double SnapRadius,
    Rgb Dirt,
    Rgb DirtDark,
    Rgb Rut,
    Rgb CobbleLight,
    Rgb CobbleDark,
    Rgb Mortar,
    double CobbleSize)
{
    public const string FileName = "roads.json";

    public static readonly RoadLook Default = new(1.0, 4.0, 1.3, 0.7, 12, 10, 2.5,
        Rgb.Parse("#9a7b52"), Rgb.Parse("#7d6142"), Rgb.Parse("#6a5238"),
        Rgb.Parse("#b5aea0"), Rgb.Parse("#827a6c"), Rgb.Parse("#5d564b"), 0.45);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static RoadLook Parse(string json)
    {
        Data d;
        try
        {
            d = JsonSerializer.Deserialize<Data>(json, JsonOptions) ?? new Data();
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"{FileName}: {e.Message}", e);
        }
        var errors = new List<string>();
        Rgb C(string? hex, Rgb fallback, string what)
        {
            if (hex is null) return fallback;
            if (Rgb.IsHex(hex)) return Rgb.Parse(hex);
            errors.Add($"{FileName}: {what} has a colour that is not #rrggbb ('{hex}')");
            return fallback;
        }
        var f = Default;
        var look = new RoadLook(
            d.JoinTolerance ?? f.JoinTolerance, d.TurnRadius ?? f.TurnRadius, d.JunctionScale ?? f.JunctionScale,
            d.SoftEdge ?? f.SoftEdge, d.PavedRadius ?? f.PavedRadius, d.PavedFade ?? f.PavedFade, d.SnapRadius ?? f.SnapRadius,
            C(d.Dirt, f.Dirt, "dirt"), C(d.DirtDark, f.DirtDark, "dirtDark"), C(d.Rut, f.Rut, "rut"),
            C(d.CobbleLight, f.CobbleLight, "cobbleLight"), C(d.CobbleDark, f.CobbleDark, "cobbleDark"),
            C(d.Mortar, f.Mortar, "mortar"), d.CobbleSize ?? f.CobbleSize);
        if (look.JoinTolerance < 0 || look.TurnRadius < 0 || look.JunctionScale < 1 || look.SoftEdge < 0
            || look.PavedRadius < 0 || look.PavedFade <= 0 || look.SnapRadius < 0 || look.CobbleSize <= 0)
            errors.Add($"{FileName}: values out of range");
        if (errors.Count > 0) throw new InvalidDataException(string.Join("\n", errors));
        return look;
    }

    private sealed class Data
    {
        public double? JoinTolerance { get; set; }
        public double? TurnRadius { get; set; }
        public double? JunctionScale { get; set; }
        public double? SoftEdge { get; set; }
        public double? PavedRadius { get; set; }
        public double? PavedFade { get; set; }
        public double? SnapRadius { get; set; }
        public string? Dirt { get; set; }
        public string? DirtDark { get; set; }
        public string? Rut { get; set; }
        public string? CobbleLight { get; set; }
        public string? CobbleDark { get; set; }
        public string? Mortar { get; set; }
        public double? CobbleSize { get; set; }
    }
}
