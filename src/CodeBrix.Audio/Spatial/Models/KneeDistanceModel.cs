using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// The default distance law: the inverse-distance law (6 dB per doubling) up to a knee, then a
/// gentler 3 dB per doubling, so far sounds stay audible, and a fade to silence just before a
/// maximum distance, so they end cleanly.
/// </summary>
/// <remarks>
/// <para>
/// The gain is <c>ref/d</c> for <c>d</c> up to the knee and <c>(ref/knee)·sqrt(knee/d)</c> beyond
/// it, with <c>d</c> never taken below <see cref="MinimumDistance"/>; over the last
/// <see cref="FadeDistance"/> metres before <see cref="MaximumDistance"/> it is faded linearly to
/// zero. With the defaults: 1 at 1 m, 2 at 0.5 m and closer, 1/12 at 12 m, silent from 80 m.
/// </para>
/// <para>
/// Its defaults were tuned by ear on a VR headset. Immutable and thread-safe.
/// </para>
/// </remarks>
public sealed class KneeDistanceModel : DistanceModel
{
    /// <summary>Creates the law.</summary>
    /// <param name="referenceDistance">Where the gain is 1, metres (default 1).</param>
    /// <param name="minimumDistance">Closer than this the gain stops rising, metres (default 0.5).</param>
    /// <param name="kneeDistance">Where 6 dB per doubling becomes 3 dB per doubling, metres (default 12).</param>
    /// <param name="maximumDistance">From here on the source is silent, metres (default 80).</param>
    /// <param name="fadeDistance">How far before the maximum the fade to silence starts, metres (default 10; 0 = a hard cut).</param>
    /// <exception cref="ArgumentOutOfRangeException">A distance is not positive (the fade may be 0), or they are out of order.</exception>
    public KneeDistanceModel(float referenceDistance = 1f, float minimumDistance = 0.5f, float kneeDistance = 12f,
        float maximumDistance = 80f, float fadeDistance = 10f)
    {
        if (!(referenceDistance > 0f) || float.IsInfinity(referenceDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(referenceDistance), referenceDistance, "The reference distance must be positive.");
        }
        if (!(minimumDistance > 0f) || float.IsInfinity(minimumDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDistance), minimumDistance, "The minimum distance must be positive.");
        }
        if (!(kneeDistance >= minimumDistance) || float.IsInfinity(kneeDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(kneeDistance), kneeDistance, "The knee must be finite and at least the minimum distance.");
        }
        if (!(maximumDistance > kneeDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDistance), maximumDistance, "The maximum distance must be beyond the knee.");
        }
        if (!(fadeDistance >= 0f) || fadeDistance > maximumDistance)
        {
            throw new ArgumentOutOfRangeException(nameof(fadeDistance), fadeDistance, "The fade must be zero or more and no longer than the maximum distance.");
        }

        ReferenceDistance = referenceDistance;
        MinimumDistance = minimumDistance;
        KneeDistance = kneeDistance;
        MaximumDistance = maximumDistance;
        FadeDistance = fadeDistance;
    }

    /// <summary>Gets where the gain is 1, metres.</summary>
    public float ReferenceDistance { get; }

    /// <summary>Gets the distance closer than which the gain stops rising, metres.</summary>
    public float MinimumDistance { get; }

    /// <summary>Gets where the roll-off changes from 6 to 3 dB per doubling, metres.</summary>
    public float KneeDistance { get; }

    /// <summary>Gets the distance from which the source is silent, metres.</summary>
    public float MaximumDistance { get; }

    /// <summary>Gets how far before the maximum the fade to silence starts, metres.</summary>
    public float FadeDistance { get; }

    /// <inheritdoc />
    public override float GetGain(float distance)
    {
        float d = MathF.Max(distance, MinimumDistance);
        float gain = d <= KneeDistance
            ? ReferenceDistance / d
            : ReferenceDistance / KneeDistance * MathF.Sqrt(KneeDistance / d);
        if (d >= MaximumDistance)
        {
            return 0f;
        }
        float fadeStart = MaximumDistance - FadeDistance;
        return d > fadeStart ? gain * Math.Clamp(1f - (d - fadeStart) / FadeDistance, 0f, 1f) : gain;
    }
}
