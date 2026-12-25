using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Settlement.Game.Bridge;
using Settlement.Game.UI;
using Settlement.Presentation.Sound;
using Settlement.Simulation.World;

namespace Settlement.Game.View;

/// <summary>
/// Plays what <see cref="SoundScene"/> decides (stages Z1..Z4): a fixed set of players for the
/// single sounds, one for each lasting sound, a bus for every volume of the settings. Loads the
/// recordings from data/sounds and makes the rest itself on a worker thread; until they are there,
/// and where a file is missing, it is silent.
/// </summary>
public partial class SoundView : Node2D
{
    private readonly Dictionary<string, AudioStream[]> _streams = [];
    private readonly Dictionary<string, AudioStreamPlayer2D> _loops = [];
    private readonly List<AudioStreamPlayer2D> _voices = [];
    private System.Threading.Tasks.Task<Dictionary<string, byte[]>>? _making;
    private SoundLook _look = SoundLook.Silent;
    private Surroundings _around;
    private double _lookRoundIn;
    private int _wood = -1;
    private int _strikes = -1;

    public SoundLook Look => _look;
    public SoundScene Scene { get; private set; } = new(SoundLook.Silent);
    /// <summary>What sounds in the world this frame; the world view fills it.</summary>
    public SoundFrame Frame { get; } = new();
    /// <summary>Everything is loaded.</summary>
    public bool Loaded { get; private set; }
    /// <summary>Recordings that could not be read (the autotest wants none).</summary>
    public List<string> Missing { get; } = [];
    /// <summary>Single sounds started so far, by name (for the autotest).</summary>
    public Dictionary<string, int> Started { get; } = [];
    /// <summary>Milliseconds the last frame took (for the bench).</summary>
    public double LastMs { get; private set; }
    /// <summary>All the milliseconds so far (for the bench).</summary>
    public double TotalMs { get; private set; }

    public static string BusOf(SoundGroup group) => group.ToString();

