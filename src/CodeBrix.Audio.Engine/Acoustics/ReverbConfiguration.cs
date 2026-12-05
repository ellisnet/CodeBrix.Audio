namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>How the one reverb (<see cref="Reverberator"/>) is wired between its input and its output.</summary>
internal enum ReverbArrangement
{
    /// <summary>
    /// A SEND effect: one mono input feeds a left and a right comb/all-pass tank (the right's lines 23
    /// reference samples longer), and only the wet signal comes out, cross-mixed by width. CodeBrix.Audio's
    /// <c>Synth.Reverb</c> - the SoundFont and General MIDI synthesizers' reverb and the Decent Sampler
    /// reverb effect.
    /// </summary>
    MonoSendStereo,

    /// <summary>
    /// An INSERT effect: every channel has its own tank (lines from a per-channel table), its own
    /// pre-delay and its own modulation LFO; the first half of the combs is mixed against the full tail,
    /// and the wet signal is blended with the dry one and spread across the channels. The Engine's
    /// <c>AlgorithmicReverbModifier</c>.
    /// </summary>
    PerChannel,

    /// <summary>
    /// A SEND effect for an <see cref="AcousticLocation"/>: one mono input, N decorrelated wet channels
    /// out, through the location stages (<see cref="ReverbLocationStages"/>: early reflections, pre-delay,
    /// diffusion, a feedback-delay-network tank with per-band decay, echoes, resonances, convolution and
    /// hybrid). Neither legacy arrangement uses any of it.
    /// </summary>
    Location,
}

/// <summary>How the published delay lengths (sample counts at 44.1 kHz) are taken to the running rate.</summary>
internal enum ReverbTuningScale
{
    /// <summary>
    /// Not at all: the lengths are the published sample counts at every rate, so the room shrinks as the
    /// rate rises (half the size at 88.2 kHz). The per-channel arrangement's legacy behaviour.
    /// </summary>
    Unscaled,

    /// <summary>Each line rounded to the nearest sample at the running rate. The mono-send arrangement's.</summary>
    ScaledRounded,

    /// <summary>
    /// Scaled to the running rate and kept fractional for the combs (whose modulated length is
    /// truncated per sample, exactly as the unscaled lengths are), the all-passes rounded; the comb
    /// clamp scales too. Identical to <see cref="Unscaled"/> at 44.1 kHz. The per-channel arrangement's
    /// opt-in (<c>AlgorithmicReverbModifier.ScaleToSampleRate</c>).
    /// </summary>
    ScaledExact,
}

/// <summary>
/// Everything that selects one of the reverb's configurations. The two legacy arrangements are
/// <see cref="MonoSendStereo(int)"/> and <see cref="PerChannel(int, int, bool)"/>; each reproduces the
/// code it replaced bit for bit.
/// </summary>
/// <param name="Arrangement">How input and output are wired.</param>
/// <param name="SampleRate">The running rate, in Hz.</param>
/// <param name="Channels">How many channels the per-channel arrangement has (the send arrangement always has two tanks).</param>
/// <param name="TuningScale">How the delay lengths follow the rate.</param>
/// <param name="FlushDenormals">Whether the combs and all-passes flush values under 1e-6 to zero.</param>
/// <param name="Modulation">Whether the comb lengths are swept by the slow per-channel LFO.</param>
/// <param name="PreDelay">Whether the per-channel pre-delay line runs.</param>
/// <remarks>
/// LATER STAGES are added here as further members that default to OFF, so the two legacy factory
/// methods - and every existing user - keep their exact sound. The location stages (early reflections,
/// per-band decay, feedback-matrix mixing, echo taps, resonance, convolution and hybrid) are the third
/// arrangement, <see cref="Location(AcousticLocation, int, int, bool)"/>, selected by
/// <see cref="AcousticLocation"/>; the legacy arrangements never see them.
/// </remarks>
internal readonly record struct ReverbConfiguration(
    ReverbArrangement Arrangement,
    int SampleRate,
    int Channels,
    ReverbTuningScale TuningScale,
    bool FlushDenormals,
    bool Modulation,
    bool PreDelay)
{
    /// <summary>
    /// CodeBrix.Audio's <c>Synth.Reverb</c>: mono send, stereo wet out, lines rounded to the rate,
    /// denormal guard on, no modulation, no pre-delay.
    /// </summary>
    /// <param name="sampleRate">The running rate, in Hz.</param>
    /// <returns>The configuration.</returns>
    public static ReverbConfiguration MonoSendStereo(int sampleRate) =>
        new(ReverbArrangement.MonoSendStereo, sampleRate, 2, ReverbTuningScale.ScaledRounded,
            FlushDenormals: true, Modulation: false, PreDelay: false);

    /// <summary>
    /// The Engine's <c>AlgorithmicReverbModifier</c>: a tank per channel, modulation and pre-delay on,
    /// no denormal guard, lines unscaled unless <paramref name="scaleToSampleRate"/>.
    /// </summary>
    /// <param name="sampleRate">The running rate, in Hz.</param>
    /// <param name="channels">The channel count.</param>
    /// <param name="scaleToSampleRate">Whether the lines keep their length in seconds at every rate.</param>
    /// <returns>The configuration.</returns>
    public static ReverbConfiguration PerChannel(int sampleRate, int channels, bool scaleToSampleRate) =>
        new(ReverbArrangement.PerChannel, sampleRate, channels,
            scaleToSampleRate ? ReverbTuningScale.ScaledExact : ReverbTuningScale.Unscaled,
            FlushDenormals: false, Modulation: true, PreDelay: true);

    /// <summary>The acoustic location, for the location arrangement; null otherwise.</summary>
    public AcousticLocation? AcousticLocation { get; init; }

    /// <summary>Whether the location arrangement renders its own early reflections (a plain effect) or leaves them to the caller (a spatial scene).</summary>
    public bool EarlyReflections { get; init; }

    /// <summary>The location arrangement: a mono send, <paramref name="channels"/> decorrelated wet outputs.</summary>
    /// <param name="location">The location (not <see cref="Acoustics.AcousticLocation.None"/>).</param>
    /// <param name="sampleRate">The running rate, in Hz.</param>
    /// <param name="channels">How many wet outputs (1 to 16).</param>
    /// <param name="earlyReflections">Whether to render the early reflections from the location's default positions.</param>
    /// <returns>The configuration.</returns>
    public static ReverbConfiguration Location(AcousticLocation location, int sampleRate, int channels, bool earlyReflections) =>
        new(ReverbArrangement.Location, sampleRate, channels, ReverbTuningScale.ScaledExact,
            FlushDenormals: false, Modulation: false, PreDelay: true)
        {
            AcousticLocation = location,
            EarlyReflections = earlyReflections,
        };
}
