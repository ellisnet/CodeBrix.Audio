using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// The inverse-distance law with a minimum distance: full level up to
/// <see cref="MinimumDistance"/>, then <c>min / (min + rolloff·(d - min))</c>, held constant
/// beyond <see cref="MaximumDistance"/>.
/// </summary>
/// <remarks>
/// A roll-off of 1 is the physical 6 dB per doubling of distance; larger values fall faster,
/// smaller ones slower. Immutable and thread-safe.
/// </remarks>
public sealed class InverseDistanceModel : DistanceModel
{
    /// <summary>Creates the law.</summary>
    /// <param name="minimumDistance">The distance up to which the gain is 1, metres (default 1).</param>
    /// <param name="rolloff">The roll-off factor (default 1).</param>
    /// <param name="maximumDistance">Beyond this the gain stops falling, metres (default: never).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public InverseDistanceModel(float minimumDistance = 1f, float rolloff = 1f, float maximumDistance = float.PositiveInfinity)
    {
        if (!(minimumDistance > 0f) || float.IsInfinity(minimumDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDistance), minimumDistance, "The minimum distance must be positive.");
        }
        if (!(rolloff >= 0f) || float.IsInfinity(rolloff))
        {
            throw new ArgumentOutOfRangeException(nameof(rolloff), rolloff, "The roll-off must be zero or more.");
        }
        if (!(maximumDistance >= minimumDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance), maximumDistance, "The maximum distance must be at least the minimum distance.");
        }

        MinimumDistance = minimumDistance;
        Rolloff = rolloff;
        MaximumDistance = maximumDistance;
    }

    /// <summary>Gets the distance up to which the gain is 1, metres.</summary>
    public float MinimumDistance { get; }

    /// <summary>Gets the roll-off factor (1 = 6 dB per doubling).</summary>
    public float Rolloff { get; }

    /// <summary>Gets the distance beyond which the gain stops falling, metres.</summary>
    public float MaximumDistance { get; }

    /// <inheritdoc />
    public override float GetGain(float distance)
    {
        float d = Math.Clamp(distance, MinimumDistance, MaximumDistance);
        return MinimumDistance / (MinimumDistance + Rolloff * (d - MinimumDistance));
    }
}
