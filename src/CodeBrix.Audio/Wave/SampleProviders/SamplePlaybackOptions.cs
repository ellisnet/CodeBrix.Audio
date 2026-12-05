namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// How one play of a <see cref="SampleBuffer"/> sounds: its rate, gain, start point, looping,
/// channel choice, interpolation and optional random variation.
/// </summary>
/// <remarks>
/// The options are read when a play starts and are not kept, so one instance can be changed and
/// reused for play after play (starting a play allocates nothing). The defaults play the recording
/// once, as recorded, from the start, on all its channels.
/// </remarks>
public sealed class SamplePlaybackOptions
{
    /// <summary>
    /// Gets or sets the playback rate as a ratio of the recording's own speed (default 1). 2 plays
    /// an octave up and twice as fast, 0.5 an octave down and half as fast;
    /// <see cref="PitchRatio.FromSemitones"/> converts from an interval. When the output runs at a
    /// different sample rate from the recording, the play folds that difference in as well, so 1
    /// always means "at the recorded pitch". Must be positive.
    /// </summary>
    public double Rate { get; set; } = 1.0;

    /// <summary>Gets or sets the linear gain (default 1; 0.5 is about -6 dB). Must not be negative.</summary>
    public float Gain { get; set; } = 1f;

    /// <summary>
    /// Gets or sets where in the recording the play starts, in seconds of the recording (default 0).
    /// A start at or beyond the end of a recording that does not loop plays nothing.
    /// </summary>
    public double StartOffsetSeconds { get; set; }

    /// <summary>
    /// Gets or sets a wait, in seconds of output, before the play starts sounding (default 0). It is
    /// counted in output samples from the first block the play renders, so several plays started
    /// together with different delays keep their spacing to the sample.
    /// </summary>
    public double DelaySeconds { get; set; }

    /// <summary>
    /// Gets or sets a fade-in, in seconds of output, at the start of the play (default 0: none).
    /// Useful when <see cref="StartOffsetSeconds"/> or a variation starts the play part-way into a
    /// sound, which would otherwise begin with a click.
    /// </summary>
    public double FadeInSeconds { get; set; }

    /// <summary>
    /// Gets or sets whether the play loops between <see cref="LoopStartFrame"/> and
    /// <see cref="LoopEndFrame"/> until it is stopped (default false: play once).
    /// </summary>
    public bool Loop { get; set; }

    /// <summary>
    /// Gets or sets the first sample frame of the looped region (default 0). Loop points are in
    /// frames of the recording rather than seconds because a seamless loop needs them exact to the
    /// sample.
    /// </summary>
    public int LoopStartFrame { get; set; }

    /// <summary>
    /// Gets or sets the frame just after the end of the looped region: the play jumps back to
    /// <see cref="LoopStartFrame"/> on reaching it (default null: the end of the recording).
    /// </summary>
    public int? LoopEndFrame { get; set; }

    /// <summary>
    /// Gets or sets which of the recording's channels to play, 0-based, as a mono play (default
    /// null: all channels). A sound placed in space wants one channel.
    /// </summary>
    public int? Channel { get; set; }

    /// <summary>Gets or sets how the recording is read between samples (default <see cref="SampleInterpolation.CatmullRom"/>).</summary>
    public SampleInterpolation Interpolation { get; set; } = SampleInterpolation.CatmullRom;

    /// <summary>
    /// Gets or sets random variation of pitch, level and start point, drawn once per play and
    /// combined with <see cref="Rate"/>, <see cref="Gain"/> and <see cref="StartOffsetSeconds"/>
    /// (default null: none).
    /// </summary>
    public PlaybackVariation Variation { get; set; }
}
