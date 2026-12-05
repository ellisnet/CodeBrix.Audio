namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// How a <see cref="SamplePlayback"/> reads its recording between samples when the playback rate
/// is not exactly the recording's own.
/// </summary>
/// <remarks>
/// Either way, a play whose effective rate is exactly 1 (same rate, no transposition, whole-sample
/// start) copies the recording sample for sample.
/// </remarks>
public enum SampleInterpolation
{
    /// <summary>
    /// Cubic (Catmull-Rom) interpolation from four neighbouring samples - the default. Cheap and
    /// clean for small transpositions. It does not band-limit, so transposing bright material up a
    /// long way lets some high content fold back as faint inharmonic tones.
    /// </summary>
    CatmullRom = 0,

    /// <summary>
    /// Kaiser-windowed sinc interpolation from 64 neighbouring samples (more when transposing up).
    /// Several times the cost of <see cref="CatmullRom"/>; flatter to the top of the audio band, and
    /// when transposing up it filters out what would otherwise fold back (fully up to four times
    /// the recording's rate, partly beyond). Offered for comparison and for material where the
    /// difference can be heard.
    /// </summary>
    WindowedSinc = 1,
}
