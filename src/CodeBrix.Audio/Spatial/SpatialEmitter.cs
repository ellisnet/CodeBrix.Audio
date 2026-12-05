using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// A sound source in a <see cref="SpatialScene"/>: any mono sample provider (multichannel sources
/// are averaged, or one channel picked) placed in space, with its own gain, distance law, air
/// absorption, directivity, Doppler, occlusion, spatial blend and motion.
/// </summary>
/// <remarks>
/// <para>
/// Created by <see cref="SpatialScene.AddEmitter(ISampleProvider, SpatialEmitterOptions)"/>.
/// Coordinates are OpenXR's (+X right, +Y up, -Z forward, metres). Its position is either set
/// directly (<see cref="Position"/>, as often as a game updates it) or driven by a built-in
/// <see cref="Motion"/> on the audio clock.
/// </para>
/// <para>
/// PROCESSING ORDER, per sub-block: the source is read (exactly one sub-block, so output never
/// depends on how the scene is read); delayed by the propagation time if Doppler is on; filtered
/// by the emitter's acoustic location's BARRIER, if it has one (a sound made outside and heard from
/// inside something - the barrier muffles the direct sound and, below, what feeds the location's reverb
/// and early reflections; a change of location glides it); filtered
/// by the product of the air absorption, directivity and occlusion band gains; scaled by the gain,
/// the distance law and the spatial blend; and rendered by the scene's head-related model. The
/// unspatialised share (1 - blend) of the source, scaled only by the gain, goes to both ears. In an
/// acoustic location the source (after Doppler and the barrier, before occlusion) also feeds the location's shared
/// reverb at <see cref="ReverbSend"/> times the gain and blend - NOT the distance law, so the further
/// away the emitter, the more of the room is heard - and its own early reflections, computed from its
/// position and the listener's in the location's box. In a location with a BARRIER the source is outside
/// the listener's space, which is all excited through the barrier, so there the distance law scales
/// the send too and the space's share stays as the location describes it at any distance.
/// Every parameter glides: targets are reached with the scene's smoothing times and interpolated
/// per sample, so nothing clicks.
/// </para>
/// <para>
/// THREADING. Every member is safe from any control thread while the scene renders. Changes are
/// handed to the audio thread whole at the start of the scene's next sub-block; the audio thread
/// never waits for them, and nothing it does on their account allocates.
/// </para>
/// </remarks>
public sealed class SpatialEmitter
{
    internal struct Control
    {
        public Vector3 Position;
        public Quaternion Orientation;
        public Vector3 Velocity;
        public bool HasVelocity;
        public SpatialMotion Motion;
        public int MotionVersion;
        public EmitterOrientationMode OrientationMode;
        public float Gain;
        public bool Paused;
        public float SpatialBlend;
        public float Occlusion;
        public ThreeBandGains Transmission;
        public float ReverbSend;
        public AcousticLocation Location;
        public DistanceModel DistanceModel;
        public AirAbsorptionModel AirAbsorption;
        public DirectivityModel Directivity;
        public bool DopplerEnabled;
        public bool RemoveWhenSourceEnds;
    }

    private const float Snap = 1e-6f;

    private readonly SpatialScene scene;
    private readonly object gate = new object();
    private readonly SeqLockSlot<Control> slot = new SeqLockSlot<Control>();
    private readonly int sourceChannels;
    private readonly int sourceChannel;
    private Control control;
    private DopplerLine dopplerLine;
    private int removeRequestFrames = -1;
    private volatile bool finished;
    private volatile bool sourceEndedFlag;

    // --- Audio thread. ---
    private readonly EmitterOutputPath path;
    private readonly float[] sourceScratch;
    private readonly float[] mono;
    private readonly float[] delayed;
    private readonly float[] wet;
    private readonly float[] dry;
    private Control seen;
    private int seenMotionVersion = -1;
    private long motionStartFrame;
    private bool started;
    private Vector3 previousPosition;
    private Vector3 smoothedVelocity;
    private Vector3 forward = -Vector3.UnitZ;
    private float pauseLevel = 1f;
    private float removeLevel = 1f;
    private float removeStep;
    private bool removing;
    private bool sourceEnded;
    private int endTail = -1;
    private bool idle;
    private float sGain, sDistance, sOcclusion, sBlend;
    private ThreeBandGains sAir, sDirectivity, sTransmission;
    private float lastWetGain, lastDryGain;
    private ThreeBandGains lastBands = ThreeBandGains.One;
    private ThreeBandFilter bandFilter;
    private bool filterRunning;
    private int wetTail, dryTail;
    private float dopplerMix;

    // --- Acoustic locations (audio thread, except where noted). ---
    private EarlyReflectionRenderer earlyRenderer; // published by the control thread
    private EarlyReflectionRenderer renderingRenderer; // the one the audio thread last rendered with
    // The locations sounding for this emitter: the newest (the effective location, fading in or full) and
    // those still fading out - a fixed pool, so any number of rapid changes costs at most this many
    // sends and early-reflection patterns. One early-reflection pattern more than voices: the newest
    // voice crossfades between two of them when the emitter or the listener moves.
    private const int MaximumLocationVoices = 3;
    private readonly LocationVoice[] locationVoices = new LocationVoice[MaximumLocationVoices];
    private readonly EarlyReflectionPattern[] patterns = new EarlyReflectionPattern[MaximumLocationVoices + 1];
    private readonly EarlyReflectionPatternGain[] patternGains = new EarlyReflectionPatternGain[MaximumLocationVoices + 1];
    private readonly float[][] earlyOut;
    private readonly int locationEvictFrames;
    private LocationVoice newestVoice;
    private bool locationStarted;
    private AcousticLocation currentLocation;
    private AcousticBands dryFrom = AcousticBands.One;
    private AcousticBands dryTarget = AcousticBands.One;
    private float dryProgress = 1f;
    private float lastSend;
    private float lastSendDistance;
    private readonly AcousticBarrierFilter barrierFilter;
    private readonly float[] barriered;
    private AcousticLocation barrierLocation;
    private bool barrierStarted;
    private Vector3 lastRoomSource = new Vector3(float.NaN);
    private Vector3 lastRoomListener;
    private Quaternion lastHead;

