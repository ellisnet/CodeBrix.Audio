using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// A listener and any number of sound emitters in 3D space, rendered for headphones (binaural stereo) or
/// for loudspeakers (<see cref="SpatialOutputMode"/>): an ordinary <see cref="ISampleProvider"/> (32-bit
/// float at the rate you choose; stereo, or the speaker layout's channels) that feeds a
/// <see cref="WaveOutEvent"/>, the shared output, a file writer or a mixer like any other source.
/// </summary>
/// <remarks>
/// <para>
/// Coordinates are OpenXR's: +X right, +Y up, -Z forward, metres; poses are a
/// <see cref="System.Numerics.Vector3"/> position and a <see cref="System.Numerics.Quaternion"/>
/// orientation. Add sounds with <see cref="AddEmitter(ISampleProvider, SpatialEmitterOptions)"/>,
/// move the <see cref="Listener"/> and the emitters directly or with built-in motions, and read
/// the scene. A sound circling the listener's head:
/// </para>
/// <code>
/// var scene = SpatialScene.CreateForSharedOutput();
/// var tone = new SignalGenerator(scene.SampleRate, 1) { Frequency = 440, Gain = 0.2 };
/// scene.AddEmitter(tone, new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(radius: 2f, secondsPerTurn: 4f) });
/// using var player = scene.Play();
/// Thread.Sleep(TimeSpan.FromSeconds(12));
/// </code>
/// <para>
/// RENDERING. The scene renders in sub-blocks of <see cref="SpatialSceneOptions.SubBlockFrames"/>
/// (32 by default) on its own clock, whatever size the reader asks for: every source is read
/// exactly one sub-block at a time, every parameter is recomputed at each sub-block's end and
/// interpolated per sample, and motions are evaluated at the exact sample time. The output is
/// therefore the same however it is read (block size, timing) and the same on every run for the
/// same inputs. <see cref="Read"/> always fills the whole buffer (silence when nothing plays):
/// the scene never ends.
/// </para>
/// <para>
/// SAMPLE RATES. A source must run at the scene's rate; adding one at another rate throws
/// <see cref="ArgumentException"/> (the library has no general resampler, and a silent conversion
/// would hide a quality decision). Recordings loaded as a <see cref="SampleBuffer"/> are the
/// exception: <see cref="AddEmitter(SampleBuffer, SpatialEmitterOptions, SamplePlaybackOptions)"/>
/// plays them through a <see cref="SamplePlayback"/>, which folds any rate difference into its
/// playback rate.
/// </para>
/// <para>
/// THREADING AND REAL TIME. <see cref="Read"/> runs on the audio thread: in steady state it takes
/// no lock and allocates nothing. Everything else - adding and removing emitters, moving things,
/// changing gains, occlusion, models - is safe from any control thread while it renders; changes
/// are handed over whole at the start of the next sub-block and glide in, so nothing tears or
/// clicks. Adding an emitter allocates its buffers on the calling thread.
/// </para>
/// <para>
/// ACOUSTIC LOCATIONS. Put the scene in a place with <see cref="Location"/> (a cathedral, a canyon,
/// under water...), or one emitter alone with <see cref="SpatialEmitter.Location"/> (a sound heard
/// through a door). Each location in use has ONE shared reverb, fed by the emitters'
/// <see cref="SpatialEmitter.ReverbSend"/> - so its cost does not grow with the number of emitters -
/// and its tail is decorrelated stereo. Each emitter adds its own early reflections, computed from its
/// position and the listener's in the location's box (placed by
/// <see cref="SpatialSceneOptions.LocationOrigin"/>). The reverberant level does not fall with
/// distance while the direct sound does, so a distant emitter sounds further into the room. Changing
/// location crossfades over <see cref="SpatialSceneOptions.LocationCrossfadeSeconds"/>: both reverbs
/// sound during the fade, and the old tail rings on. A change made while a crossfade is still under
/// way carries every fade on from where it had got to, so any number of quick changes stays
/// click-free; each emitter feeds at most three locations at once, and a further change waits (at most
/// 20 ms) while the quietest of those still fading out goes.
/// </para>
/// </remarks>
public sealed class SpatialScene : ISampleProvider
{
    private readonly object gate = new object();
    private readonly SpatialSceneOptions settings;
    private readonly WaveFormat waveFormat;
    private readonly SpatialOutputStage stage;
    private readonly float[] outputBlock;
    private readonly int channels;
    private SpatialEmitter[] emitters = Array.Empty<SpatialEmitter>();
    private SceneLocationBus[] buses = Array.Empty<SceneLocationBus>();
    private AcousticLocation location;
    private HrtfModel hrtf;
    private int outputPosition;
    private long renderedFrames;
    private long framesRead;
    private float masterGain = 1f;
    private float renderMasterGain = 1f;

