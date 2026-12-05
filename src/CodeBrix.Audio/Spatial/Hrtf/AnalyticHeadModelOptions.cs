namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// The settings of an <see cref="AnalyticHeadModel"/>. Every default is the value the model was
/// tuned with by ear on headphones and a headset.
/// </summary>
/// <remarks>
/// Set the properties, then pass the object to <see cref="AnalyticHeadModel(AnalyticHeadModelOptions)"/>,
/// which validates and copies them: changing the object afterwards changes nothing.
/// </remarks>
public sealed class AnalyticHeadModelOptions
{
    /// <summary>Gets or sets the head radius, metres (default 0.0875). Scales the interaural time difference and the head shadow.</summary>
    public float HeadRadius { get; set; } = 0.0875f;

    /// <summary>Gets or sets the speed of sound used for the head's time differences, metres per second (default 343).</summary>
    public float SpeedOfSound { get; set; } = 343f;

    /// <summary>
    /// Gets or sets the time constant with which the model's parameters follow a moving source,
    /// seconds (default 0.008). Shorter follows faster; longer is smoother.
    /// </summary>
    public float SmoothingSeconds { get; set; } = 0.008f;

    /// <summary>Gets or sets the rear cue (default: 8 dB high cut, 2 dB level drop straight behind).</summary>
    public RearCue RearCue { get; set; } = RearCue.Default;

    /// <summary>
    /// Gets or sets the depth of the pinna notch (a short comb that dips the upper treble, moving
    /// with elevation), 0 to 1 (default 0.35; 0 turns it off).
    /// </summary>
    public float PinnaNotchDepth { get; set; } = 0.35f;

    /// <summary>Gets or sets the pinna notch frequency for a source on the horizontal plane, Hz (default 7600).</summary>
    public float PinnaNotchCentreHz { get; set; } = 7600f;

    /// <summary>
    /// Gets or sets how far the notch moves with elevation, Hz (default 2400): up by this much at
    /// 60 degrees above and more, down by it at 60 degrees below and more.
    /// </summary>
    public float PinnaNotchSpanHz { get; set; } = 2400f;

    /// <summary>
    /// Gets or sets the head shadow's strongest high-frequency cut, as Brown and Duda's alpha at the
    /// most shadowed angle, 0.01 to 1 (default 0.1; smaller = darker on the far side).
    /// </summary>
    public float ShadowMinimumAlpha { get; set; } = 0.1f;

    /// <summary>Gets or sets the angle from the ear's axis at which the shadow is darkest, degrees (default 150).</summary>
    public float ShadowMinimumAngleDegrees { get; set; } = 150f;

    /// <summary>
    /// Gets or sets the strength of the direction colouring - a presence lift for sources in front,
    /// a low-mid lift behind, an upper-treble lift above - as a factor of the tuned amounts
    /// (default 1; 0 turns it off).
    /// </summary>
    public float ColouringStrength { get; set; } = 1f;

    /// <summary>
    /// Gets or sets whether a close source is louder in the nearer ear (each ear's level follows
    /// its own distance), default true.
    /// </summary>
    public bool NearFieldEarLevels { get; set; } = true;

    /// <summary>Gets or sets the distance below which the near-field ear levels stop changing, metres (default 0.5).</summary>
    public float NearFieldMinimumDistance { get; set; } = 0.5f;

    internal AnalyticHeadModelOptions Clone() => (AnalyticHeadModelOptions)MemberwiseClone();
}
