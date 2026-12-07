using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.OpenAlApi;

namespace Milsim.Audio;

public enum SoundId
{
    // Gunshots: CC0 recordings from The Free Firearm Sound Library.
    ShotM4,
    ShotAk,
    ShotMp5,
    ShotGlock,
    ShotShotgun,
    ShotDmr,

    // Footsteps: CC0 Fantozzi's Footsteps.
    StepDirt,
    StepStone,

    // Weapon handling: CC0 recordings where available, procedural foley otherwise.
    MagOut,
    MagIn,
    ChargingHandle,
    SlideRelease,
    PumpBack,
    PumpForward,
    ShellInsert,
    RoundInsert,
    BoltOpen,
    BoltClose,
    DryFire,
    Selector,
    Foley,
    CasingBrass,
    CasingShell,
    ImpactConcrete,
    ImpactWood,
    ImpactSand,
    Ricochet,

    Count,
}

/// <summary>
/// OpenAL playback: one AL buffer per sound variant, and a fixed pool of 32 sources (voices) that
/// is recycled. The world is mapped top-down. The listener hovers above the player looking down
/// (-Z) with +Y up, so world X/Y stay X/Y and stereo pan falls out of OpenAL. <see cref="Play"/>
/// does no managed allocation. If no audio device exists the system disables itself.
/// </summary>
public sealed class AudioSystem : IDisposable
{
    private const int VoiceCount = 32;
    private const float ListenerHeight = 4f;

    private readonly Device? _device;
    private readonly Context? _context;
    private readonly AlSource[] _voices = new AlSource[VoiceCount];
    private readonly float[] _voiceStarted = new float[VoiceCount];
    private readonly int[] _variantStart = new int[(int)SoundId.Count];
    private readonly int[] _variantCount = new int[(int)SoundId.Count];
    private readonly AlBuffer[] _buffers;
    private readonly Random _random = new(77);
    private float _clock;
    private int _nextVoice;

    public bool Enabled { get; }

    /// <summary>Master volume, 0..1.</summary>
    public float MasterGain
    {
        get => Enabled ? Al.Listener.Gain : 0f;
        set
        {
            if (Enabled)
                Al.Listener.Gain = value;
        }
    }

    public AudioSystem(string assetRoot)
    {
        var clips = LoadClips(assetRoot);
        _buffers = new AlBuffer[clips.Count];

        try
        {
            _device = Alc.OpenDevice();
            _context = _device.CreateContext();
            _context.MakeCurrent();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[audio] disabled: {e.Message}");
            _context?.Dispose();
            _device?.Dispose();
            _context = null;
            _device = null;
            return;
        }

        Al.DistanceModel = AlDistanceModel.InverseDistanceClamped;
        Al.GenBuffers(_buffers);
        for (var i = 0; i < clips.Count; i++)
            _buffers[i].SetData(AlFormat.Mono16, MemoryMarshal.AsBytes<short>(clips[i].Samples), clips[i].Rate);

        Al.GenSources(_voices);
        foreach (var voice in _voices)
        {
            voice.ReferenceDistance = 3f; // full volume inside 3 m
            voice.RolloffFactor = 1f;
            voice.MaxDistance = 120f;
        }

        Al.Listener.Orientation = (new float3(0f, 0f, -1f), new float3(0f, 1f, 0f));
        Enabled = true;
    }

    /// <summary>Moves the ears. Call once per frame with the player's position.</summary>
    public void SetListener(float2 position)
    {
        if (Enabled)
            Al.Listener.Position = new float3(position.X, position.Y, ListenerHeight);
    }

    public void Update(float dt) => _clock += dt;

    /// <summary>Plays a random variant of <paramref name="id"/> at a world position.</summary>
    public void Play(SoundId id, float2 position, float gain = 1f, float pitch = 1f, float pitchJitter = 0.04f)
    {
        if (!Enabled)
            return;

        var count = _variantCount[(int)id];
        if (count == 0)
            return;

        var buffer = _buffers[_variantStart[(int)id] + _random.Next(count)];
        var voice = AcquireVoice();
        voice.Stop();
        voice.Buffer = buffer;
        voice.Position = new float3(position.X, position.Y, 0f);
        voice.Gain = gain;
        voice.Pitch = pitch * (1f + (_random.NextSingle() * 2f - 1f) * pitchJitter);
        voice.Play();
    }

    /// <summary>A free voice, else the one that has played longest (voice stealing).</summary>
    private AlSource AcquireVoice()
    {
        for (var n = 0; n < VoiceCount; n++)
        {
            var i = (_nextVoice + n) % VoiceCount;
            if (_voices[i].State != AlSourceState.Playing)
            {
                _nextVoice = (i + 1) % VoiceCount;
                _voiceStarted[i] = _clock;
                return _voices[i];
            }
        }

        var oldest = 0;
        for (var i = 1; i < VoiceCount; i++)
        {
            if (_voiceStarted[i] < _voiceStarted[oldest])
                oldest = i;
        }

        _voiceStarted[oldest] = _clock;
        return _voices[oldest];
    }