    internal SpatialEmitter(SpatialScene scene, ISampleProvider source, SpatialEmitterOptions options, EmitterOutputPath path)
    {
        this.scene = scene;
        Source = source;
        this.path = path;
        sourceChannels = source.WaveFormat.Channels;
        sourceChannel = options.SourceChannel ?? -1;
        int n = scene.SubBlockFrames;
        sourceScratch = sourceChannels > 1 ? new float[n * sourceChannels] : null;
        mono = new float[n];
        delayed = new float[n];
        wet = new float[n];
        dry = new float[n];
        barriered = new float[n];
        barrierFilter = new AcousticBarrierFilter(scene.SampleRate);
        bandFilter.Configure(scene.Settings.LowCrossoverHz, scene.Settings.HighCrossoverHz, scene.SampleRate);
        earlyOut = new[] { new float[n], new float[n] };
        for (int i = 0; i < patterns.Length; i++)
        {
            patterns[i] = new EarlyReflectionPattern(2);
        }

        for (int i = 0; i < locationVoices.Length; i++)
        {
            locationVoices[i] = new LocationVoice();
        }
        locationEvictFrames = Math.Max(1, scene.SampleRate / 50);

        control = new Control
        {
            Position = CheckFinite(options.Position, nameof(options.Position)),
            Orientation = options.Orientation,
            Velocity = options.Velocity ?? Vector3.Zero,
            HasVelocity = options.Velocity.HasValue,
            Motion = options.Motion,
            OrientationMode = CheckMode(options.OrientationMode),
            Gain = CheckGain(options.Gain, nameof(options.Gain)),
            Paused = options.StartPaused,
            SpatialBlend = CheckUnit(options.SpatialBlend, nameof(options.SpatialBlend)),
            Occlusion = CheckUnit(options.Occlusion, nameof(options.Occlusion)),
            Transmission = CheckBands(options.Transmission, nameof(options.Transmission)),
            ReverbSend = CheckGain(options.ReverbSend, nameof(options.ReverbSend)),
            Location = options.Location,
            DistanceModel = options.DistanceModel,
            AirAbsorption = options.AirAbsorption,
            Directivity = options.Directivity,
            DopplerEnabled = options.DopplerEnabled,
            RemoveWhenSourceEnds = options.RemoveWhenSourceEnds,
        };
        if (control.DopplerEnabled)
        {
            dopplerLine = scene.CreateDopplerLine();
            dopplerMix = 1f;
        }
        pauseLevel = control.Paused ? 0f : 1f;
        slot.Write(control);
        seen = control;
    }

    /// <summary>Gets the scene the emitter belongs to.</summary>
    public SpatialScene Scene => scene;

    /// <summary>Gets the emitter's source.</summary>
    public ISampleProvider Source { get; }

    /// <summary>Gets or sets the position, metres, world coordinates. Ignored while a <see cref="Motion"/> is set.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is not finite.</exception>
    public Vector3 Position
    {
        get { lock (gate) { return control.Position; } }
        set
        {
            CheckFinite(value, nameof(value));
            Change((ref Control c) => c.Position = value);
        }
    }

    /// <summary>Gets or sets the orientation (with the identity the emitter faces -Z). Used by <see cref="EmitterOrientationMode.Fixed"/>.</summary>
    public Quaternion Orientation
    {
        get { lock (gate) { return control.Orientation; } }
        set { Change((ref Control c) => c.Orientation = value); }
    }

    /// <summary>
    /// Gets or sets a velocity to report for a directly positioned emitter, metres per second; null
    /// (the default) measures it from position changes. It decides the facing direction under
    /// <see cref="EmitterOrientationMode.FaceDirectionOfTravel"/>; Doppler shifts follow the actual
    /// positions.
    /// </summary>
    public Vector3? Velocity
    {
        get { lock (gate) { return control.HasVelocity ? control.Velocity : null; } }
        set { Change((ref Control c) => { c.HasVelocity = value.HasValue; c.Velocity = value ?? Vector3.Zero; }); }
    }

    /// <summary>Sets the position and orientation together (handed over as one change).</summary>
    /// <param name="position">The position, metres.</param>
    /// <param name="orientation">The orientation.</param>
    /// <exception cref="ArgumentOutOfRangeException">The position is not finite.</exception>
    public void SetPose(Vector3 position, Quaternion orientation)
    {
        CheckFinite(position, nameof(position));
        Change((ref Control c) =>
        {
            c.Position = position;
            c.Orientation = orientation;
        });
    }

    /// <summary>
    /// Gets or sets a built-in motion; null to position the emitter directly. Assigning one (even
    /// the same instance again) restarts its clock at the scene's next sub-block.
    /// </summary>
    public SpatialMotion Motion
    {
        get { lock (gate) { return control.Motion; } }
        set { Change((ref Control c) => { c.Motion = value; c.MotionVersion++; }); }
    }

    /// <summary>Gets or sets which way the emitter faces.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Unknown mode.</exception>
    public EmitterOrientationMode OrientationMode
    {
        get { lock (gate) { return control.OrientationMode; } }
        set
        {
            CheckMode(value);
            Change((ref Control c) => c.OrientationMode = value);
        }
    }

