using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Wave.SampleProviders;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// The settings a <see cref="SpatialScene"/> is created with. Every property has a sensible
/// default; set only what you want to change.
/// </summary>
/// <remarks>
/// The scene validates and copies the object when it is created: changing it afterwards changes
/// nothing. Settings that can change while a scene plays are properties of the scene, the
/// listener or the emitters instead.
/// </remarks>
public sealed class SpatialSceneOptions
{
    /// <summary>
    /// Gets or sets how many frames the scene renders between parameter updates (default 32;
    /// 1 to 1024). Positions, gains and directions are recomputed once per sub-block and
    /// interpolated per sample within it; smaller is finer and costs more.
    /// </summary>
    public int SubBlockFrames { get; set; } = 32;

    /// <summary>Gets or sets how the scene renders to its output (default <see cref="SpatialOutputMode.Headphones"/>).</summary>
    public SpatialOutputMode OutputMode { get; set; } = SpatialOutputMode.Headphones;

    /// <summary>
    /// Gets or sets the loudspeaker layout for <see cref="SpatialOutputMode.Speakers"/> (null, the default,
    /// for <see cref="SpeakerLayout.Stereo"/>): the scene outputs its channels, in its channel order.
    /// Ignored in the headphone modes.
    /// </summary>
    public SpeakerLayout SpeakerLayout { get; set; }

    /// <summary>
    /// Gets or sets the level at which every emitter (spatial and unspatialised share alike) is sent,
    /// low-passed at <see cref="LfeCrossoverHz"/>, to the layout's LFE channel(s) in
    /// <see cref="SpatialOutputMode.Speakers"/> (default 0: the LFE stays silent; 0 to 4).
    /// </summary>
    public float LfeLevel { get; set; }

    /// <summary>Gets or sets the LFE send's low-pass cut-off, Hz (default 120; 20 to 500).</summary>
    public float LfeCrossoverHz { get; set; } = 120f;

    /// <summary>
    /// Gets or sets the Ambisonic order of <see cref="SpatialOutputMode.AmbisonicHeadphones"/> (default 3;
    /// 1 to 3): higher is sharper and costs more (8, 12 or 32 virtual loudspeakers).
    /// </summary>
    public int AmbisonicOrder { get; set; } = 3;

    /// <summary>Gets or sets the head-related model the scene starts with; null for <see cref="AnalyticHeadModel.Default"/>.</summary>
    public HrtfModel Hrtf { get; set; }

    /// <summary>Gets or sets the distance law for emitters that do not set their own; null for <see cref="DistanceModel.Default"/>.</summary>
    public DistanceModel DistanceModel { get; set; }

    /// <summary>Gets or sets the air absorption for emitters that do not set their own; null for <see cref="AirAbsorptionModel.Default"/>.</summary>
    public AirAbsorptionModel AirAbsorption { get; set; }

    /// <summary>Gets or sets the crossover between the low and mid bands of every three-band gain, Hz (default 500).</summary>
    public float LowCrossoverHz { get; set; } = 500f;

    /// <summary>Gets or sets the crossover between the mid and high bands of every three-band gain, Hz (default 4000).</summary>
    public float HighCrossoverHz { get; set; } = 4000f;

    /// <summary>
    /// Gets or sets the time constant with which gains, distance, air absorption and directivity
    /// follow their targets, seconds (default 0.008).
    /// </summary>
    public double GainSmoothingSeconds { get; set; } = 0.008;

    /// <summary>Gets or sets the time constant with which occlusion and transmission follow their targets, seconds (default 0.05).</summary>
    public double OcclusionSmoothingSeconds { get; set; } = 0.05;

    /// <summary>Gets or sets the time constant with which the spatial blend follows its target, seconds (default 0.05).</summary>
    public double SpatialBlendSmoothingSeconds { get; set; } = 0.05;

    /// <summary>Gets or sets how long a change of head-related model crossfades, seconds (default 0.1).</summary>
    public double HrtfCrossfadeSeconds { get; set; } = 0.1;

    /// <summary>Gets or sets how long pausing or resuming an emitter fades, seconds (default 0.01).</summary>
    public double PauseFadeSeconds { get; set; } = 0.01;

    /// <summary>Gets or sets the speed of sound for Doppler shifts, metres per second (default 343).</summary>
    public float SpeedOfSound { get; set; } = 343f;

    /// <summary>
    /// Gets or sets the time constant with which an emitter's propagation delay follows its
    /// distance, seconds (default 0.03). It keeps small, jittery position updates (a tracked head)
    /// from wobbling the pitch; a steady movement still gets its exact Doppler shift.
    /// </summary>
    public double DopplerSmoothingSeconds { get; set; } = 0.03;

    /// <summary>
    /// Gets or sets the largest pitch ratio a Doppler shift may reach, up or down (default 2: at
    /// most an octave up or down; at least 1.001).
    /// </summary>
    public float DopplerMaxPitchRatio { get; set; } = 2f;

    /// <summary>
    /// Gets or sets the longest propagation delay an emitter's Doppler line holds, seconds (default
    /// 0.5, about 171 m at 343 m/s). Further sources are held at this delay. Each Doppler-enabled
    /// emitter allocates this much audio (96 KB at 48 kHz) when Doppler is first switched on.
    /// </summary>
    public double DopplerMaxDelaySeconds { get; set; } = 0.5;

    /// <summary>
    /// Gets or sets how the Doppler line is read between samples (default
    /// <see cref="SampleInterpolation.CatmullRom"/>; <see cref="SampleInterpolation.WindowedSinc"/>
    /// is cleaner for bright sounds moving fast and costs much more).
    /// </summary>
    public SampleInterpolation DopplerInterpolation { get; set; } = SampleInterpolation.CatmullRom;

