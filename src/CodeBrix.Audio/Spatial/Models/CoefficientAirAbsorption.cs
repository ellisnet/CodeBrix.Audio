using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// Air absorption as a constant loss per metre in each band: the band's gain at distance
/// <c>d</c> is <c>10^(-coefficient·d/20)</c>.
/// </summary>
/// <remarks>Immutable and thread-safe.</remarks>
public sealed class CoefficientAirAbsorption : AirAbsorptionModel
{
    /// <summary>Creates the model.</summary>
    /// <param name="lowDecibelsPerMetre">Loss in the low band, dB per metre.</param>
    /// <param name="midDecibelsPerMetre">Loss in the mid band, dB per metre.</param>
    /// <param name="highDecibelsPerMetre">Loss in the high band, dB per metre.</param>
    /// <exception cref="ArgumentOutOfRangeException">A coefficient is negative or not finite.</exception>
    public CoefficientAirAbsorption(float lowDecibelsPerMetre, float midDecibelsPerMetre, float highDecibelsPerMetre)
    {
        Check(lowDecibelsPerMetre, nameof(lowDecibelsPerMetre));
        Check(midDecibelsPerMetre, nameof(midDecibelsPerMetre));
        Check(highDecibelsPerMetre, nameof(highDecibelsPerMetre));
        LowDecibelsPerMetre = lowDecibelsPerMetre;
        MidDecibelsPerMetre = midDecibelsPerMetre;
        HighDecibelsPerMetre = highDecibelsPerMetre;
    }

    /// <summary>Gets the loss in the low band, dB per metre.</summary>
    public float LowDecibelsPerMetre { get; }

    /// <summary>Gets the loss in the mid band, dB per metre.</summary>
    public float MidDecibelsPerMetre { get; }

    /// <summary>Gets the loss in the high band, dB per metre.</summary>
    public float HighDecibelsPerMetre { get; }

    /// <inheritdoc />
    public override ThreeBandGains GetGains(float distance)
    {
        float d = MathF.Max(distance, 0f);
        return new ThreeBandGains(
            MathF.Pow(10f, -LowDecibelsPerMetre * d / 20f),
            MathF.Pow(10f, -MidDecibelsPerMetre * d / 20f),
            MathF.Pow(10f, -HighDecibelsPerMetre * d / 20f));
    }

    private static void Check(float value, string name)
    {
        if (!(value >= 0f) || float.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "An absorption coefficient must be zero or a positive, finite number of dB per metre.");
        }
    }
}
