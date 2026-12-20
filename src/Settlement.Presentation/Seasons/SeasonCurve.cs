using System.Text.Json;
using Settlement.Core.Defs;

namespace Settlement.Presentation.Seasons;

/// <summary>
/// A value over the year: keys at positions 0..1 of the year, eased between neighbours and
/// wrapping round from the last key of the year to the first. In data a curve is a number (the
/// same all year) or a list of <c>["spring 0.3", 1]</c> pairs: a season id and how far into it.
/// </summary>
public sealed class SeasonCurve
{
    private readonly double[] _pos;
    private readonly double[] _value;

    private SeasonCurve(double[] pos, double[] value)
    {
        _pos = pos;
        _value = value;
    }

    public static SeasonCurve Constant(double value) => new([0], [value]);

    public int KeyCount => _pos.Length;

    /// <summary>Value at a year position (any real number: only its fraction counts).</summary>
    public double At(double year)
    {
        var y = year - Math.Floor(year);
        if (_pos.Length == 1) return _value[0];
        // The key at or before y (wrapping to the last one before the first key).
        var i = _pos.Length - 1;
        for (var k = 0; k < _pos.Length; k++)
        {
            if (_pos[k] > y) break;
            i = k;
        }
        var j = (i + 1) % _pos.Length;
        var span = _pos[j] - _pos[i];
        if (span <= 0) span += 1;
        var into = y - _pos[i];
        if (into < 0) into += 1;
        var t = Math.Clamp(into / span, 0, 1);
        t = t * t * (3 - 2 * t);
        return _value[i] + (_value[j] - _value[i]) * t;
    }

    /// <summary>Year position (0..1) of "season fraction", e.g. "autumn 0.4".</summary>
    public static double Position(string text, DefDatabase defs, string where, List<string> errors)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var season = -1;
        for (var i = 0; i < defs.Seasons.Count; i++) if (parts.Length > 0 && defs.Seasons[i].Id == parts[0]) season = i;
        if (parts.Length != 2 || season < 0 || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var into) || into < 0 || into > 1)
        {
            errors.Add($"{where}: '{text}' is not \"<season> <0..1>\"");
            return 0;
        }
        var day = defs.SeasonStartDay(season) + into * defs.Seasons[season].Days;
        return day / defs.Calendar.DaysPerYear % 1.0;
    }

    /// <summary>Reads a curve: a number, or a list of [position, value] pairs with values 0..1.</summary>
    public static SeasonCurve Parse(JsonElement e, DefDatabase defs, string where, List<string> errors)
    {
        if (e.ValueKind == JsonValueKind.Number)
        {
            var v = e.GetDouble();
            if (v is < 0 or > 1) errors.Add($"{where}: value {v} is not 0..1");
            return Constant(v);
        }
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() == 0)
        {
            errors.Add($"{where}: a curve is a number or a list of [\"season 0..1\", value] pairs");
            return Constant(0);
        }
        var keys = new List<(double Pos, double Value)>();
        foreach (var k in e.EnumerateArray())
        {
            if (k.ValueKind != JsonValueKind.Array || k.GetArrayLength() != 2 || k[0].ValueKind != JsonValueKind.String || k[1].ValueKind != JsonValueKind.Number)
            {
                errors.Add($"{where}: a key is [\"season 0..1\", value]");
                continue;
            }
            var value = k[1].GetDouble();
            if (value is < 0 or > 1) errors.Add($"{where}: value {value} is not 0..1");
            keys.Add((Position(k[0].GetString()!, defs, where, errors), value));
        }
        if (keys.Count == 0) return Constant(0);
        keys.Sort((a, b) => a.Pos.CompareTo(b.Pos));
        for (var i = 1; i < keys.Count; i++)
            if (keys[i].Pos - keys[i - 1].Pos < 1e-9) errors.Add($"{where}: two keys at the same time of year");
        return new SeasonCurve(keys.Select(k => k.Pos).ToArray(), keys.Select(k => k.Value).ToArray());
    }
}