    /// <summary>Creates a scene.</summary>
    /// <param name="sampleRate">The output sample rate, Hz (8000 to 384000).</param>
    /// <param name="options">The settings; null for the defaults. Copied.</param>
    /// <exception cref="ArgumentOutOfRangeException">The sample rate or a setting is out of range.</exception>
    public SpatialScene(int sampleRate, SpatialSceneOptions options = null)
    {
        if (sampleRate < 8000 || sampleRate > 384000)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be 8000 to 384000 Hz.");
        }

        settings = (options ?? new SpatialSceneOptions()).Validated();
        SampleRate = sampleRate;
        SubBlockFrames = settings.SubBlockFrames;
        hrtf = settings.Hrtf;
        stage = settings.OutputMode switch
        {
            SpatialOutputMode.Speakers => new SpeakerOutputStage(settings.SpeakerLayout, sampleRate, SubBlockFrames, settings.LfeLevel, settings.LfeCrossoverHz),
            SpatialOutputMode.AmbisonicHeadphones => new AmbisonicOutputStage(settings.AmbisonicOrder, hrtf, sampleRate, SubBlockFrames),
            _ => new BinauralOutputStage(hrtf, sampleRate, SubBlockFrames, settings.HrtfCrossfadeSeconds),
        };
        channels = stage.Channels;
        waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        outputBlock = new float[SubBlockFrames * channels];
        outputPosition = SubBlockFrames;
        Listener = new SpatialListener();