    private List<(short[] Samples, int Rate)> LoadClips(string root)
    {
        var clips = new List<(short[] Samples, int Rate)>();

        void Add(SoundId id, IEnumerable<(short[] Samples, int Rate)> variants)
        {
            _variantStart[(int)id] = clips.Count;

            // Local overrides: assets/sounds/override/<SoundId>/*.wav replace the built-in sound.
            // That folder is git-ignored: put only sounds you have the rights to there.
            foreach (var v in Files(Path.Combine("override", id.ToString()), "*.wav"))
                clips.Add(v);

            if (clips.Count == _variantStart[(int)id])
            {
                foreach (var v in variants)
                    clips.Add(v);
            }
            else
            {
                Console.WriteLine($"[audio] {id}: using {clips.Count - _variantStart[(int)id]} override file(s)");
            }

            _variantCount[(int)id] = clips.Count - _variantStart[(int)id];
        }

        IEnumerable<(short[], int)> Files(string folder, string pattern)
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir))
                yield break;
            foreach (var file in Directory.GetFiles(dir, pattern).Order())
            {
                short[] samples;
                int rate;
                try
                {
                    samples = WavLoader.LoadMono16(file, out rate);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"[audio] skipped {file}: {e.Message}");
                    continue;
                }

                yield return (samples, rate);
            }
        }

        IEnumerable<(short[], int)> FilesOr(string pattern, IEnumerable<(short[], int)> fallback)
        {
            var any = false;
            foreach (var clip in Files("foley", pattern))
            {
                any = true;
                yield return clip;
            }

            if (any)
                yield break;
            foreach (var clip in fallback)
                yield return clip;
        }

        IEnumerable<(short[], int)> Synth(Func<int, short[]> make, int variants)
        {
            for (var i = 0; i < variants; i++)
                yield return (make(1000 + i * 17), SoundSynth.Rate);
        }

        Add(SoundId.ShotM4, Files("guns", "m4a1_*.wav"));
        Add(SoundId.ShotAk, Files("guns", "ak74_*.wav"));
        Add(SoundId.ShotMp5, Files("guns", "mp5_*.wav"));
        Add(SoundId.ShotGlock, Files("guns", "glock_*.wav"));
        Add(SoundId.ShotShotgun, Files("guns", "m870_*.wav"));
        Add(SoundId.ShotDmr, Files("guns", "dmr_*.wav"));
        Add(SoundId.StepDirt, Files("steps", "sand*.wav"));
        Add(SoundId.StepStone, Files("steps", "stone*.wav"));

        // Recorded CC0 handling sounds (assets/sounds/foley), each falling back to synthesis if missing.
        Add(SoundId.MagOut, FilesOr("magout_*.wav", Synth(SoundSynth.MagOut, 2)));
        Add(SoundId.MagIn, FilesOr("magin_*.wav", Synth(SoundSynth.MagIn, 2)));
        Add(SoundId.ChargingHandle, FilesOr("charge_*.wav", Synth(SoundSynth.ChargingHandle, 2)));
        Add(SoundId.SlideRelease, FilesOr("slide_*.wav", Synth(SoundSynth.SlideRelease, 2)));
        Add(SoundId.PumpBack, FilesOr("pumpback_*.wav", Synth(SoundSynth.PumpBack, 2)));
        Add(SoundId.PumpForward, FilesOr("pumpfwd_*.wav", Synth(SoundSynth.PumpForward, 2)));
        Add(SoundId.ShellInsert, FilesOr("shell_*.wav", Synth(SoundSynth.ShellInsert, 3)));
        Add(SoundId.RoundInsert, FilesOr("round_*.wav", Synth(SoundSynth.ShellInsert, 2)));
        Add(SoundId.BoltOpen, FilesOr("boltopen_*.wav", Synth(SoundSynth.BoltOpen, 2)));
        Add(SoundId.BoltClose, FilesOr("boltclose_*.wav", Synth(SoundSynth.BoltClose, 2)));
        Add(SoundId.DryFire, FilesOr("dryfire_*.wav", Synth(SoundSynth.DryFire, 1)));
        Add(SoundId.Selector, FilesOr("selector_*.wav", Synth(SoundSynth.SelectorSwitch, 1)));
        Add(SoundId.Foley, Synth(SoundSynth.Foley, 3));
        Add(SoundId.CasingBrass, Synth(SoundSynth.CasingBrass, 5));
        Add(SoundId.CasingShell, Synth(SoundSynth.CasingShell, 3));
        Add(SoundId.ImpactConcrete, Synth(SoundSynth.ImpactConcrete, 4));
        Add(SoundId.ImpactWood, Synth(SoundSynth.ImpactWood, 3));
        Add(SoundId.ImpactSand, Synth(SoundSynth.ImpactSand, 3));
        Add(SoundId.Ricochet, Synth(SoundSynth.Ricochet, 4));

        return clips;
    }

    public void Dispose()
    {
        if (!Enabled)
            return;

        foreach (var voice in _voices)
            voice.Stop();
        Al.DeleteSources(_voices);
        Al.DeleteBuffers(_buffers);
        Context.MakeCurrent(null);
        _context!.Dispose();
        _device!.Dispose();
    }
}
