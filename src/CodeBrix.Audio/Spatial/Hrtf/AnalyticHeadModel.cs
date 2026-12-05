using System;
using CodeBrix.Audio.Spatial.Internal;

namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// The built-in head-related model: a parametric head, with no measured data and so no data
/// licence. It is the default for every scene.
/// </summary>
/// <remarks>
/// <para>
/// Per source it applies, in order: four direction-dependent colouring filters (a presence lift
/// for sources in front, a low-mid lift behind, the rear high cut, an upper-treble lift above); a
/// pinna notch (a short feed-forward comb whose frequency rises with elevation); the interaural
/// time difference from Woodworth's formula, as ONE fractional delay line read once per ear; Brown
/// and Duda's first-order head-shadow filter per ear; the near-field level of each ear; and the
/// rear level cue. Parameters are recomputed for every block from the source's direction,
/// approached with <see cref="AnalyticHeadModelOptions.SmoothingSeconds"/> and interpolated per
/// sample, so fast head turns and moving sources stay click-free.
/// </para>
/// <para>
/// It costs a few dozen operations per sample per source. Its latency is the delay that makes
/// the interaural time difference possible: half the largest time difference plus 4 frames (20
/// frames at 48 kHz with the default head).
/// </para>
/// <para>
/// This model was tuned by ear on headphones and on a VR headset; those settings are the defaults
/// of <see cref="AnalyticHeadModelOptions"/>.
/// Immutable and thread-safe.
/// </para>
/// </remarks>
public sealed class AnalyticHeadModel : HrtfModel
{
    private readonly AnalyticHeadModelOptions options;

    /// <summary>Creates the model with its default settings.</summary>
    public AnalyticHeadModel()
        : this(new AnalyticHeadModelOptions())
    {
    }

    /// <summary>Creates the model with the given settings (copied).</summary>
    /// <param name="options">The settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is out of range.</exception>
    public AnalyticHeadModel(AnalyticHeadModelOptions options)
    {
        if (options == null)
        {
            throw new ArgumentNullException(nameof(options));
        }
        Validate(options);
        this.options = options.Clone();
    }

    /// <summary>Gets the model with its default settings.</summary>
    public static AnalyticHeadModel Default { get; } = new AnalyticHeadModel();

    /// <inheritdoc />
    public override string Name => "Analytic head model";

    /// <summary>Gets a copy of the model's settings.</summary>
    public AnalyticHeadModelOptions Options => options.Clone();

    /// <summary>
    /// Woodworth's interaural time difference for a lateral angle, in seconds: <c>(a/c)(psi + sin psi)</c>.
    /// </summary>
    /// <param name="lateralRadians">The angle from the median plane, radians (positive: towards the right ear).</param>
    /// <param name="headRadius">The head radius, metres.</param>
    /// <param name="speedOfSound">The speed of sound, metres per second.</param>
    /// <returns>Seconds by which the far ear lags the near one (positive: the left ear lags).</returns>
    public static float WoodworthItdSeconds(float lateralRadians, float headRadius = 0.0875f, float speedOfSound = 343f) =>
        headRadius / speedOfSound * (lateralRadians + MathF.Sin(lateralRadians));

    /// <inheritdoc />
    public override HrtfRenderer CreateRenderer(HrtfRendererSetup setup)
    {
        if (setup.SampleRate <= 0 || setup.MaxFramesPerCall <= 0)
        {
            throw new ArgumentException("The setup must have a positive sample rate and block size.", nameof(setup));
        }
        return new AnalyticHeadRenderer(options, setup.SampleRate);
    }

    private static void Validate(AnalyticHeadModelOptions o)
    {
        Range(o.HeadRadius, 0.01f, 1f, nameof(o.HeadRadius));
        Range(o.SpeedOfSound, 1f, 10000f, nameof(o.SpeedOfSound));
        Range(o.SmoothingSeconds, 0f, 10f, nameof(o.SmoothingSeconds));
        Range(o.RearCue.HighCutDb, 0f, 40f, "RearCue.HighCutDb");
        Range(o.RearCue.LevelDb, 0f, 40f, "RearCue.LevelDb");
        Range(o.PinnaNotchDepth, 0f, 1f, nameof(o.PinnaNotchDepth));
        Range(o.PinnaNotchCentreHz, 1000f, 20000f, nameof(o.PinnaNotchCentreHz));
        Range(o.PinnaNotchSpanHz, 0f, o.PinnaNotchCentreHz - 500f, nameof(o.PinnaNotchSpanHz));
        Range(o.ShadowMinimumAlpha, 0.01f, 1f, nameof(o.ShadowMinimumAlpha));
        Range(o.ShadowMinimumAngleDegrees, 90f, 180f, nameof(o.ShadowMinimumAngleDegrees));
        Range(o.ColouringStrength, 0f, 4f, nameof(o.ColouringStrength));
        Range(o.NearFieldMinimumDistance, 0.01f, 100f, nameof(o.NearFieldMinimumDistance));
    }

    private static void Range(float value, float min, float max, string name)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be from {min} to {max}.");
        }
    }
}