        PauseFadeFrames = (int)Math.Round(settings.PauseFadeSeconds * sampleRate);
        DopplerSwitchFrames = (int)Math.Round(settings.DopplerSwitchSeconds * sampleRate);
        GainSmoothingStep = SpatialDsp.SmoothingStep(SubBlockFrames, settings.GainSmoothingSeconds, sampleRate);
        OcclusionSmoothingStep = SpatialDsp.SmoothingStep(SubBlockFrames, settings.OcclusionSmoothingSeconds, sampleRate);
        BlendSmoothingStep = SpatialDsp.SmoothingStep(SubBlockFrames, settings.SpatialBlendSmoothingSeconds, sampleRate);
        LocationCrossfadeFrames = Math.Max(1, (int)Math.Round(settings.LocationCrossfadeSeconds * sampleRate));
        if (settings.Location != null)
        {
            Location = settings.Location;
        }
    }

    /// <summary>
    /// Creates a scene at the rate of the shared output (<see cref="SharedAudioOutput.SampleRate"/>),
    /// or 48 kHz when nothing has set one yet, ready for <see cref="Play"/>.
    /// </summary>
    /// <param name="options">The settings; null for the defaults.</param>
    /// <returns>The scene.</returns>
    public static SpatialScene CreateForSharedOutput(SpatialSceneOptions options = null)
    {
        int rate = SharedAudioOutput.SampleRate;
        return new SpatialScene(rate > 0 ? rate : 48000, options);
    }

    /// <summary>
    /// Gets the output format: 32-bit float at the scene's rate; stereo in the headphone modes, the speaker
    /// layout's channel count (in its channel order) in <see cref="SpatialOutputMode.Speakers"/>.
    /// </summary>
    public WaveFormat WaveFormat => waveFormat;

    /// <summary>Gets the loudspeaker layout in <see cref="SpatialOutputMode.Speakers"/>; null in the headphone modes.</summary>
    public SpeakerLayout SpeakerLayout => settings.OutputMode == SpatialOutputMode.Speakers ? settings.SpeakerLayout : null;

    /// <summary>Gets the output sample rate, Hz.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the sub-block length, frames.</summary>
    public int SubBlockFrames { get; }

    /// <summary>Gets how the scene renders to its output.</summary>
    public SpatialOutputMode OutputMode => settings.OutputMode;

    /// <summary>Gets the listener.</summary>
    public SpatialListener Listener { get; }

    /// <summary>
    /// Gets or sets the head-related model every emitter is rendered with. Setting it creates new
    /// renderers for every emitter on the calling thread and crossfades to them over
    /// <see cref="SpatialSceneOptions.HrtfCrossfadeSeconds"/> (two models of different latency are
    /// time-aligned during the crossfade, and the scene's latency moves without a jump). In
    /// <see cref="SpatialOutputMode.AmbisonicHeadphones"/> the decoder's renderers are swapped with a brief
    /// fade down and up; in <see cref="SpatialOutputMode.Speakers"/> the model is kept but unused.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public HrtfModel Hrtf
    {
        get { lock (gate) { return hrtf; } }
        set
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            lock (gate)
            {
                if (ReferenceEquals(value, hrtf))
                {
                    return;
                }
                var live = emitters.Where(e => !e.IsRemoved).Select(e => e.OutputPath).ToArray();
                stage.ChangeModel(value, live);
                hrtf = value;
            }
        }
    }

    /// <summary>Gets or sets the overall linear gain (zero or more; glides to a new value).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The gain is negative or not finite.</exception>
    public float MasterGain
    {
        get => Volatile.Read(ref masterGain);
        set
        {
            if (!(value >= 0f) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The gain must be zero or a positive, finite number.");
            }
            Volatile.Write(ref masterGain, value);
        }
    }

    /// <summary>
    /// Gets or sets the acoustic location the scene is in (<see cref="AcousticLocation.None"/> for none,
    /// the default; null means the same). Setting it builds the location's reverb on the calling thread
    /// (the first time that location is used in this scene) and crossfades every emitter that follows
    /// the scene's location to it over <see cref="SpatialSceneOptions.LocationCrossfadeSeconds"/>.
    /// </summary>
    public AcousticLocation Location
    {
        get => Volatile.Read(ref location) ?? AcousticLocation.None;
        set
        {
            var next = value == null || value.Kind == AcousticLocationKind.None ? null : value;
            lock (gate)
            {
                if (next != null)
                {
                    var bus = EnsureBusLocked(next);
                    foreach (var emitter in emitters)
                    {
                        emitter.EnsureEarlyReflections(bus.EarlyReflectionDelay);
                    }
                }

                Volatile.Write(ref location, next);
                PruneBusesLocked();
            }
        }
    }

    /// <summary>Gets the emitters still in the scene (a snapshot).</summary>
    public IReadOnlyList<SpatialEmitter> Emitters
    {
        get
        {
            lock (gate)
            {
                return emitters.Where(e => !e.IsRemoved).ToArray();
            }
        }
    }

    /// <summary>Gets how many output frames have been read so far: the scene's clock as heard.</summary>
    public long FramesRendered => Interlocked.Read(ref framesRead);

    /// <summary>Gets <see cref="FramesRendered"/> in seconds.</summary>
    public double TimeSeconds => FramesRendered / (double)SampleRate;

    internal SpatialSceneOptions Settings => settings;

    internal int PauseFadeFrames { get; }

    internal int DopplerSwitchFrames { get; }

    internal float GainSmoothingStep { get; }

    internal float OcclusionSmoothingStep { get; }

    internal float BlendSmoothingStep { get; }

    internal int LocationCrossfadeFrames { get; }

    // How many shared location reverbs the scene holds (tests).
    internal int LocationBusCount => Volatile.Read(ref buses).Length;

    // The scene's location as the audio thread sees it for the current sub-block (null for none).
    internal AcousticLocation RenderLocation { get; private set; }

    // The shared reverb for a location (audio thread; null if there is none - which cannot happen for a
    // location that was assigned through the scene or an emitter).
    internal SceneLocationBus FindBus(AcousticLocation forLocation)
    {
        if (forLocation == null)
        {
            return null;
        }

        var current = Volatile.Read(ref buses);
        for (int i = 0; i < current.Length; i++)
        {
            if (ReferenceEquals(current[i].Location, forLocation))
            {
                return current[i];
            }
        }

        return null;
    }

    // Control thread, for an emitter's own location: builds the shared reverb if needed. Returns the
    // longest early-reflection delay the location needs.
    internal int PrepareLocation(AcousticLocation forLocation)
    {
        lock (gate)
        {
            int delay = forLocation != null ? EnsureBusLocked(forLocation).EarlyReflectionDelay : 0;
            PruneBusesLocked();
            return delay;
        }
    }

    // Control thread: the longest early-reflection delay the scene's own location needs (0 for none).
    internal int SceneEarlyReflectionDelay()
    {
        lock (gate)
        {
            var current = Volatile.Read(ref location);
            return current != null ? EnsureBusLocked(current).EarlyReflectionDelay : 0;
        }
    }

    private SceneLocationBus EnsureBusLocked(AcousticLocation forLocation)
    {
        foreach (var bus in buses)
        {
            if (ReferenceEquals(bus.Location, forLocation))
            {
                return bus;
            }
        }

        var created = new SceneLocationBus(forLocation, SampleRate, SubBlockFrames, stage.BedChannels);
        var list = buses.ToList();
        list.Add(created);
        Volatile.Write(ref buses, list.ToArray());
        return created;
    }

    // Drops the reverbs nobody uses any more: dormant (silent for longer than their tail) and neither
    // the scene's location nor any live emitter's own.
    private void PruneBusesLocked()
    {
        var current = Volatile.Read(ref location);
        var keep = buses.Where(bus => !bus.IsDormant
            || ReferenceEquals(bus.Location, current)
            || emitters.Any(e => !e.IsRemoved && ReferenceEquals(e.Location, bus.Location))).ToArray();
        if (keep.Length != buses.Length)
        {
            Volatile.Write(ref buses, keep);
        }
    }

    /// <summary>
    /// Adds a sound source to the scene. Safe from any thread while the scene renders; the emitter
    /// sounds from the scene's next sub-block.
    /// </summary>
    /// <param name="source">A sample provider at the scene's sample rate; mono, or multichannel (averaged, or one channel chosen with <see cref="SpatialEmitterOptions.SourceChannel"/>).</param>
    /// <param name="options">The emitter's starting settings; null for the defaults (at the origin, gain 1, fully spatialised).</param>
    /// <returns>The emitter, for moving and changing it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException">The source's sample rate is not the scene's, or the chosen channel does not exist.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public SpatialEmitter AddEmitter(ISampleProvider source, SpatialEmitterOptions options = null)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }
        var format = source.WaveFormat;
        if (format == null || format.SampleRate != SampleRate)
        {
            throw new ArgumentException(
                $"The source runs at {format?.SampleRate ?? 0} Hz but the scene at {SampleRate} Hz. Give the emitter a source at the scene's " +
                "rate, or load the recording as a SampleBuffer and use AddEmitter(SampleBuffer, ...), which plays it at the right pitch at any rate.",
                nameof(source));
        }
        options ??= new SpatialEmitterOptions();
        if (options.SourceChannel.HasValue && (options.SourceChannel.Value < 0 || options.SourceChannel.Value >= format.Channels))
        {
            throw new ArgumentException(
                $"The source has {format.Channels} channel(s); choose 0 to {format.Channels - 1}, or null to average them.", nameof(options));
        }

        lock (gate)
        {
            var emitter = new SpatialEmitter(this, source, options, stage.CreatePath());
            int earlyDelay = 0;
            if (emitter.Location != null && emitter.Location.Kind != AcousticLocationKind.None)
            {
                earlyDelay = EnsureBusLocked(emitter.Location).EarlyReflectionDelay;
            }

            var sceneLocation = Volatile.Read(ref location);
            if (sceneLocation != null)
            {
                earlyDelay = Math.Max(earlyDelay, EnsureBusLocked(sceneLocation).EarlyReflectionDelay);
            }

            if (earlyDelay > 0)
            {
                emitter.EnsureEarlyReflections(earlyDelay);
            }
            var live = emitters.Where(e => !e.IsRemoved).ToList();
            live.Add(emitter);
            Volatile.Write(ref emitters, live.ToArray());
            return emitter;
        }
    }

    /// <summary>
    /// Adds a recording as a sound source, played through a <see cref="SamplePlayback"/> (so its
    /// sample rate need not match the scene's: the difference is folded into the playback rate).
    /// </summary>
    /// <param name="buffer">The recording (shared, not copied).</param>
    /// <param name="options">The emitter's starting settings; null for the defaults.</param>
    /// <param name="playback">How the recording plays (rate, loop, variation...); null to play it once as recorded.</param>
    /// <returns>The emitter.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="buffer"/> is null.</exception>
    /// <exception cref="ArgumentException">An option is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public SpatialEmitter AddEmitter(SampleBuffer buffer, SpatialEmitterOptions options = null, SamplePlaybackOptions playback = null)
    {
        if (buffer == null)
        {
            throw new ArgumentNullException(nameof(buffer));
        }
        return AddEmitter(new SamplePlayback(buffer, SampleRate, playback), options);
    }

    /// <summary>Removes an emitter after a fade-out (the same as <see cref="SpatialEmitter.Remove"/>).</summary>
    /// <param name="emitter">The emitter.</param>
    /// <param name="fadeSeconds">How long the fade takes, seconds.</param>
    /// <returns>False when the emitter is not in this scene or has already gone.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="emitter"/> is null.</exception>
    public bool RemoveEmitter(SpatialEmitter emitter, double fadeSeconds = 0.01)
    {
        if (emitter == null)
        {
            throw new ArgumentNullException(nameof(emitter));
        }
        if (!ReferenceEquals(emitter.Scene, this) || emitter.IsRemoved)
        {
            return false;
        }
        emitter.Remove(fadeSeconds);
        return true;
    }

    /// <summary>
    /// Plays the scene through the shared output (a <see cref="WaveOutEvent"/> voice) and returns
    /// the player; dispose it (or call Stop) to stop.
    /// </summary>
    /// <returns>The playing player.</returns>
    /// <exception cref="InvalidOperationException">The shared output is running at another sample rate.</exception>
    public IWavePlayer Play()
    {
        var player = new WaveOutEvent();
        try
        {
            player.Init(this);
            player.Play();
            return player;
        }
        catch
        {
            player.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Renders the next frames. Always fills the whole buffer: the scene never ends.
    /// </summary>
    /// <param name="buffer">The buffer to fill, interleaved (stereo, or the speaker layout's channels).</param>
    /// <returns>The buffer's length.</returns>
    public int Read(Span<float> buffer)
    {
        int frames = buffer.Length / channels;
        int done = 0;
        while (done < frames)
        {
            if (outputPosition == SubBlockFrames)
            {
                RenderSubBlock();
                outputPosition = 0;
            }
            int count = Math.Min(SubBlockFrames - outputPosition, frames - done);
            outputBlock.AsSpan(outputPosition * channels, count * channels).CopyTo(buffer.Slice(done * channels));
            outputPosition += count;
            done += count;
        }
        buffer.Slice(frames * channels).Clear();
        Interlocked.Add(ref framesRead, frames);
        return buffer.Length;
    }

    internal DopplerLine CreateDopplerLine() => new DopplerLine(SampleRate, SubBlockFrames, settings.SpeedOfSound,
        settings.DopplerMaxDelaySeconds, settings.DopplerMaxPitchRatio, settings.DopplerSmoothingSeconds, settings.DopplerInterpolation);

    // One sub-block: pick up the listener, render every emitter into the output stage, run the
    // scene-wide effects, write the stage's output.
    private void RenderSubBlock()
    {
        int n = SubBlockFrames;
        long start = renderedFrames;
        Listener.Update(start, n, SampleRate);

        stage.BeginSubBlock(n);
        RenderLocation = Volatile.Read(ref location);
        var locationBuses = Volatile.Read(ref buses);
        for (int i = 0; i < locationBuses.Length; i++)
        {
            locationBuses[i].BeginSubBlock(n);
        }

        var current = Volatile.Read(ref emitters);
        for (int i = 0; i < current.Length; i++)
        {
            current[i].Render(start, n);
        }
        ApplySceneEffects(locationBuses, n);

        float target = Volatile.Read(ref masterGain);
        if (start == 0)
        {
            renderMasterGain = target; // the gain set before the first read applies from the first sample
        }
        float gainStart = renderMasterGain;
        renderMasterGain += (target - renderMasterGain) * GainSmoothingStep;
        if (MathF.Abs(target - renderMasterGain) < 1e-6f)
        {
            renderMasterGain = target;
        }
        stage.EndSubBlock(outputBlock, n, gainStart, renderMasterGain);
        renderedFrames = start + n;
    }

    // Scene-wide effects, after every emitter has added its direct sound (and early reflections) to the
    // stage and its reverb send to its location's bus, before the master gain: one shared reverb per
    // location in use reads its bus and adds its decorrelated stereo tail to the stage.
    private void ApplySceneEffects(SceneLocationBus[] locationBuses, int frames)
    {
        for (int i = 0; i < locationBuses.Length; i++)
        {
            locationBuses[i].Render(stage, frames);
        }
    }
}
