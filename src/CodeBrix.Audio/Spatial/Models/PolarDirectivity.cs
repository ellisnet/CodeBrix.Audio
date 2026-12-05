using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// The first-order polar patterns: <c>gain = |(1 - w) + w·cos(angle)|^power</c>, where the weight
/// <c>w</c> runs from 0 (omnidirectional) through 0.5 (cardioid: silent straight behind) to 1
/// (dipole / figure of eight: silent to the sides), and the power sharpens the pattern.
/// </summary>
/// <remarks>The same gain applies in all three bands. Immutable and thread-safe.</remarks>
public sealed class PolarDirectivity : DirectivityModel
{
    /// <summary>Creates a pattern.</summary>
    /// <param name="weight">0 = omnidirectional, 0.5 = cardioid, 1 = dipole.</param>
    /// <param name="power">Sharpness; 1 = the plain pattern, larger = narrower (default 1).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public PolarDirectivity(float weight, float power = 1f)
    {
        if (!(weight >= 0f && weight <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(weight), weight, "The weight must be 0 to 1.");
        }
        if (!(power > 0f) || float.IsInfinity(power))
        {
            throw new ArgumentOutOfRangeException(nameof(power), power, "The power must be positive.");
        }
        Weight = weight;
        Power = power;
    }

    /// <summary>Gets the pattern weight: 0 omnidirectional, 0.5 cardioid, 1 dipole.</summary>
    public float Weight { get; }

    /// <summary>Gets the sharpness power.</summary>
    public float Power { get; }

    /// <summary>Gets a plain cardioid (weight 0.5, power 1).</summary>
    public static PolarDirectivity Cardioid { get; } = new PolarDirectivity(0.5f);

    /// <summary>Gets a plain dipole (weight 1, power 1).</summary>
    public static PolarDirectivity Dipole { get; } = new PolarDirectivity(1f);

    /// <inheritdoc />
    public override ThreeBandGains GetGains(float cosAngle)
    {
        float value = MathF.Abs((1f - Weight) + Weight * Math.Clamp(cosAngle, -1f, 1f));
        float gain = Power == 1f ? value : MathF.Pow(value, Power);
        return ThreeBandGains.Uniform(gain);
    }
}
