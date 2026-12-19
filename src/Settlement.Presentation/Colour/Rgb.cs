using System.Globalization;

namespace Settlement.Presentation.Colour;

/// <summary>Linear-ish display colour with channels 0..1 (no alpha), independent of Godot.</summary>
public readonly record struct Rgb(double R, double G, double B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(1, 1, 1);

    public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
    public static Rgb operator -(Rgb a, Rgb b) => new(a.R - b.R, a.G - b.G, a.B - b.B);
    public static Rgb operator *(Rgb a, double k) => new(a.R * k, a.G * k, a.B * k);
    public static Rgb operator *(Rgb a, Rgb b) => new(a.R * b.R, a.G * b.G, a.B * b.B);

    public Rgb Lerp(Rgb to, double t) => this + (to - this) * t;

    public Rgb Clamped() => new(Math.Clamp(R, 0, 1), Math.Clamp(G, 0, 1), Math.Clamp(B, 0, 1));

    /// <summary>Perceived brightness 0..1.</summary>
    public double Luma => 0.299 * R + 0.587 * G + 0.114 * B;

    public static bool IsHex(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);

    /// <summary>Parses #rrggbb.</summary>
    public static Rgb Parse(string hex)
    {
        if (!IsHex(hex)) throw new FormatException($"'{hex}' is not a #rrggbb colour");
        int Channel(int at) => int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Rgb(Channel(1) / 255.0, Channel(3) / 255.0, Channel(5) / 255.0);
    }

    public string ToHex()
    {
        var c = Clamped();
        return string.Create(CultureInfo.InvariantCulture, $"#{(int)Math.Round(c.R * 255):x2}{(int)Math.Round(c.G * 255):x2}{(int)Math.Round(c.B * 255):x2}");
    }
}
