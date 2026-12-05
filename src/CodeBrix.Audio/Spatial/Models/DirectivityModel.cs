using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// How an emitter's sound depends on the direction it is heard from: three band gains for the
/// angle between the emitter's facing direction and the direction from it to the listener.
/// </summary>
/// <remarks>
/// <para>
/// Built in: <see cref="Omnidirectional"/> (the default: the same in every direction),
/// <see cref="ConeDirectivity"/> (inner and outer cones, outer gain and outer dulling),
/// <see cref="PolarDirectivity"/> (omni through cardioid to dipole, with a sharpness power) and
/// <see cref="FromFunction"/>. Where the emitter faces is set by its orientation and its
/// <see cref="CodeBrix.Audio.Spatial.EmitterOrientationMode"/>.
/// </para>
/// <para>
/// THREADING. <see cref="GetGains"/> runs on the audio thread once per emitter per sub-block:
/// fast, allocation-free, thread-safe. The built-in models are immutable.
/// </para>
/// </remarks>
public abstract class DirectivityModel
{
    /// <summary>Gets the model that sounds the same in every direction.</summary>
    public static DirectivityModel Omnidirectional { get; } = new PolarDirectivity(0f, 1f);

    /// <summary>The band gains heard at an angle from the emitter's facing direction.</summary>
    /// <param name="cosAngle">
    /// The cosine of the angle between the emitter's facing direction and the direction from the
    /// emitter to the listener: 1 = the listener is straight ahead of it, -1 = straight behind.
    /// </param>
    /// <returns>Linear band gains (NaN and negatives are treated as 0).</returns>
    public abstract ThreeBandGains GetGains(float cosAngle);

    /// <summary>A model from any function of the angle's cosine.</summary>
    /// <param name="gainsForCosAngle">
    /// Returns the band gains for the cosine of the angle (see <see cref="GetGains"/>). Called on
    /// the audio thread: keep it fast, allocation-free and thread-safe.
    /// </param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gainsForCosAngle"/> is null.</exception>
    public static DirectivityModel FromFunction(Func<float, ThreeBandGains> gainsForCosAngle)
    {
        if (gainsForCosAngle == null)
        {
            throw new ArgumentNullException(nameof(gainsForCosAngle));
        }
        return new FunctionDirectivity(gainsForCosAngle);
    }

    private sealed class FunctionDirectivity : DirectivityModel
    {
        private readonly Func<float, ThreeBandGains> function;

        public FunctionDirectivity(Func<float, ThreeBandGains> function) => this.function = function;

        public override ThreeBandGains GetGains(float cosAngle) => function(cosAngle);
    }
}
