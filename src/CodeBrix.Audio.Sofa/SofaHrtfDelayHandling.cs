namespace CodeBrix.Audio.Sofa;

/// <summary>Where a <see cref="SofaHrtf"/> keeps the interaural time difference.</summary>
public enum SofaHrtfDelayHandling
{
    /// <summary>
    /// The default. The delays stay inside the impulse responses (the file's Data.Delay is
    /// applied to them at load), so a measured direction renders exactly as measured.
    /// Interpolating between measurements whose arrival times differ mixes two arrivals,
    /// which colours the sound a little between measurements of a coarse grid.
    /// </summary>
    KeepInImpulseResponses,

    /// <summary>
    /// The arrival time of every response is taken out at load and applied by a fractional delay
    /// line per ear; only the time-aligned remainders are interpolated, and the arrival times are
    /// interpolated separately. Between measurements this keeps the timbre (no mixing of two
    /// arrivals) and moves the arrival time smoothly. The arrival time is the response's
    /// low-frequency group delay (fitted between 200 Hz and 1.6 kHz, after the file's
    /// Data.Delay), to a fraction of a sample; every remainder starts the same distance before
    /// its arrival, far enough that nothing before an arrival within 50 dB of its response's
    /// peak is cut. A measured direction renders as measured up to the band-limited fractional
    /// shifts (which leave the response unchanged below about 0.43 times the sampling rate). It
    /// adds <see cref="SofaHrtf.ExtractedDelayLatencyFrames"/> frames of latency (and the
    /// remainders' common lead-in), and a 32-tap interpolator per ear.
    /// </summary>
    ExtractOnsets,
}