    /// <summary>Gets or sets how long switching an emitter's Doppler on or off crossfades, seconds (default 0.02).</summary>
    public double DopplerSwitchSeconds { get; set; } = 0.02;

    /// <summary>
    /// Gets or sets the acoustic location the scene starts in; null (the default) for none. See
    /// <see cref="SpatialScene.Location"/>.
    /// </summary>
    public AcousticLocation Location { get; set; }

    /// <summary>
    /// Gets or sets how long a change of acoustic location crossfades, seconds (default 1): the sends
    /// move from the old location's reverb to the new one's over this time, and the old tail rings on.
    /// </summary>
    public double LocationCrossfadeSeconds { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets where the acoustic location's room sits in the world: the world position that is the
    /// location's default listening position (near the middle of the room, at ear height). Default the
    /// origin - so a listener at the origin stands near the middle of the room. Emitter and listener
    /// positions are taken into the room relative to this point (and kept inside it) for the early
    /// reflections.
    /// </summary>
    public Vector3 LocationOrigin { get; set; }

    internal SpatialSceneOptions Validated()
    {
        var copy = (SpatialSceneOptions)MemberwiseClone();
        if (copy.SubBlockFrames < 1 || copy.SubBlockFrames > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(SubBlockFrames), SubBlockFrames, "The sub-block must be 1 to 1024 frames.");
        }
        if (!Enum.IsDefined(copy.OutputMode))
        {
            throw new ArgumentOutOfRangeException(nameof(OutputMode), OutputMode, "Unknown output mode.");
        }
        if (!(copy.LowCrossoverHz >= 20f && copy.HighCrossoverHz > copy.LowCrossoverHz && copy.HighCrossoverHz <= 20000f))
        {
            throw new ArgumentOutOfRangeException(nameof(LowCrossoverHz), LowCrossoverHz, "The crossovers must satisfy 20 <= low < high <= 20000 Hz.");
        }
        Seconds(copy.GainSmoothingSeconds, nameof(GainSmoothingSeconds));
        Seconds(copy.OcclusionSmoothingSeconds, nameof(OcclusionSmoothingSeconds));
        Seconds(copy.SpatialBlendSmoothingSeconds, nameof(SpatialBlendSmoothingSeconds));
        Seconds(copy.HrtfCrossfadeSeconds, nameof(HrtfCrossfadeSeconds));
        Seconds(copy.PauseFadeSeconds, nameof(PauseFadeSeconds));
        Seconds(copy.DopplerSmoothingSeconds, nameof(DopplerSmoothingSeconds));
        Seconds(copy.DopplerSwitchSeconds, nameof(DopplerSwitchSeconds));
        Seconds(copy.LocationCrossfadeSeconds, nameof(LocationCrossfadeSeconds));
        if (!(float.IsFinite(copy.LocationOrigin.X) && float.IsFinite(copy.LocationOrigin.Y) && float.IsFinite(copy.LocationOrigin.Z)))
        {
            throw new ArgumentOutOfRangeException(nameof(LocationOrigin), LocationOrigin, "The location origin must be finite.");
        }
        if (!(copy.SpeedOfSound >= 1f && copy.SpeedOfSound <= 100000f))
        {
            throw new ArgumentOutOfRangeException(nameof(SpeedOfSound), SpeedOfSound, "The speed of sound must be 1 to 100000 m/s.");
        }
        if (!(copy.DopplerMaxPitchRatio >= 1.001f && copy.DopplerMaxPitchRatio <= 16f))
        {
            throw new ArgumentOutOfRangeException(nameof(DopplerMaxPitchRatio), DopplerMaxPitchRatio, "The Doppler pitch limit must be 1.001 to 16.");
        }
        if (!(copy.DopplerMaxDelaySeconds > 0.0 && copy.DopplerMaxDelaySeconds <= 10.0))
        {
            throw new ArgumentOutOfRangeException(nameof(DopplerMaxDelaySeconds), DopplerMaxDelaySeconds, "The Doppler delay limit must be above 0 and at most 10 seconds.");
        }
        if (!Enum.IsDefined(copy.DopplerInterpolation))
        {
            throw new ArgumentOutOfRangeException(nameof(DopplerInterpolation), DopplerInterpolation, "Unknown interpolation.");
        }
        if (!(copy.LfeLevel >= 0f && copy.LfeLevel <= 4f))
        {
            throw new ArgumentOutOfRangeException(nameof(LfeLevel), LfeLevel, "The LFE level must be 0 to 4.");
        }
        if (!(copy.LfeCrossoverHz >= 20f && copy.LfeCrossoverHz <= 500f))
        {
            throw new ArgumentOutOfRangeException(nameof(LfeCrossoverHz), LfeCrossoverHz, "The LFE crossover must be 20 to 500 Hz.");
        }
        if (copy.AmbisonicOrder < 1 || copy.AmbisonicOrder > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(AmbisonicOrder), AmbisonicOrder, "The Ambisonic order must be 1 to 3.");
        }
        copy.SpeakerLayout ??= SpeakerLayout.Stereo;
        copy.Hrtf ??= AnalyticHeadModel.Default;
        copy.DistanceModel ??= DistanceModel.Default;
        copy.AirAbsorption ??= AirAbsorptionModel.Default;
        return copy;
    }

    private static void Seconds(double value, string name)
    {
        if (!(value >= 0.0 && value <= 60.0))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be 0 to 60 seconds.");
        }
    }
}
