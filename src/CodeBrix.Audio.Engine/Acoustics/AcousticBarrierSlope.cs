namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// How steeply an <see cref="AcousticBarrier"/> cuts the frequencies above its cutoff. Each is a
/// Butterworth low-pass (maximally flat below the cutoff, 3 dB down at it); the value is the filter's
/// order.
/// </summary>
public enum AcousticBarrierSlope
{
    /// <summary>6 dB per octave (first order): a gentle dulling - thin fabric, a tent.</summary>
    DecibelsPerOctave6 = 1,

    /// <summary>12 dB per octave (second order): a door, a window, a wall of moderate weight.</summary>
    DecibelsPerOctave12 = 2,

    /// <summary>18 dB per octave (third order): a heavier wall, a vehicle body.</summary>
    DecibelsPerOctave18 = 3,

    /// <summary>24 dB per octave (fourth order): a massive barrier that lets only the lows through - a concrete floor, a club's walls.</summary>
    DecibelsPerOctave24 = 4,
}
