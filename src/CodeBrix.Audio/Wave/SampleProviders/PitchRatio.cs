using System;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// Converts between musical intervals (semitones and cents, equal temperament) and the playback
/// rate ratio a <see cref="SamplePlayback"/> takes.
/// </summary>
/// <remarks>
/// A semitone is a factor of 2^(1/12); a cent is a hundredth of a semitone. +12 semitones doubles
/// the rate (an octave up), -12 halves it, and 0 is exactly 1.
/// <code>
/// options.Rate = PitchRatio.FromSemitones(7);        // a fifth up
/// options.Rate = PitchRatio.FromSemitones(-2, 15);   // a tone down, then 15 cents sharp
/// </code>
/// </remarks>
public static class PitchRatio
{
    /// <summary>The rate ratio for a transposition in semitones plus cents.</summary>
    /// <param name="semitones">Semitones (positive up, negative down).</param>
    /// <param name="cents">Additional cents (hundredths of a semitone), added to <paramref name="semitones"/>.</param>
    /// <returns>The ratio: 2^((semitones + cents / 100) / 12). Exactly 1 for no transposition.</returns>
    public static double FromSemitones(double semitones, double cents = 0.0) =>
        FromCents(semitones * 100.0 + cents);

    /// <summary>The rate ratio for a transposition in cents.</summary>
    /// <param name="cents">Cents (positive up, negative down); 1200 is an octave.</param>
    /// <returns>The ratio: 2^(cents / 1200). Exactly 1 for 0.</returns>
    public static double FromCents(double cents) =>
        cents == 0.0 ? 1.0 : Math.Pow(2.0, cents / 1200.0);

    /// <summary>The transposition, in cents, that a rate ratio makes.</summary>
    /// <param name="ratio">The ratio; must be positive.</param>
    /// <returns>1200 * log2(ratio).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ratio"/> is not a positive number.</exception>
    public static double ToCents(double ratio)
    {
        if (!(ratio > 0.0) || double.IsInfinity(ratio))
        {
            throw new ArgumentOutOfRangeException(nameof(ratio), ratio, "A rate ratio must be a positive, finite number.");
        }

        return 1200.0 * Math.Log2(ratio);
    }

    /// <summary>The transposition, in semitones, that a rate ratio makes.</summary>
    /// <param name="ratio">The ratio; must be positive.</param>
    /// <returns>12 * log2(ratio).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ratio"/> is not a positive number.</exception>
    public static double ToSemitones(double ratio) => ToCents(ratio) / 100.0;

    /// <summary>The linear gain factor for a level change in decibels.</summary>
    /// <param name="decibels">The change in dB (0 = unchanged, -6 ≈ half, +6 ≈ double).</param>
    /// <returns>10^(dB / 20). Exactly 1 for 0.</returns>
    internal static double GainFromDecibels(double decibels) =>
        decibels == 0.0 ? 1.0 : Math.Pow(10.0, decibels / 20.0);
}
