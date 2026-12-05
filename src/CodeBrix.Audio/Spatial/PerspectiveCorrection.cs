using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// Perspective correction for flat-screen (non-VR) applications: moves each sound's direction from where
/// the virtual CAMERA sees it to where the viewer sees it on the physical SCREEN, so that a sound at the
/// edge of the picture is heard at the edge of the screen. Off unless set on a
/// <see cref="SpatialListener.PerspectiveCorrection"/>. Immutable.
/// </summary>
/// <remarks>
/// <para>
/// WHY. A game camera typically shows 90 degrees or more across the picture, but the screen itself fills
/// only some 40 to 60 degrees of the viewer's sight. Without correction a sound source drawn at the right
/// edge of the picture is heard 45 degrees to the right while it is SEEN about 25 degrees to the right.
/// </para>
/// <para>
/// THE MAPPING (derived from the pinhole projection). A source at angle α off the camera's axis is drawn
/// at the normalised horizontal screen position u = tan α / tan(F/2), where F is the camera's horizontal
/// field of view (u = ±1 at the picture's edges). The viewer sees that point at β = atan(u · tan S), where
/// S is the angle from the centre of the screen to its edge as the viewer sees it (the screen
/// half-angle). So tan β = k · tan α with <c>k = tan S / tan(F/2)</c>. In the head frame (x right, y up,
/// -z forward) tan α = x / -z, so the correction is simply a scaling of the LATERAL component:
/// <c>(x, y, z) → (k·x, k_v·y, z)</c>, renormalised. That keeps straight ahead, straight behind and the
/// two sides (±90 degrees) where they are, maps the picture's edge to the screen's edge, compresses (or,
/// when the screen is wider than the camera's view, widens) everything in between, and behind the viewer
/// the same continuous mapping applies.
/// </para>
/// <para>
/// VERTICAL. When the picture fills the screen, both share one aspect ratio and the vertical factor equals
/// the horizontal one exactly (tan of the vertical half-angles scale by the same aspect ratio), so by default
/// k_v = k. Give BOTH a vertical field of view and a vertical screen half-angle to set k_v separately.
/// </para>
/// <para>
/// STRENGTH (0 to 1) blends the factor towards 1: <c>k_used = 1 + strength · (k − 1)</c>; 0 is no correction.
/// </para>
/// <para>
/// DEFAULTS. The screen half-angle defaults to 30 degrees, a typical desk viewing geometry (a screen about
/// 60 degrees wide as seen from the chair) - set it from the real geometry when it is known:
/// atan(half the screen width / viewing distance).
/// </para>
/// </remarks>
public sealed class PerspectiveCorrection
{
    /// <summary>Creates a correction.</summary>
    /// <param name="horizontalFieldOfViewDegrees">The camera's full horizontal field of view, degrees (above 1, below 179).</param>
    /// <param name="strength">How much of the correction to apply, 0 (none) to 1 (all; the default).</param>
    /// <param name="screenHalfAngleDegrees">The angle from the centre of the screen to its left or right edge as the viewer sees it, degrees (above 1, below 89; default 30).</param>
    /// <param name="verticalFieldOfViewDegrees">The camera's full vertical field of view, degrees; null (the default) to use the horizontal factor vertically.</param>
    /// <param name="screenVerticalHalfAngleDegrees">The angle from the centre of the screen to its top or bottom edge as the viewer sees it, degrees; used only with <paramref name="verticalFieldOfViewDegrees"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public PerspectiveCorrection(float horizontalFieldOfViewDegrees, float strength = 1f, float screenHalfAngleDegrees = 30f,
        float? verticalFieldOfViewDegrees = null, float? screenVerticalHalfAngleDegrees = null)
    {
        CheckFieldOfView(horizontalFieldOfViewDegrees, nameof(horizontalFieldOfViewDegrees));
        if (!(strength >= 0f && strength <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(strength), strength, "The strength must be 0 to 1.");
        }
        CheckHalfAngle(screenHalfAngleDegrees, nameof(screenHalfAngleDegrees));
        if (verticalFieldOfViewDegrees.HasValue)
        {
            CheckFieldOfView(verticalFieldOfViewDegrees.Value, nameof(verticalFieldOfViewDegrees));
        }
        if (screenVerticalHalfAngleDegrees.HasValue)
        {
            CheckHalfAngle(screenVerticalHalfAngleDegrees.Value, nameof(screenVerticalHalfAngleDegrees));
        }

        HorizontalFieldOfViewDegrees = horizontalFieldOfViewDegrees;
        Strength = strength;
        ScreenHalfAngleDegrees = screenHalfAngleDegrees;
        VerticalFieldOfViewDegrees = verticalFieldOfViewDegrees;
        ScreenVerticalHalfAngleDegrees = screenVerticalHalfAngleDegrees;

        double k = Math.Tan(Radians(screenHalfAngleDegrees)) / Math.Tan(Radians(horizontalFieldOfViewDegrees) / 2.0);
        double kv = verticalFieldOfViewDegrees.HasValue && screenVerticalHalfAngleDegrees.HasValue
            ? Math.Tan(Radians(screenVerticalHalfAngleDegrees.Value)) / Math.Tan(Radians(verticalFieldOfViewDegrees.Value) / 2.0)
            : k;
        HorizontalScale = (float)(1.0 + strength * (k - 1.0));
        VerticalScale = (float)(1.0 + strength * (kv - 1.0));
    }

    /// <summary>Gets the camera's horizontal field of view, degrees.</summary>
    public float HorizontalFieldOfViewDegrees { get; }

    /// <summary>Gets the strength, 0 to 1.</summary>
    public float Strength { get; }

    /// <summary>Gets the screen's horizontal half-angle as the viewer sees it, degrees.</summary>
    public float ScreenHalfAngleDegrees { get; }

    /// <summary>Gets the camera's vertical field of view, degrees, if given.</summary>
    public float? VerticalFieldOfViewDegrees { get; }

    /// <summary>Gets the screen's vertical half-angle, degrees, if given.</summary>
    public float? ScreenVerticalHalfAngleDegrees { get; }

    /// <summary>Gets the factor applied to the lateral (x) component, strength included.</summary>
    public float HorizontalScale { get; }

    /// <summary>Gets the factor applied to the vertical (y) component, strength included.</summary>
    public float VerticalScale { get; }

    /// <summary>
    /// Maps a direction in the listener's head frame (+X right, +Y up, -Z forward) to its corrected
    /// direction, keeping its length.
    /// </summary>
    /// <param name="headDirection">The direction (any length).</param>
    /// <returns>The corrected direction, the same length.</returns>
    public Vector3 Apply(Vector3 headDirection)
    {
        float length = headDirection.Length();
        if (!(length > 1e-12f) || !float.IsFinite(length))
        {
            return headDirection;
        }
        var corrected = new Vector3(headDirection.X * HorizontalScale, headDirection.Y * VerticalScale, headDirection.Z);
        float correctedLength = corrected.Length();
        return correctedLength > 1e-12f ? corrected * (length / correctedLength) : headDirection;
    }

    /// <summary>
    /// The corrected azimuth of a source in the horizontal plane: atan(k · tan α), continued smoothly
    /// behind the listener.
    /// </summary>
    /// <param name="azimuthDegrees">The azimuth as the camera sees it, degrees clockwise from the view direction (+90 = right).</param>
    /// <returns>The azimuth as the viewer should hear it, degrees.</returns>
    public float MapAzimuthDegrees(float azimuthDegrees)
    {
        double a = Radians(azimuthDegrees);
        double x = Math.Sin(a) * HorizontalScale;
        double forward = Math.Cos(a);
        return (float)(Math.Atan2(x, forward) * 180.0 / Math.PI);
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180.0;

    private static void CheckFieldOfView(float value, string name)
    {
        if (!(value > 1f && value < 179f))
        {
            throw new ArgumentOutOfRangeException(name, value, "A field of view must be above 1 and below 179 degrees.");
        }
    }

    private static void CheckHalfAngle(float value, string name)
    {
        if (!(value > 1f && value < 89f))
        {
            throw new ArgumentOutOfRangeException(name, value, "A screen half-angle must be above 1 and below 89 degrees.");
        }
    }
}
