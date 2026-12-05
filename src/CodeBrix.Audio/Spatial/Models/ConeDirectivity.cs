using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// A sound cone: full level inside the inner cone, <see cref="OuterGain"/> outside the outer cone
/// (with the high frequencies dulled by <see cref="OuterDulling"/>), and a smooth transition
/// between them.
/// </summary>
/// <remarks>
/// <para>
/// The angles are FULL cone angles around the facing direction (an inner angle of 90 degrees
/// covers 45 degrees either side). Between the inner and the outer cone the gain moves linearly
/// with the angle. Outside, every band is scaled by <see cref="OuterGain"/>, the mid band further
/// by <c>1 - OuterDulling/2</c> and the high band by <c>1 - OuterDulling</c>, so a dulling of 1
/// leaves only the lows behind the source - the way a voice or a horn sounds from behind.
/// </para>
/// <para>Immutable and thread-safe.</para>
/// </remarks>
public sealed class ConeDirectivity : DirectivityModel
{
    private readonly float innerHalfRadians;
    private readonly float outerHalfRadians;

    /// <summary>Creates a cone.</summary>
    /// <param name="innerAngleDegrees">Full angle of the full-level cone, 0 to 360.</param>
    /// <param name="outerAngleDegrees">Full angle beyond which <paramref name="outerGain"/> applies, from the inner angle to 360.</param>
    /// <param name="outerGain">Linear gain outside the outer cone, 0 to 1.</param>
    /// <param name="outerDulling">How much of the high band is removed outside the outer cone, 0 (none) to 1 (all).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public ConeDirectivity(float innerAngleDegrees, float outerAngleDegrees, float outerGain, float outerDulling = 0f)
    {
        if (!(innerAngleDegrees >= 0f && innerAngleDegrees <= 360f))
        {
            throw new ArgumentOutOfRangeException(nameof(innerAngleDegrees), innerAngleDegrees, "The inner angle must be 0 to 360 degrees.");
        }
        if (!(outerAngleDegrees >= innerAngleDegrees && outerAngleDegrees <= 360f))
        {
            throw new ArgumentOutOfRangeException(nameof(outerAngleDegrees), outerAngleDegrees, "The outer angle must be from the inner angle to 360 degrees.");
        }
        if (!(outerGain >= 0f && outerGain <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(outerGain), outerGain, "The outer gain must be 0 to 1.");
        }
        if (!(outerDulling >= 0f && outerDulling <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(outerDulling), outerDulling, "The outer dulling must be 0 to 1.");
        }

        InnerAngleDegrees = innerAngleDegrees;
        OuterAngleDegrees = outerAngleDegrees;
        OuterGain = outerGain;
        OuterDulling = outerDulling;
        innerHalfRadians = innerAngleDegrees * (MathF.PI / 360f);
        outerHalfRadians = outerAngleDegrees * (MathF.PI / 360f);
    }

    /// <summary>Gets the full angle of the full-level cone, degrees.</summary>
    public float InnerAngleDegrees { get; }

    /// <summary>Gets the full angle beyond which <see cref="OuterGain"/> applies, degrees.</summary>
    public float OuterAngleDegrees { get; }

    /// <summary>Gets the linear gain outside the outer cone.</summary>
    public float OuterGain { get; }

    /// <summary>Gets how much of the high band is removed outside the outer cone (0 to 1).</summary>
    public float OuterDulling { get; }

    /// <inheritdoc />
    public override ThreeBandGains GetGains(float cosAngle)
    {
        float angle = MathF.Acos(Math.Clamp(cosAngle, -1f, 1f));
        float t;
        if (angle <= innerHalfRadians)
        {
            t = 0f;
        }
        else if (angle >= outerHalfRadians)
        {
            t = 1f;
        }
        else
        {
            t = (angle - innerHalfRadians) / (outerHalfRadians - innerHalfRadians);
        }

        float gain = 1f + (OuterGain - 1f) * t;
        return new ThreeBandGains(gain, gain * (1f - 0.5f * OuterDulling * t), gain * (1f - OuterDulling * t));
    }
}