    public void Load(SoundLook look)
    {
        _look = look;
        Scene = new SoundScene(look);
        foreach (var group in Enum.GetValues<SoundGroup>())
        {
            if (AudioServer.GetBusIndex(BusOf(group)) >= 0) continue;
            AudioServer.AddBus();
            AudioServer.SetBusName(AudioServer.BusCount - 1, BusOf(group));
            AudioServer.SetBusSend(AudioServer.BusCount - 1, "Master");
        }
        // A limiter: many sounds at once never crackle.
        if (AudioServer.GetBusEffectCount(0) == 0) AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.5f });
        foreach (var s in look.Sounds)
        {
            if (s.Files.Count == 0) continue;
            var list = new List<AudioStream>();
            foreach (var file in s.Files)
            {
                var path = Path.Combine(DataPaths.SoundsDirectory(), file + ".ogg");
                if (File.Exists(path) && AudioStreamOggVorbis.LoadFromFile(path) is { } ogg)
                {
                    ogg.Loop = s.Loop;
                    list.Add(ogg);
                }
                else Missing.Add(file);
            }
            if (list.Count == s.Files.Count) Take(s, [.. list]);
        }
        foreach (var file in Missing) GD.PushWarning($"Sound not found: {file}.ogg");
        var names = new HashSet<string>();
        foreach (var s in look.Sounds) if (s.Synth is { } synth) names.Add(synth);
        _making = System.Threading.Tasks.Task.Run(() =>
        {
            var made = new Dictionary<string, byte[]>();
            foreach (var name in names) made[name] = SoundSynth.ToPcm(SoundSynth.Make(name));
            return made;
        });
        for (var i = 0; i < look.Voices; i++) _voices.Add(Player());
    }

    private void Take(SoundDef s, AudioStream[] streams)
    {
        _streams[s.Id] = streams;
        var longest = 0.0;
        foreach (var stream in streams) longest = Math.Max(longest, stream.GetLength());
        Scene.SetLength(s.Id, longest);
        if (!s.Loop) return;
        var player = Player();
        player.Bus = BusOf(s.Group);
        player.Stream = streams[0];
        _loops[s.Id] = player;
    }

    private AudioStreamPlayer2D Player()
    {
        // The scene reckons the distance; the player only puts the sound left or right.
        var p = new AudioStreamPlayer2D { Attenuation = 0, MaxDistance = 100000, PanningStrength = 0.6f };
        AddChild(p);
        return p;
    }

    public void Bind(GameWorld world)
    {
        Scene.Reset();
        Frame.Clear();
        foreach (var p in _voices) p.Stop();
        foreach (var p in _loops.Values) p.Stop();
        _wood = -1;
        for (var i = 0; i < world.Defs.Resources.Count; i++) if (world.Defs.Resources[i].Id == "wood") _wood = i;
        _lookRoundIn = 0;
        _strikes = -1;
    }

    public void SetVolumes(GameSettings s)
    {
        Set(0, s.Volume);
        Set(AudioServer.GetBusIndex(BusOf(SoundGroup.Nature)), s.VolumeNature);
        Set(AudioServer.GetBusIndex(BusOf(SoundGroup.Settlement)), s.VolumeSettlement);
        Set(AudioServer.GetBusIndex(BusOf(SoundGroup.Events)), s.VolumeEvents);
        Set(AudioServer.GetBusIndex(BusOf(SoundGroup.Interface)), s.VolumeInterface);

        static void Set(int bus, float volume)
        {
            if (bus < 0) return;
            AudioServer.SetBusMute(bus, volume <= 0);
            // The ear hears tenfold power as twice as loud: the square makes the steps feel even.
            AudioServer.SetBusVolumeDb(bus, Mathf.LinearToDb(Math.Max(volume * volume, 0.0001f)));
        }
    }

    /// <summary>A sound of the interface, or news.</summary>
    public void Say(string sound) => Frame.Cues.Add(new SoundCue(sound));

    /// <summary>Hears the frame the world view has just filled, and empties it.</summary>
    /// <param name="world">Null while no game runs.</param>
    public void Hear(GameWorld? world, WorldView view, bool paused, double delta)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        FinishMaking();
        var camera = GetViewport().GetCamera2D();
        var centre = camera?.GetScreenCenterPosition() ?? Vector2.Zero;
        Frame.Listener = Units.Iso.Unproject(new Settlement.Core.Geometry.Vec2(centre.X, centre.Y));
        Frame.Zoom = camera?.Zoom.X ?? 1;
        Frame.Paused = paused;
        if (world is not null)
        {
            var weather = view.Weather;
            Frame.Wind = Math.Clamp(world.Climate.Wind, 0, 1);
            Frame.Rain = weather.Scene.Rain;
            Frame.Night = Math.Clamp(view.Atmosphere.Light.Glow, 0, 1);
            Frame.Cold = view.Season.Cold;
            _lookRoundIn -= delta;
            if (_lookRoundIn <= 0)
            {
                _lookRoundIn = 0.3;
                _around = Surroundings.Of(world.Map, view.Water.Bodies, _wood, Frame.Listener, view.Season.Ice);
            }
            Frame.Around = _around;
            if (_strikes >= 0 && weather.Strikes > _strikes)
            {
                var (delay, strength) = weather.LastBolt ? _look.Bolt : _look.Cloud;
                Frame.Cues.Add(new SoundCue("thunder", Key: weather.Strikes, Strength: strength, Delay: delay));
            }
            _strikes = weather.Strikes;
        }
        Scene.Advance(Frame, delta);
        Frame.Clear();
        Play(centre);
        LastMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        TotalMs += LastMs;
    }

    private void FinishMaking()
    {
        if (_making is not { IsCompleted: true } task) return;
        _making = null;
        if (task.IsFaulted) GD.PushError(task.Exception!.Message);
        else
            foreach (var s in _look.Sounds)
                if (s.Synth is { } name && task.Result.TryGetValue(name, out var pcm))
                    Take(s, [new AudioStreamWav
                    {
                        Data = pcm, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SoundSynth.Rate,
                        LoopMode = s.Loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled, LoopEnd = s.Loop ? pcm.Length / 2 : 0,
                    }]);
        Loaded = true;
    }

    private void Play(Vector2 centre)
    {
        foreach (var shot in Scene.Shots)
        {
            if (!_streams.TryGetValue(shot.Sound, out var streams) || Idle() is not { } p) continue;
            p.Stream = streams[Math.Min(shot.Variant, streams.Length - 1)];
            p.Bus = BusOf(_look.Find(shot.Sound)!.Group);
            p.VolumeDb = Mathf.LinearToDb((float)shot.Volume);
            p.PitchScale = (float)shot.Pitch;
            p.Position = shot.At is { } at ? Units.ToScreen(at) : centre;
            p.Play();
            Started[shot.Sound] = Started.GetValueOrDefault(shot.Sound) + 1;
        }
        foreach (var (id, player) in _loops)
        {
            var heard = false;
            foreach (var loop in Scene.Loops)
            {
                if (loop.Sound != id) continue;
                heard = true;
                player.VolumeDb = Mathf.LinearToDb((float)Math.Max(loop.Volume, 0.0001));
                player.PitchScale = (float)loop.Pitch;
                player.Position = loop.At is { } at ? Units.ToScreen(at) : centre;
                if (!player.Playing) player.Play((float)(GD.Randf() * player.Stream.GetLength() * 0.9));
            }
            if (!heard && player.Playing) player.Stop();
        }
    }

    private AudioStreamPlayer2D? Idle()
    {
        foreach (var p in _voices) if (!p.Playing) return p;
        return null;
    }

    /// <summary>Whether the player of a lasting sound runs (for the autotest).</summary>
    public bool LoopPlays(string sound) => _loops.TryGetValue(sound, out var p) && p.Playing;
}
