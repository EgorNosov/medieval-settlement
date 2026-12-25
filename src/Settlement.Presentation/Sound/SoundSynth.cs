namespace Settlement.Presentation.Sound;

/// <summary>
/// The sounds the game makes itself (stage Z1): wind and rain from filtered noise, a bell from the
/// partials a cast bell has, a creaking mill, a quiet pluck for news. Always the same samples: the
/// dice start from a fixed number. Lasting sounds end where they begin, so they loop without a click.
/// </summary>
public static class SoundSynth
{
    public const int Rate = 22050;
    public static readonly IReadOnlyList<string> Names = ["wind", "rain", "bell", "mill", "chime"];

    /// <summary>Mono samples −1..1.</summary>
    public static float[] Make(string name) => name switch
    {
        "wind" => Wind(),
        "rain" => Rain(),
        "bell" => Bell(),
        "mill" => Mill(),
        "chime" => Chime(),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "no such synth"),
    };

    /// <summary>16-bit little-endian samples, as the player takes them.</summary>
    public static byte[] ToPcm(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            bytes[2 * i] = (byte)v;
            bytes[2 * i + 1] = (byte)(v >> 8);
        }
        return bytes;
    }

    private static float[] Wind()
    {
        const double seconds = 12;
        return Loop(seconds, (n, extra) =>
        {
            var dice = new Dice(11);
            var x = new double[n + extra];
            var (body, howl) = (new Resonator(), new Resonator());
            var low = 0.0;
            for (var i = 0; i < x.Length; i++)
            {
                var turn = Math.Tau * i / n; // whole turns in the loop
                var gust = 0.62 + 0.24 * Math.Sin(turn + 0.6) + 0.14 * Math.Sin(3 * turn + 2);
                var noise = dice.Next();
                low += 0.035 * (noise - low);
                x[i] = 2.2 * low * (0.6 + 0.4 * gust)
                    + 0.55 * gust * body.Pass(noise, 300 + 130 * Math.Sin(2 * turn + 1), 1.4)
                    + 0.16 * gust * gust * howl.Pass(noise, 640 + 170 * Math.Sin(turn) + 60 * Math.Sin(5 * turn), 7);
            }
            return x;
        }, 0.5);
    }

    private static float[] Rain()
    {
        const double seconds = 7;
        return Loop(seconds, (n, extra) =>
        {
            var dice = new Dice(23);
            var x = new double[n + extra];
            double low = 0, soft = 0;
            for (var i = 0; i < x.Length; i++)
            {
                var noise = dice.Next();
                low += 0.12 * (noise - low);         // what is below the hiss goes
                soft += 0.55 * (noise - low - soft); // and the sharpest of it
                x[i] = 0.32 * soft;
            }
            // Single drops near by: short falling pips.
            for (var d = 0; d < seconds * 38; d++)
            {
                var at = (int)(dice.Unit() * n);
                var pitch = 900 + 2600 * dice.Unit();
                var loud = 0.05 + 0.2 * Math.Pow(dice.Unit(), 3);
                var length = (int)(Rate * (0.008 + 0.02 * dice.Unit()));
                for (var i = 0; i < length && at + i < x.Length; i++)
                    x[at + i] += loud * Math.Sin(Math.Tau * pitch * (1 - 0.3 * i / length) * i / Rate) * Math.Exp(-5.0 * i / length);
            }
            return x;
        }, 0.5);
    }

    private static float[] Bell()
    {
        // Hum, prime, tierce, quint, nominal and the ones above: (share of the nominal, loudness, seconds of ringing).
        (double Ratio, double Loud, double Ring)[] partials =
            [(0.25, 0.5, 2.6), (0.5, 0.7, 1.9), (0.6, 0.75, 1.5), (0.75, 0.35, 1.1), (1, 1, 1.0), (1.26, 0.35, 0.6), (1.5, 0.5, 0.55), (2, 0.45, 0.4), (2.67, 0.3, 0.25), (3.4, 0.2, 0.15)];
        const double nominal = 1180;
        var x = new double[(int)(Rate * 4.0)];
        foreach (var (ratio, loud, ring) in partials)
            for (var i = 0; i < x.Length; i++)
            {
                var t = (double)i / Rate;
                // Two close tones beat, as no bell is perfectly round.
                x[i] += loud * Math.Exp(-t / ring) * (Math.Sin(Math.Tau * nominal * ratio * t) + 0.5 * Math.Sin(Math.Tau * (nominal * ratio + 0.9 + ratio) * t));
            }
        var dice = new Dice(5);
        for (var i = 0; i < Rate / 60; i++) x[i] += 1.2 * dice.Next() * Math.Exp(-i / (Rate * 0.004)); // the clapper
        return Finish(x, 0.85);
    }

    private static float[] Mill()
    {
        const double seconds = 9; // two turns of the shaft
        return Loop(seconds, (n, extra) =>
        {
            var dice = new Dice(41);
            var x = new double[n + extra];
            double low = 0, lower = 0;
            for (var i = 0; i < x.Length; i++)
            {
                var stones = 0.75 + 0.25 * Math.Sin(Math.Tau * 6 * i / n);
                low += 0.05 * (dice.Next() - low);
                lower += 0.05 * (low - lower);
                x[i] = 3.2 * lower * stones;
            }
            // Eight cogs a turn knock, and the shaft creaks twice a turn.
            for (var k = 0; k < 16; k++)
            {
                var at = (int)((k + 0.12 * dice.Unit()) * n / 16);
                var tone = 150 + 50 * dice.Unit();
                for (var i = 0; i < Rate / 8 && at + i < x.Length; i++)
                    x[at + i] += 0.3 * Math.Sin(Math.Tau * tone * i / Rate) * Math.Exp(-i / (Rate * 0.018));
            }
            for (var k = 0; k < 4; k++)
            {
                var at = (int)((k + 0.3 + 0.2 * dice.Unit()) * n / 4);
                var length = (int)(Rate * (0.5 + 0.3 * dice.Unit()));
                var (tone, phase) = (210 + 70 * dice.Unit(), 0.0);
                var wood = new Resonator();
                for (var i = 0; i < length && at + i < x.Length; i++)
                {
                    var t = (double)i / length;
                    phase += tone * (1 + 0.35 * Math.Sin(Math.PI * t) + 0.02 * dice.Next()) / Rate;
                    // Wood that sticks and slips: a train of small clicks through its body.
                    var slip = phase % 1 < 0.12 ? 1.0 : 0.0;
                    x[at + i] += 0.5 * Math.Sin(Math.PI * t) * wood.Pass(slip, 850, 4);
                }
            }
            return x;
        }, 0.6);
    }

    /// <summary>Two plucked strings, a fifth apart.</summary>
    private static float[] Chime()
    {
        var x = new double[(int)(Rate * 1.6)];
        var dice = new Dice(7);
        foreach (var (from, tone, loud) in new[] { (0.0, 392.0, 1.0), (0.16, 587.33, 0.8) })
        {
            var line = new double[(int)(Rate / tone)];
            var soft = 0.0;
            for (var i = 0; i < line.Length; i++) line[i] = soft += 0.4 * (dice.Next() - soft);
            var middle = line.Average(); // a string swings about its rest
            for (var i = 0; i < line.Length; i++) line[i] -= middle;
            var start = (int)(from * Rate);
            for (var i = 0; start + i < x.Length; i++)
            {
                var k = i % line.Length;
                x[start + i] += loud * line[k];
                line[k] = 0.4975 * (line[k] + line[(k + 1) % line.Length]);
            }
        }
        for (var i = 0; i < Rate / 5; i++) x[^(i + 1)] *= i / (Rate / 5.0);
        return Finish(x, 0.7);
    }

    /// <summary>Makes a little more than asked and melts the surplus into the beginning.</summary>
    private static float[] Loop(double seconds, Func<int, int, double[]> make, double peak)
    {
        var n = (int)(seconds * Rate);
        var extra = Rate / 2;
        var x = make(n, extra);
        var y = new double[n];
        Array.Copy(x, y, n);
        for (var i = 0; i < extra; i++)
        {
            var t = (double)i / extra * Math.PI / 2;
            y[i] = x[i] * Math.Sin(t) + x[n + i] * Math.Cos(t);
        }
        return Finish(y, peak);
    }

    private static float[] Finish(double[] x, double peak)
    {
        var most = x.Max(Math.Abs);
        return [.. x.Select(v => (float)(v / most * peak))];
    }

    /// <summary>A band of tones around a frequency (state-variable filter).</summary>
    private struct Resonator
    {
        private double _low, _band;

        public double Pass(double x, double hertz, double sharpness)
        {
            var f = 2 * Math.Sin(Math.PI * hertz / Rate);
            _low += f * _band;
            _band += f * (x - _low - _band / sharpness);
            return _band;
        }
    }

    private struct Dice(ulong seed)
    {
        private ulong _s = seed * 0x9E3779B97F4A7C15UL + 1;

        /// <summary>0..1.</summary>
        public double Unit()
        {
            _s ^= _s << 13;
            _s ^= _s >> 7;
            _s ^= _s << 17;
            return (_s >> 11) / (double)(1UL << 53);
        }

        /// <summary>−1..1.</summary>
        public double Next() => 2 * Unit() - 1;
    }
}