    /// <summary>Gets or sets the linear gain (zero or more; glides to a new value).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The gain is negative or not finite.</exception>
    public float Gain
    {
        get { lock (gate) { return control.Gain; } }
        set
        {
            CheckGain(value, nameof(value));
            Change((ref Control c) => c.Gain = value);
        }
    }

    /// <summary>
    /// Gets or sets whether the emitter is paused: it fades out over the scene's pause fade and
    /// then costs nothing - its source is not read, so a paused recording resumes where it was.
    /// </summary>
    public bool IsPaused
    {
        get { lock (gate) { return control.Paused; } }
        set { Change((ref Control c) => c.Paused = value); }
    }

    /// <summary>
    /// Gets or sets the spatial blend: 0 = unspatialised (the source as it is, in both ears, with
    /// no distance, direction or room processing - only the gain), 1 = fully spatialised (the
    /// default). Between them the two are crossfaded; changes glide.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not 0 to 1.</exception>
    public float SpatialBlend
    {
        get { lock (gate) { return control.SpatialBlend; } }
        set
        {
            CheckUnit(value, nameof(value));
            Change((ref Control c) => c.SpatialBlend = value);
        }
    }

    /// <summary>
    /// Gets or sets how much of the direct sound is blocked by an obstacle, 0 (clear) to 1 (fully
    /// blocked). The blocked share passes through <see cref="Transmission"/>; the rest is
    /// unchanged. Supplied by the application (from its own geometry, or from
    /// <see cref="VolumetricOcclusion"/>); changes glide over the scene's occlusion smoothing time.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not 0 to 1.</exception>
    public float Occlusion
    {
        get { lock (gate) { return control.Occlusion; } }
        set
        {
            CheckUnit(value, nameof(value));
            Change((ref Control c) => c.Occlusion = value);
        }
    }

    /// <summary>
    /// Gets or sets what the obstacle lets through, per band (default nothing: occlusion 1 then
    /// silences the direct sound). A wall typically passes some lows and little else, for example
    /// <c>new ThreeBandGains(0.3f, 0.08f, 0.02f)</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A band is negative or not finite.</exception>
    public ThreeBandGains Transmission
    {
        get { lock (gate) { return control.Transmission; } }
        set
        {
            CheckBands(value, nameof(value));
            Change((ref Control c) => c.Transmission = value);
        }
    }

    /// <summary>
    /// Gets or sets the level at which the emitter feeds its acoustic location's shared reverb and its own
    /// early reflections (zero or more; default 1; 0 keeps it out of the room). Only heard when the scene
    /// or the emitter has a location. In a location with a barrier (a sound heard from inside something)
    /// the distance law scales the send to the reverb as well, since the emitter is outside that space.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not finite.</exception>
    public float ReverbSend
    {
        get { lock (gate) { return control.ReverbSend; } }
        set
        {
            CheckGain(value, nameof(value));
            Change((ref Control c) => c.ReverbSend = value);
        }
    }

    /// <summary>
    /// Gets or sets an acoustic location for this emitter alone, in place of the scene's - a sound heard
    /// in another room, through a door; null (the default) follows <see cref="SpatialScene.Location"/>.
    /// <see cref="AcousticLocation.None"/> means a dry emitter whatever the scene's location. Setting it
    /// builds that location's shared reverb on the calling thread if the scene has none for it yet, and
    /// the emitter crossfades to it.
    /// </summary>
    public AcousticLocation Location
    {
        get { lock (gate) { return control.Location; } }
        set
        {
            int delay = value != null && value.Kind != AcousticLocationKind.None ? scene.PrepareLocation(value) : 0;
            if (delay > 0)
            {
                EnsureEarlyReflections(delay);
            }

            Change((ref Control c) => c.Location = value);
        }
    }

    /// <summary>Gets or sets the distance law; null for the scene's.</summary>
    public DistanceModel DistanceModel
    {
        get { lock (gate) { return control.DistanceModel; } }
        set { Change((ref Control c) => c.DistanceModel = value); }
    }

    /// <summary>Gets or sets the air absorption; null for the scene's.</summary>
    public AirAbsorptionModel AirAbsorption
    {
        get { lock (gate) { return control.AirAbsorption; } }
        set { Change((ref Control c) => c.AirAbsorption = value); }
    }

    /// <summary>Gets or sets the directivity; null for omnidirectional.</summary>
    public DirectivityModel Directivity
    {
        get { lock (gate) { return control.Directivity; } }
        set { Change((ref Control c) => c.Directivity = value); }
    }

    /// <summary>
    /// Gets or sets whether the emitter is Doppler-shifted by its own and the listener's movement
    /// (default false). Switching crossfades over the scene's Doppler switch time. The first time
    /// it is switched on, its propagation delay line is allocated (on the calling thread).
    /// </summary>
    public bool DopplerEnabled
    {
        get { lock (gate) { return control.DopplerEnabled; } }
        set
        {
            lock (gate)
            {
                if (value && Volatile.Read(ref dopplerLine) == null)
                {
                    Volatile.Write(ref dopplerLine, scene.CreateDopplerLine());
                }
                control.DopplerEnabled = value;
                slot.Write(control);
            }
        }
    }

    /// <summary>Gets or sets whether the emitter removes itself once its source has ended and its last sound has played out.</summary>
    public bool RemoveWhenSourceEnds
    {
        get { lock (gate) { return control.RemoveWhenSourceEnds; } }
        set { Change((ref Control c) => c.RemoveWhenSourceEnds = value); }
    }

    /// <summary>Gets whether the source has ended (returned less than asked for).</summary>
    public bool HasSourceEnded => sourceEndedFlag;

