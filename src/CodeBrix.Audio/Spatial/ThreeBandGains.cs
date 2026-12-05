using System;
using System.Globalization;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// Linear gains for three frequency bands - low, mid and high - as used by air absorption,
/// directivity dulling and occlusion transmission.
/// </summary>
/// <remarks>
/// The bands are split by the scene's crossover frequencies
/// (<see cref="SpatialSceneOptions.LowCrossoverHz"/> and <see cref="SpatialSceneOptions.HighCrossoverHz"/>,
/// 500 Hz and 4 kHz by default) with gentle first-order slopes. Equal gains in all three bands act
/// as a plain level change.
/// </remarks>
public readonly struct ThreeBandGains : IEquatable<ThreeBandGains>
{
    /// <summary>Creates a set of band gains.</summary>
    /// <param name="low">Linear gain below the low crossover.</param>
    /// <param name="mid">Linear gain between the crossovers.</param>
    /// <param name="high">Linear gain above the high crossover.</param>
    public ThreeBandGains(float low, float mid, float high)
    {
        Low = low;
        Mid = mid;
        High = high;
    }

    /// <summary>Gets all three gains at 1: no change.</summary>
    public static ThreeBandGains One => new ThreeBandGains(1f, 1f, 1f);

    /// <summary>Gets all three gains at 0: silence.</summary>
    public static ThreeBandGains Zero => new ThreeBandGains(0f, 0f, 0f);

    /// <summary>Gets the linear gain below the low crossover.</summary>
    public float Low { get; }

    /// <summary>Gets the linear gain between the crossovers.</summary>
    public float Mid { get; }

    /// <summary>Gets the linear gain above the high crossover.</summary>
    public float High { get; }

    /// <summary>The same gain in every band.</summary>
    /// <param name="gain">The linear gain.</param>
    /// <returns>The band gains.</returns>
    public static ThreeBandGains Uniform(float gain) => new ThreeBandGains(gain, gain, gain);

    /// <summary>Band gains given in decibels.</summary>
    /// <param name="lowDb">Low band, dB.</param>
    /// <param name="midDb">Mid band, dB.</param>
    /// <param name="highDb">High band, dB.</param>
    /// <returns>The linear band gains.</returns>
    public static ThreeBandGains FromDecibels(float lowDb, float midDb, float highDb) => new ThreeBandGains(
        MathF.Pow(10f, lowDb / 20f), MathF.Pow(10f, midDb / 20f), MathF.Pow(10f, highDb / 20f));

    /// <summary>Multiplies band by band.</summary>
    /// <param name="a">The first gains.</param>
    /// <param name="b">The second gains.</param>
    /// <returns>The products.</returns>
    public static ThreeBandGains operator *(ThreeBandGains a, ThreeBandGains b) =>
        new ThreeBandGains(a.Low * b.Low, a.Mid * b.Mid, a.High * b.High);

    /// <summary>Scales every band.</summary>
    /// <param name="a">The gains.</param>
    /// <param name="scale">The factor.</param>
    /// <returns>The scaled gains.</returns>
    public static ThreeBandGains operator *(ThreeBandGains a, float scale) =>
        new ThreeBandGains(a.Low * scale, a.Mid * scale, a.High * scale);

    /// <summary>Compares two sets of gains.</summary>
    /// <param name="a">The first.</param>
    /// <param name="b">The second.</param>
    /// <returns>True when every band is equal.</returns>
    public static bool operator ==(ThreeBandGains a, ThreeBandGains b) => a.Equals(b);

    /// <summary>Compares two sets of gains.</summary>
    /// <param name="a">The first.</param>
    /// <param name="b">The second.</param>
    /// <returns>True when any band differs.</returns>
    public static bool operator !=(ThreeBandGains a, ThreeBandGains b) => !a.Equals(b);

    /// <summary>Linear interpolation band by band.</summary>
    /// <param name="from">At t = 0.</param>
    /// <param name="to">At t = 1.</param>
    /// <param name="t">The position.</param>
    /// <returns>The interpolated gains.</returns>
    public static ThreeBandGains Lerp(ThreeBandGains from, ThreeBandGains to, float t) => new ThreeBandGains(
        from.Low + (to.Low - from.Low) * t,
        from.Mid + (to.Mid - from.Mid) * t,
        from.High + (to.High - from.High) * t);

    /// <inheritdoc />
    public bool Equals(ThreeBandGains other) => Low == other.Low && Mid == other.Mid && High == other.High;

    /// <inheritdoc />
    public override bool Equals(object obj) => obj is ThreeBandGains other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Low, Mid, High);

    /// <inheritdoc />
    public override string ToString() => string.Format(CultureInfo.InvariantCulture,
        "Low {0:0.###}, Mid {1:0.###}, High {2:0.###}", Low, Mid, High);

    // Each band made safe for the audio path: NaN, negative and infinite gains become 0.
    internal ThreeBandGains Sanitised() => new ThreeBandGains(
        Internal.SpatialDsp.NonNegative(Low), Internal.SpatialDsp.NonNegative(Mid), Internal.SpatialDsp.NonNegative(High));
}
