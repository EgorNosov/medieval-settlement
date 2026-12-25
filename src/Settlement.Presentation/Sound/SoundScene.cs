using Settlement.Core.Geometry;

namespace Settlement.Presentation.Sound;

/// <summary>Something that sounds once now (a blow, a stroke of the bell, news).</summary>
/// <param name="At">Where in the world; null = everywhere.</param>
/// <param name="Key">Who makes it: two of the same source keep the sound's gap.</param>
/// <param name="Delay">Real seconds until it is heard (thunder after the flash).</param>
public readonly record struct SoundCue(string Sound, Vec2? At = null, long Key = 0, double Strength = 1, double Delay = 0);

/// <summary>A sound to start now: which recording, how loud and how high.</summary>
public readonly record struct SoundShot(string Sound, int Variant, double Volume, double Pitch, Vec2? At);

/// <summary>A lasting sound as it is now; <paramref name="At"/> = its loudest source, null = everywhere.</summary>
public readonly record struct SoundLoop(string Sound, double Volume, double Pitch, Vec2? At);

/// <summary>What happens in the world this frame, as far as the ears go. Filled anew every frame.</summary>
public sealed class SoundFrame
{
    /// <summary>The middle of the screen on the ground, metres.</summary>
    public Vec2 Listener;
    public double Zoom = 1;
    public bool Paused;
    /// <summary>0..1.</summary>
    public double Wind, Rain;
    /// <summary>0 = noon .. 1 = night.</summary>
    public double Night;
    /// <summary>0 = summer .. 1 = deep winter.</summary>
    public double Cold;
    /// <summary>What lies around the listener, 0..1 each.</summary>
    public Surroundings Around;

    /// <summary>Sources of lasting sounds: a fire, a mill at work.</summary>
    public readonly List<(string Sound, Vec2 At, double Strength)> Sources = [];
    /// <summary>People awake and about (their hum).</summary>
    public readonly List<Vec2> People = [];
    public readonly List<SoundCue> Cues = [];

    public void Clear()
    {
        Sources.Clear();
        People.Clear();
        Cues.Clear();
    }
}

