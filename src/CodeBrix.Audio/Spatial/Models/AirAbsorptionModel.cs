using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// How the air dulls a sound with distance: three band gains (low, mid, high) for a distance.
/// </summary>
/// <remarks>
/// <para>
/// Built in: <see cref="Default"/> (a <see cref="CoefficientAirAbsorption"/> losing 0.002, 0.015
/// and 0.1 dB per metre in the low, mid and high bands), <see cref="None"/>, a
/// <see cref="CoefficientAirAbsorption"/> with your own coefficients, and <see cref="FromFunction"/>.
/// The default coefficients were chosen for this library as plausible for air at room temperature
/// and moderate humidity, leaning to the audible side - at 20 m the high band is 2 dB down, at
/// 80 m 8 dB - rather than copied from any table.
/// </para>
/// <para>
/// THREADING. <see cref="GetGains"/> is called on the audio thread once per emitter per sub-block:
/// fast, allocation-free, thread-safe. The built-in models are immutable.
/// </para>
/// </remarks>
public abstract class AirAbsorptionModel
{
    /// <summary>Gets the built-in default (0.002 / 0.015 / 0.1 dB per metre).</summary>
    public static AirAbsorptionModel Default { get; } = new CoefficientAirAbsorption(0.002f, 0.015f, 0.1f);

    /// <summary>Gets a model with no air absorption.</summary>
    public static AirAbsorptionModel None { get; } = new CoefficientAirAbsorption(0f, 0f, 0f);

    /// <summary>The band gains for a source <paramref name="distance"/> metres away.</summary>
    /// <param name="distance">Metres, zero or more.</param>
    /// <returns>Linear gains, each 0 to 1 for physical absorption (NaN and negatives are treated as 0).</returns>
    public abstract ThreeBandGains GetGains(float distance);

    /// <summary>A model from any function.</summary>
    /// <param name="gainsForDistance">
    /// Returns the band gains for a distance in metres. Called on the audio thread: keep it fast,
    /// allocation-free and thread-safe.
    /// </param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gainsForDistance"/> is null.</exception>
    public static AirAbsorptionModel FromFunction(Func<float, ThreeBandGains> gainsForDistance)
    {
        if (gainsForDistance == null)
        {
            throw new ArgumentNullException(nameof(gainsForDistance));
        }
        return new FunctionAirAbsorption(gainsForDistance);
    }

    private sealed class FunctionAirAbsorption : AirAbsorptionModel
    {
        private readonly Func<float, ThreeBandGains> function;

        public FunctionAirAbsorption(Func<float, ThreeBandGains> function) => this.function = function;

        public override ThreeBandGains GetGains(float distance) => function(distance);
    }
}