    /// <summary>Gets whether the emitter has left the scene (removed, or ended with <see cref="RemoveWhenSourceEnds"/>).</summary>
    public bool IsRemoved => finished;

    /// <summary>
    /// Removes the emitter from its scene after a fade-out. Safe from any thread; does nothing once
    /// it has gone.
    /// </summary>
    /// <param name="fadeSeconds">How long the fade takes, seconds (0 = at the next sub-block, which may click).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fadeSeconds"/> is negative or not finite.</exception>
    public void Remove(double fadeSeconds = 0.01)
    {
        if (!(fadeSeconds >= 0.0) || double.IsInfinity(fadeSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds), fadeSeconds, "A fade must be zero or a positive, finite number of seconds.");
        }
        int frames = (int)Math.Min(int.MaxValue - 1, Math.Round(fadeSeconds * scene.SampleRate));
        Interlocked.Exchange(ref removeRequestFrames, frames);
    }

    private delegate void Mutation(ref Control c);

    // Control thread: makes sure the early-reflection lines reach this far (they only ever grow).
    internal void EnsureEarlyReflections(int maximumDelay)
    {
        lock (gate)
        {
            var existing = Volatile.Read(ref earlyRenderer);
            if (existing != null && existing.MaximumDelay >= maximumDelay)
            {
                return;
            }

            Volatile.Write(ref earlyRenderer, new EarlyReflectionRenderer(scene.SampleRate, maximumDelay, scene.Settings.HighCrossoverHz));
        }
    }

    private void Change(Mutation mutate)
    {
        lock (gate)
        {
            mutate(ref control);
            slot.Write(control);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Audio thread.
    // ------------------------------------------------------------------------------------------

    internal bool IsFinishedForAudio => finished;

    internal EmitterOutputPath OutputPath => path;

    internal void Render(long startFrame, int n)
    {
        if (finished)
        {
            return;
        }
        slot.TryRead(ref seen);
        int sampleRate = scene.SampleRate;
        var settings = scene.Settings;

        // Removal and pause fades (linear, as per-sub-block end values interpolated per sample).
        int request = Interlocked.Exchange(ref removeRequestFrames, -1);
        if (request >= 0)
        {
            if (request == 0)
            {
                Finish();
                return;
            }
            float step = 1f / request;
            removeStep = removing ? Math.Max(removeStep, step) : step;
            removing = true;
        }
        if (removing)
        {
            removeLevel = Math.Max(0f, removeLevel - n * removeStep);
        }
        float pauseTarget = seen.Paused ? 0f : 1f;
        int pauseFrames = scene.PauseFadeFrames;
        pauseLevel = pauseFrames == 0 || Math.Abs(pauseTarget - pauseLevel) <= n / (float)pauseFrames
            ? pauseTarget
            : pauseLevel + Math.Sign(pauseTarget - pauseLevel) * n / (float)pauseFrames;
        float fade = pauseLevel * removeLevel;
        if (fade == 0f && lastWetGain == 0f && lastDryGain == 0f && wetTail <= 0 && dryTail <= 0)
        {
            if (removing)
            {
                Finish();
            }
            return; // paused and silent: nothing is read and nothing is rendered
        }
        if (idle)
        {
            if (removing)
            {
                Finish();
            }
            return; // the source has ended and its tail has played out
        }

        // Where the emitter is (motion on the audio clock, or the given position).
        long endFrame = startFrame + n;
        float seconds = n / (float)sampleRate;
        SpatialListener listener = scene.Listener;
        if (seen.MotionVersion != seenMotionVersion)
        {
            seenMotionVersion = seen.MotionVersion;
            motionStartFrame = startFrame;
        }
        Vector3 position;
        Vector3 velocity;
        if (seen.Motion != null)
        {
            var sample = seen.Motion.Evaluate((endFrame - motionStartFrame) / (double)sampleRate);
            position = sample.Position;
            velocity = sample.Velocity;
            if (seen.Motion.RelativeToListener)
            {
                position += listener.RenderPosition;
                velocity += listener.RenderVelocity;
            }
            smoothedVelocity = velocity;
        }
        else
        {
            position = seen.Position;
            Vector3 measured = started ? (position - previousPosition) / seconds : Vector3.Zero;
            smoothedVelocity += (measured - smoothedVelocity) * SpatialDsp.SmoothingStep(n, 0.05, sampleRate);
            velocity = seen.HasVelocity ? seen.Velocity : smoothedVelocity;
        }
        previousPosition = position;

        // The source, exactly one sub-block.
        ReadSource(n);

        // Geometry.
        Vector3 listenerPosition = listener.RenderPosition;
        Vector3 offset = position - listenerPosition;
        float distance = offset.Length();
        Vector3 toListener = distance > 1e-6f ? -offset / distance : Vector3.Zero;
        Vector3 relative = Vector3.Transform(offset, listener.RenderInverseOrientation);
        var perspective = listener.RenderPerspective;
        if (perspective != null)
        {
            relative = perspective.Apply(relative); // flat-screen perspective correction (off by default)
        }
        var target = new HrtfRenderParameters(relative, distance);

        switch (seen.OrientationMode)
        {
            case EmitterOrientationMode.FaceDirectionOfTravel:
                float speed = velocity.Length();
                if (speed > 1e-3f)
                {
                    forward = velocity / speed;
                }
                else if (!started)
                {
                    forward = FacingOf(seen.Orientation);
                }
                break;
            case EmitterOrientationMode.FaceListener:
                if (distance > 1e-6f)
                {
                    forward = toListener;
                }
                break;
            default:
                forward = FacingOf(seen.Orientation);
                break;
        }
        float cosAngle = distance > 1e-6f ? Vector3.Dot(forward, toListener) : 1f;

        // Doppler: the propagation delay line, crossfaded when switched.
        ReadOnlySpan<float> source = mono.AsSpan(0, n);
        float dopplerTarget = seen.DopplerEnabled ? 1f : 0f;
        var line = Volatile.Read(ref dopplerLine);
        if (line != null && (dopplerMix != 0f || dopplerTarget != 0f))
        {
            if (dopplerMix == 0f)
            {
                line.Clear();
            }
            Span<float> shifted = delayed.AsSpan(0, n);
            line.Process(source, shifted, endFrame, position, listenerPosition);
            float mix0 = dopplerMix;
            int switchFrames = scene.DopplerSwitchFrames;
            dopplerMix = switchFrames == 0 || Math.Abs(dopplerTarget - dopplerMix) <= n / (float)switchFrames
                ? dopplerTarget
                : dopplerMix + Math.Sign(dopplerTarget - dopplerMix) * n / (float)switchFrames;
            if (!(mix0 == 1f && dopplerMix == 1f))
            {
                for (int i = 0; i < n; i++)
                {
                    float m = mix0 + (dopplerMix - mix0) * (i + 1) / n;
                    shifted[i] = mono[i] + (shifted[i] - mono[i]) * m;
                }
            }
            source = shifted;
        }

        // The acoustic location's barrier (a sound heard from inside something): it muffles everything
        // that follows - the direct sound and the send to the location's reverb and early reflections.
        // It glides with the location crossfade; with no barrier on either side it is skipped.
        source = ApplyBarrier(source, n);

        // Targets, then smoothing.
        float distanceGain = SpatialDsp.NonNegative((seen.DistanceModel ?? settings.DistanceModel).GetGain(distance));
        ThreeBandGains air = (seen.AirAbsorption ?? settings.AirAbsorption).GetGains(distance).Sanitised();
        ThreeBandGains directivity = seen.Directivity != null ? seen.Directivity.GetGains(cosAngle).Sanitised() : ThreeBandGains.One;
        float occlusion = Math.Clamp(seen.Occlusion, 0f, 1f);
        ThreeBandGains transmission = seen.Transmission;
        if (!started)
        {
            sGain = seen.Gain;
            sDistance = distanceGain;
            sAir = air;
            sDirectivity = directivity;
            sOcclusion = occlusion;
            sTransmission = transmission;
            sBlend = seen.SpatialBlend;
        }
        else
        {
            float kGain = scene.GainSmoothingStep;
            float kOcclusion = scene.OcclusionSmoothingStep;
            sGain = Approach(sGain, seen.Gain, kGain);
            sDistance = Approach(sDistance, distanceGain, kGain);
            sAir = Approach(sAir, air, kGain);
            sDirectivity = Approach(sDirectivity, directivity, kGain);
            sOcclusion = Approach(sOcclusion, occlusion, kOcclusion);
            sTransmission = Approach(sTransmission, transmission, kOcclusion);
            sBlend = Approach(sBlend, seen.SpatialBlend, scene.BlendSmoothingStep);
        }

        ThreeBandGains blocked = ThreeBandGains.Lerp(ThreeBandGains.One, sTransmission, sOcclusion);
        if (sOcclusion == 0f)
        {
            blocked = ThreeBandGains.One;
        }
        ThreeBandGains bands = sAir * sDirectivity * blocked;
        float wetGain = sGain * sDistance * sBlend * fade;
        float dryGain = sGain * (1f - sBlend) * fade;
        if (!started)
        {
            lastWetGain = wetGain;
            lastDryGain = dryGain;
            lastBands = bands;
        }

        // Acoustic location: the send to the location's shared reverb and this emitter's own early
        // reflections, from `source` (after Doppler, before occlusion and the band filters), scaled by
        // the reverb send, the gain, the blend and the fades - not by the distance law, which is what
        // makes the room grow louder relative to the direct sound as the emitter moves away.
        float send = seen.ReverbSend * sGain * sBlend * fade;
        AcousticBands dryBands = RenderLocation(source, send, sDistance, position, listener, n);
        if (dryBands != AcousticBands.One)
        {
            bands = bands * new ThreeBandGains(dryBands.Low, dryBands.Mid, dryBands.High);
        }

        if (!started)
        {
            lastBands = bands;
            started = true;
        }

        // The spatial share.
        bool spatialActive = Activity(lastWetGain, wetGain, ref wetTail, n);
        Span<float> wetSpan = wet.AsSpan(0, n);
        if (spatialActive)
        {
            bool filter = !(lastBands == ThreeBandGains.One && bands == ThreeBandGains.One);
            if (filter && !filterRunning)
            {
                bandFilter.Clear();
            }
            filterRunning = filter;
            float g0 = lastWetGain;
            float gStep = (wetGain - g0) / n;
            for (int i = 0; i < n; i++)
            {
                float x = source[i];
                if (filter)
                {
                    float t = (i + 1) / (float)n;
                    x = bandFilter.Process(x,
                        lastBands.Low + (bands.Low - lastBands.Low) * t,
                        lastBands.Mid + (bands.Mid - lastBands.Mid) * t,
                        lastBands.High + (bands.High - lastBands.High) * t);
                }
                wetSpan[i] = x * (g0 + gStep * (i + 1));
            }
        }
        else
        {
            filterRunning = false;
        }

        // The unspatialised share: the source before Doppler, scaled only by the gain.
        bool dryActive = Activity(lastDryGain, dryGain, ref dryTail, n);
        Span<float> drySpan = dry.AsSpan(0, n);
        if (dryActive)
        {
            float g0 = lastDryGain;
            float gStep = (dryGain - g0) / n;
            for (int i = 0; i < n; i++)
            {
                drySpan[i] = mono[i] * (g0 + gStep * (i + 1));
            }
        }

        path.Render(wetSpan, spatialActive, drySpan, dryActive, target);

        lastWetGain = wetGain;
        lastDryGain = dryGain;
        lastBands = bands;

        // The source's end: play out what is still in the delay lines, then leave or fall idle.
        if (sourceEnded)
        {
            if (endTail < 0)
            {
                int inFlight = line != null && dopplerMix > 0f ? (int)MathF.Ceiling(line.DelayFrames) + line.MarginFrames : 0;
                var reflections = Volatile.Read(ref earlyRenderer);
                int early = reflections != null && HasLocationBus() ? reflections.MaximumDelay : 0;
                endTail = inFlight + path.TailFrames + early + n;
            }
            endTail -= n;
            if (endTail <= 0)
            {
                if (seen.RemoveWhenSourceEnds)
                {
                    Finish();
                }
                else
                {
                    idle = true;
                }
            }
        }
        if (removing && removeLevel == 0f && lastWetGain == 0f && lastDryGain == 0f && wetTail <= 0 && dryTail <= 0)
        {
            Finish();
        }
    }

    // The barrier of the effective location (the emitter's own, else the scene's), gliding to a new one
    // over the location crossfade when the effective location changes.
    private ReadOnlySpan<float> ApplyBarrier(ReadOnlySpan<float> source, int n)
    {
        var effective = seen.Location ?? scene.RenderLocation;
        if (effective != null && effective.Kind == AcousticLocationKind.None)
        {
            effective = null;
        }

        if (!barrierStarted || !ReferenceEquals(effective, barrierLocation))
        {
            barrierFilter.SetTarget(effective?.Barrier, barrierStarted ? scene.LocationCrossfadeFrames : 0);
            barrierLocation = effective;
            barrierStarted = true;
        }

        if (!barrierFilter.IsActive)
        {
            return source;
        }

        Span<float> output = barriered.AsSpan(0, n);
        source.CopyTo(output);
        barrierFilter.Process(output);
        return output;
    }

    // The acoustic location's part of a sub-block: crossfades between locations when the effective one
    // changes, adds the send to each location's shared reverb, renders the early reflections into the
    // stage, and returns the direct-sound filter the location(s) ask for. For a location with a barrier
    // the source is OUTSIDE the listener's space and everything in that space is excited through the
    // barrier, so the distance law scales the send to its tail too (`distance` is the emitter's smoothed
    // distance gain); without one the send is as it always was.
    private AcousticBands RenderLocation(ReadOnlySpan<float> source, float send, float distance, Vector3 position, SpatialListener listener, int n)
    {
        var effective = seen.Location ?? scene.RenderLocation;
        if (effective != null && effective.Kind == AcousticLocationKind.None)
        {
            effective = null;
        }

        float sendStart = locationStarted ? lastSend : send;
        float distanceStart = locationStarted ? lastSendDistance : distance;
        if (!locationStarted)
        {
            // The first location applies from the first sample.
            currentLocation = effective;
            newestVoice = effective != null ? StartVoice(locationVoices[0], effective, 1f) : null;
            dryFrom = AcousticBands.One;
            dryTarget = effective?.DryBands ?? AcousticBands.One;
            dryProgress = 1f;
            locationStarted = true;
        }
        else if (!ReferenceEquals(effective, currentLocation))
        {
            ChangeLocation(effective);
        }

        // Each sounding location's fade: the newest in (sine), the others out (cosine), each from wherever
        // it had got to; one evicted from a full pool goes out fast.
        for (int v = 0; v < locationVoices.Length; v++)
        {
            var voice = locationVoices[v];
            if (!voice.Active)
            {
                continue;
            }

            float p0 = voice.Progress;
            float p1 = Math.Min(1f, p0 + n / (float)(voice.Fast ? locationEvictFrames : scene.LocationCrossfadeFrames));
            voice.Progress = p1;
            voice.Start = voice.Incoming ? MathF.Sin(p0 * MathF.PI / 2f) : MathF.Cos(p0 * MathF.PI / 2f);
            voice.End = voice.Incoming ? MathF.Sin(p1 * MathF.PI / 2f) : MathF.Cos(p1 * MathF.PI / 2f);
        }

        lastSend = send;
        lastSendDistance = distance;

        // The tails: the send into each sounding location's shared reverb, start and end of the
        // sub-block. (The early reflections need no such scaling: their levels are absolute, from the
        // emitter's true distance, whether it is inside the box or outside it.)
        for (int v = 0; v < locationVoices.Length; v++)
        {
            var voice = locationVoices[v];
            if (voice.Active && voice.Bus != null)
            {
                AddSend(voice.Bus, source,
                    sendStart * Outside(voice.Location, distanceStart) * voice.Start,
                    send * Outside(voice.Location, distance) * voice.End, n);
            }
        }

        // The early reflections: the newest location's, recomputed when the emitter or the listener
        // moves, then those of the locations still fading out, as they were.
        var renderer = Volatile.Read(ref earlyRenderer);
        if (renderer != renderingRenderer)
        {
            // The lines have grown (a location with a larger room): carry the sound they hold on.
            if (renderingRenderer != null && renderer != null)
            {
                renderer.ContinueFrom(renderingRenderer);
            }
            renderingRenderer = renderer;
        }

        if (renderer != null)
        {
            int count = 0;
            var newest = newestVoice;
            if (newest != null)
            {
                float in0 = newest.Start, in1 = newest.End;
                var head = listener.RenderInverseOrientation;
                var origin = scene.Settings.LocationOrigin;
                var roomSource = position - origin + newest.Location.DefaultListener;
                var roomListener = listener.RenderPosition - origin + newest.Location.DefaultListener;
                bool moved = !(Vector3.DistanceSquared(roomSource, lastRoomSource) < 1e-4f)
                    || Vector3.DistanceSquared(roomListener, lastRoomListener) >= 1e-4f
                    || MathF.Abs(Quaternion.Dot(head, lastHead)) < 0.99999f;
                if (moved)
                {
                    bool fresh = float.IsNaN(lastRoomSource.X);
                    int next = fresh ? newest.Pattern : FreePattern();
                    patterns[next].Compute(newest.Location, roomSource, roomListener, head, scene.SampleRate,
                        relativeToDirect: false, renderer.MaximumDelay, Vector3.Distance(position, listener.RenderPosition));
                    if (!fresh)
                    {
                        // Moved: the old pattern out, the new one in, over this sub-block.
                        patternGains[count++] = new EarlyReflectionPatternGain(patterns[newest.Pattern], sendStart * in0, 0f);
                        patternGains[count++] = new EarlyReflectionPatternGain(patterns[next], 0f, send * in1);
                        newest.Pattern = next;
                    }
                    else
                    {
                        patternGains[count++] = new EarlyReflectionPatternGain(patterns[newest.Pattern], sendStart * in0, send * in1);
                    }

                    lastRoomSource = roomSource;
                    lastRoomListener = roomListener;
                    lastHead = head;
                }
                else
                {
                    patternGains[count++] = new EarlyReflectionPatternGain(patterns[newest.Pattern], sendStart * in0, send * in1);
                }
            }

            for (int v = 0; v < locationVoices.Length; v++)
            {
                var voice = locationVoices[v];
                if (voice.Active && voice != newest && voice.Pattern >= 0 && voice.Bus != null)
                {
                    patternGains[count++] = new EarlyReflectionPatternGain(patterns[voice.Pattern], sendStart * voice.Start, send * voice.End);
                }
            }

            Array.Clear(earlyOut[0], 0, n);
            Array.Clear(earlyOut[1], 0, n);
            renderer.Render(source, earlyOut, 0, patternGains.AsSpan(0, count));
            if (count > 0)
            {
                path.AddBed(earlyOut, n);
            }
        }

        // The locations that have faded out leave the pool.
        for (int v = 0; v < locationVoices.Length; v++)
        {
            var voice = locationVoices[v];
            if (voice.Active && voice != newestVoice && voice.Progress >= 1f)
            {
                voice.Clear();
            }
        }

        // The direct-sound filter glides from wherever it was to the newest location's.
        float d1 = Math.Min(1f, dryProgress + n / (float)scene.LocationCrossfadeFrames);
        dryProgress = d1;
        var dry = Lerp(dryFrom, dryTarget, d1);
        if (d1 >= 1f)
        {
            dryFrom = AcousticBands.One;
        }

        return dry;
    }

    // A change of the effective location (audio thread). The location sounding now fades out from
    // wherever its fade had got to - the fades already under way carry on - and the new one fades in; a
    // location still fading out that is asked for again turns round where it is. When the pool is full
    // the change waits (at most the 20 ms in which the quietest location still fading goes out).
    private void ChangeLocation(AcousticLocation effective)
    {
        LocationVoice target = null;
        LocationVoice free = null;
        for (int v = 0; v < locationVoices.Length; v++)
        {
            var voice = locationVoices[v];
            if (voice.Active && effective != null && ReferenceEquals(voice.Location, effective))
            {
                target = voice;
            }
            else if (!voice.Active && free == null)
            {
                free = voice;
            }
        }

        if (effective != null && target == null && free == null)
        {
            EvictQuietest();
            return;
        }

        if (newestVoice != null)
        {
            newestVoice.Progress = 1f - newestVoice.Progress; // the same gain, now on its way out
            newestVoice.Incoming = false;
        }

        // The direct-sound filter: from the location just left when it had arrived, else from where its
        // glide had got to.
        dryFrom = dryProgress >= 1f ? currentLocation?.DryBands ?? AcousticBands.One : Lerp(dryFrom, dryTarget, dryProgress);
        dryTarget = effective?.DryBands ?? AcousticBands.One;
        dryProgress = 0f;

        if (target != null)
        {
            target.Progress = 1f - target.Progress; // the same gain, now on its way back in
            target.Incoming = true;
            target.Fast = false;
            newestVoice = target;
            lastRoomSource = new Vector3(float.PositiveInfinity); // recompute, crossfading from its old pattern
        }
        else
        {
            newestVoice = effective != null ? StartVoice(free, effective, 0f) : null;
        }

        currentLocation = effective;
    }

    private LocationVoice StartVoice(LocationVoice voice, AcousticLocation location, float progress)
    {
        voice.Active = true;
        voice.Location = location;
        voice.Bus = scene.FindBus(location);
        voice.Pattern = -1;
        voice.Pattern = FreePattern();
        voice.Progress = progress;
        voice.Incoming = true;
        voice.Fast = false;
        lastRoomSource = new Vector3(float.NaN); // compute for the new room
        return voice;
    }

    // The pool is full: the quietest location still fading out goes out over 20 ms (one at a time).
    private void EvictQuietest()
    {
        LocationVoice quietest = null;
        for (int v = 0; v < locationVoices.Length; v++)
        {
            var voice = locationVoices[v];
            if (!voice.Active || voice == newestVoice)
            {
                continue;
            }

            if (voice.Fast)
            {
                return;
            }

            if (quietest == null || voice.Progress > quietest.Progress)
            {
                quietest = voice;
            }
        }

        if (quietest != null)
        {
            quietest.Fast = true;
        }
    }

    private bool HasLocationBus()
    {
        for (int v = 0; v < locationVoices.Length; v++)
        {
            if (locationVoices[v].Active && locationVoices[v].Bus != null)
            {
                return true;
            }
        }

        return false;
    }

    // How many locations are sounding for this emitter (tests).
    internal int ActiveLocationCount
    {
        get
        {
            int count = 0;
            for (int v = 0; v < locationVoices.Length; v++)
            {
                if (locationVoices[v].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    // What scales a location's send besides the send itself: the distance law for a location with a
    // barrier (the source is outside), exactly 1 otherwise.
    private static float Outside(AcousticLocation location, float distance) =>
        location != null && location.Barrier.HasValue ? distance : 1f;

    private static void AddSend(SceneLocationBus bus, ReadOnlySpan<float> source, float g0, float g1, int n)
    {
        if (g0 == 0f && g1 == 0f)
        {
            return;
        }

        float[] target = bus.Send;
        float step = (g1 - g0) / n;
        for (int i = 0; i < n; i++)
        {
            target[i] += source[i] * (g0 + step * (i + 1));
        }

        bus.HasInput = true;
    }

    // An early-reflection pattern no sounding location uses.
    private int FreePattern()
    {
        for (int i = 0; i < patterns.Length; i++)
        {
            bool used = false;
            for (int v = 0; v < locationVoices.Length; v++)
            {
                if (locationVoices[v].Active && locationVoices[v].Pattern == i)
                {
                    used = true;
                }
            }

            if (!used)
            {
                return i;
            }
        }

        return 0; // cannot happen: there is one pattern more than voices
    }

    // One location sounding for this emitter (audio thread).
    private sealed class LocationVoice
    {
        public bool Active;
        public AcousticLocation Location;
        public SceneLocationBus Bus;
        public int Pattern = -1;
        public float Progress;
        public bool Incoming;
        public bool Fast;
        public float Start;
        public float End;

        public void Clear()
        {
            Active = false;
            Location = null;
            Bus = null;
            Pattern = -1;
            Fast = false;
        }
    }

    private static AcousticBands Lerp(AcousticBands a, AcousticBands b, float t) =>
        new AcousticBands(a.Low + (b.Low - a.Low) * t, a.Mid + (b.Mid - a.Mid) * t, a.High + (b.High - a.High) * t);

    private void ReadSource(int n)
    {
        Span<float> output = mono.AsSpan(0, n);
        if (sourceEnded)
        {
            output.Clear();
            return;
        }

        if (sourceChannels == 1)
        {
            int filled = Fill(Source, output);
            if (filled < n)
            {
                output.Slice(filled).Clear();
                EndSource();
            }
            return;
        }

        Span<float> frames = sourceScratch.AsSpan(0, n * sourceChannels);
        int got = Fill(Source, frames) / sourceChannels;
        if (got < n)
        {
            frames.Slice(got * sourceChannels).Clear();
            EndSource();
        }
        if (sourceChannel >= 0)
        {
            for (int i = 0; i < n; i++)
            {
                output[i] = frames[i * sourceChannels + sourceChannel];
            }
        }
        else
        {
            float scale = 1f / sourceChannels;
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                int baseIndex = i * sourceChannels;
                for (int c = 0; c < sourceChannels; c++)
                {
                    sum += frames[baseIndex + c];
                }
                output[i] = sum * scale;
            }
        }
    }

    private static int Fill(ISampleProvider provider, Span<float> buffer)
    {
        int filled = 0;
        while (filled < buffer.Length)
        {
            int read = provider.Read(buffer.Slice(filled));
            if (read <= 0)
            {
                break;
            }
            filled += read;
        }
        return filled;
    }

    private void EndSource()
    {
        sourceEnded = true;
        sourceEndedFlag = true;
    }

    private void Finish()
    {
        finished = true;
    }

    private bool Activity(float startGain, float endGain, ref int tail, int n)
    {
        if (startGain != 0f || endGain != 0f)
        {
            tail = path.TailFrames;
            return true;
        }
        if (tail > 0)
        {
            tail -= n;
            return true;
        }
        return false;
    }

    private static Vector3 FacingOf(Quaternion orientation)
    {
        float length = orientation.Length();
        if (!(length > 1e-6f) || !float.IsFinite(length))
        {
            return -Vector3.UnitZ;
        }
        return Vector3.Transform(-Vector3.UnitZ, Quaternion.Multiply(orientation, 1f / length));
    }

    private static float Approach(float value, float target, float k)
    {
        float next = value + (target - value) * k;
        return MathF.Abs(target - next) < Snap ? target : next;
    }

    private static ThreeBandGains Approach(ThreeBandGains value, ThreeBandGains target, float k) => new ThreeBandGains(
        Approach(value.Low, target.Low, k), Approach(value.Mid, target.Mid, k), Approach(value.High, target.High, k));

    private static Vector3 CheckFinite(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new ArgumentOutOfRangeException(name, value, "A position must be finite.");
        }
        return value;
    }

    private static float CheckGain(float value, string name)
    {
        if (!(value >= 0f) || float.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "The value must be zero or a positive, finite number.");
        }
        return value;
    }

    private static float CheckUnit(float value, string name)
    {
        if (!(value >= 0f && value <= 1f))
        {
            throw new ArgumentOutOfRangeException(name, value, "The value must be 0 to 1.");
        }
        return value;
    }

    private static ThreeBandGains CheckBands(ThreeBandGains value, string name)
    {
        CheckGain(value.Low, name);
        CheckGain(value.Mid, name);
        CheckGain(value.High, name);
        return value;
    }

    private static EmitterOrientationMode CheckMode(EmitterOrientationMode value)
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown orientation mode.");
        }
        return value;
    }
}