/// <summary>
/// Decides what is heard (stage Z1): which single sounds start, which lasting ones go on and how
/// loudly, from what the simulation shows, the camera and the pause. Plays nothing itself and
/// changes nothing in the world. Runs on real time, so a faster game sounds no faster; its dice are
/// its own and never touch the simulation's.
/// </summary>
public sealed class SoundScene(SoundLook look)
{
    private readonly Dictionary<string, SoundLoop> _loops = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Sound, long Key), double> _lastOf = [];
    private readonly Dictionary<string, int> _lastVariant = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _lengths = new(StringComparer.Ordinal);
    private readonly List<(string Sound, double Ends)> _playing = [];
    private readonly List<(SoundCue Cue, double Due)> _waiting = [];
    private readonly List<(SoundDef Def, SoundCue Cue, double Volume)> _asked = [];
    private readonly List<SoundShot> _shots = [];
    private readonly List<SoundLoop> _heard = [];
    private double _now;
    private ulong _dice = 0x9E3779B97F4A7C15;

    public SoundLook Look => look;
    /// <summary>Single sounds that start now.</summary>
    public IReadOnlyList<SoundShot> Shots => _shots;
    /// <summary>Lasting sounds that can be heard, in the order of the file.</summary>
    public IReadOnlyList<SoundLoop> Loops => _heard;
    /// <summary>How many single sounds of a kind are still sounding.</summary>
    public int Playing(string sound) => _playing.Count(p => p.Sound == sound);
    public int PlayingAll => _playing.Count;

    /// <summary>How long a recording lasts, told by whoever loaded it.</summary>
    public void SetLength(string sound, double seconds) => _lengths[sound] = seconds;

    /// <summary>Another map: nothing of the old one goes on.</summary>
    public void Reset()
    {
        _loops.Clear();
        _heard.Clear();
        _shots.Clear();
        _waiting.Clear();
        _lastOf.Clear();
        _playing.Clear();
    }

    /// <param name="delta">Real seconds since the last call.</param>
    public void Advance(SoundFrame f, double delta)
    {
        _now += Math.Max(0, delta);
        _playing.RemoveAll(p => p.Ends <= _now);
        AdvanceLoops(f, delta);
        AdvanceShots(f, delta);
    }

    /// <summary>How loud something is by its distance and the camera's height, 0..1.</summary>
    public double Gain(SoundDef s, Vec2? at, Vec2 listener, double zoom)
    {
        if (at is not { } place || s.Reach <= 0) return 1;
        var share = 1 - place.DistanceTo(listener) / s.Reach;
        return share <= 0 ? 0 : share * share * Nearness(zoom);
    }

    /// <summary>Single sounds sink away as the camera rises.</summary>
    public double Nearness(double zoom)
    {
        var t = Math.Clamp((zoom - look.Near.Gone) / (look.Near.Full - look.Near.Gone), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void AdvanceLoops(SoundFrame f, double delta)
    {
        var step = 1 - Math.Exp(-Math.Max(0, delta) * 3 / look.Fade);
        _heard.Clear();
        foreach (var s in look.Sounds)
        {
            if (!s.Loop) continue;
            var (level, pitch, at) = Level(s, f);
            // A paused settlement holds its breath; the wind only drops.
            if (f.Paused) level *= s.Group == SoundGroup.Nature ? look.Paused : 0;
            var old = _loops.GetValueOrDefault(s.Id, new SoundLoop(s.Id, 0, pitch, at));
            var volume = old.Volume + (Math.Clamp(level, 0, 1) * s.Volume - old.Volume) * step;
            if (volume < 0.002 && level <= 0) volume = 0;
            // While it dies away it stays where it was.
            var now = new SoundLoop(s.Id, volume, old.Pitch + (pitch - old.Pitch) * step, at ?? (level <= 0 ? old.At : null));
            _loops[s.Id] = now;
            if (volume > 0) _heard.Add(now);
        }
    }

    /// <summary>How strong a lasting sound should be now, 0..1.</summary>
    private (double Level, double Pitch, Vec2? At) Level(SoundDef s, SoundFrame f)
    {
        var dry = 1 - f.Rain;
        switch (s.Id)
        {
            case "wind": return (0.12 + 0.88 * f.Wind, 0.9 + 0.25 * f.Wind, null);
            case "rain": return (f.Rain, 1, null);
            case "river": return (Math.Max(f.Around.River, 0.35 * f.Around.StillWater) * (0.4 + 0.6 * Nearness(f.Zoom)), 1, null);
            // Birds sing by day while it is green and dry, most of all in the woods; crickets by night.
            case "birds": return ((1 - f.Night) * Math.Clamp(1 - 1.4 * f.Cold, 0, 1) * dry * dry * (0.35 + 0.65 * f.Around.Woods) * (1 - 0.6 * f.Wind), 1, null);
            case "crickets": return (Math.Clamp(f.Night * 2 - 1, 0, 1) * Math.Clamp(1 - 2 * f.Cold, 0, 1) * dry * dry * (1 - 0.6 * f.Wind), 1, null);
            case "crowd":
                // The higher the camera, the more of the village hums together.
                var reach = s.Reach / Math.Clamp(f.Zoom, 0.35, 1);
                var people = 0.0;
                foreach (var p in f.People) people += Math.Max(0, 1 - p.DistanceTo(f.Listener) / reach);
                return (1 - Math.Exp(-people / look.CrowdOf), 1, null);
        }
        // Anything else sounds from its sources: together louder than one, never beyond full.
        var silent = 1.0;
        var best = 0.0;
        Vec2? loudest = null;
        foreach (var (sound, at, strength) in f.Sources)
        {
            if (sound != s.Id) continue;
            var gain = Gain(s, at, f.Listener, f.Zoom) * Math.Clamp(strength, 0, 1);
            silent *= 1 - gain;
            if (gain <= best) continue;
            (best, loudest) = (gain, at);
        }
        return (1 - silent, 1, loudest);
    }

    private void AdvanceShots(SoundFrame f, double delta)
    {
        _shots.Clear();
        _asked.Clear();
        foreach (var cue in f.Cues)
        {
            if (cue.Delay > 0) _waiting.Add((cue with { Delay = 0 }, _now + cue.Delay));
            else Ask(cue, f);
        }
        for (var i = 0; i < _waiting.Count; i++)
        {
            // The thunder of a flash waits while the world stands still.
            if (f.Paused) _waiting[i] = (_waiting[i].Cue, _waiting[i].Due + delta);
            if (_waiting[i].Due > _now) continue;
            Ask(_waiting[i].Cue, f);
            _waiting.RemoveAt(i--);
        }
        if (_asked.Count == 0) return;
        // The loudest first: they are the nearest.
        _asked.Sort((a, b) => b.Volume.CompareTo(a.Volume));
        foreach (var (s, cue, volume) in _asked)
        {
            if (_playing.Count >= look.Voices || Playing(s.Id) >= s.Most) continue;
            _lastOf[(s.Id, cue.Key)] = _now;
            _playing.Add((s.Id, _now + _lengths.GetValueOrDefault(s.Id, 0.6)));
            _shots.Add(new SoundShot(s.Id, Variant(s), volume * (1 - s.Spread * Next()), 1 + s.Pitch * (2 * Next() - 1), cue.At));
        }
        if (_lastOf.Count > 2000) _lastOf.Clear();
    }

    private void Ask(SoundCue cue, SoundFrame f)
    {
        if (look.Find(cue.Sound) is not { Loop: false } s || f.Paused && s.Group is not SoundGroup.Interface) return;
        if (_lastOf.TryGetValue((s.Id, cue.Key), out var last) && _now - last < s.Gap) return;
        var volume = Gain(s, cue.At, f.Listener, f.Zoom) * Math.Clamp(cue.Strength, 0, 1) * s.Volume;
        if (volume > 0.004) _asked.Add((s, cue, volume));
    }

    /// <summary>One of the recordings, never the same twice in a row.</summary>
    private int Variant(SoundDef s)
    {
        if (s.Variants == 1) return 0;
        var v = _lastVariant.TryGetValue(s.Id, out var last) ? (last + 1 + (int)(Next() * (s.Variants - 1))) % s.Variants : (int)(Next() * s.Variants);
        return _lastVariant[s.Id] = v;
    }

    private double Next()
    {
        _dice ^= _dice << 13;
        _dice ^= _dice >> 7;
        _dice ^= _dice << 17;
        return (_dice >> 11) / (double)(1UL << 53);
    }

    /// <summary>Whether an animation passed a frame between two pictures (some may be skipped).</summary>
    public static bool Passed(int before, int now, int frame, int count)
    {
        if (count <= 1 || before < 0 || before == now) return false;
        for (var i = 1; i <= count; i++)
        {
            var at = (before + i) % count;
            if (at == frame) return true;
            if (at == now) return false;
        }
        return false;
    }
}
