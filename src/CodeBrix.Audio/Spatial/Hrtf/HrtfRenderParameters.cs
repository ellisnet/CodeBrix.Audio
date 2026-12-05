using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// Where a source is, as seen from the listener's head, for one <see cref="HrtfRenderer.Process"/>
/// call: the TARGET the renderer should reach by the end of the call.
/// </summary>
/// <remarks>
/// <para>
/// Head coordinates (OpenXR): +X to the listener's right, +Y up, -Z straight ahead. The direction
/// is a unit vector from the centre of the head towards the source; the distance is from the
/// centre of the head, in metres. For a source at (or extremely near) the centre the scene passes
/// straight ahead.
/// </para>
/// <para>
/// <see cref="AzimuthDegrees"/> and <see cref="ElevationDegrees"/> give the same direction as
/// angles. Note the sign convention: azimuth here grows CLOCKWISE seen from above (+90 = right),
/// as on a compass. SOFA files and many measured sets count azimuth counter-clockwise (+90 =
/// left); negate it to convert.
/// </para>
/// </remarks>
public readonly struct HrtfRenderParameters
{
    /// <summary>Creates the parameters.</summary>
    /// <param name="direction">The direction to the source in head coordinates (normalised here; zero means straight ahead).</param>
    /// <param name="distance">The distance from the centre of the head, metres (negative and NaN become 0).</param>
    public HrtfRenderParameters(Vector3 direction, float distance)
    {
        float length = direction.Length();
        Direction = length > 1e-12f && float.IsFinite(length) ? direction / length : -Vector3.UnitZ;
        Distance = distance >= 0f ? distance : 0f;
    }

    /// <summary>Gets the unit direction from the centre of the head to the source, head coordinates.</summary>
    public Vector3 Direction { get; }

    /// <summary>Gets the distance from the centre of the head, metres.</summary>
    public float Distance { get; }

    /// <summary>
    /// Gets the azimuth in degrees, -180 to 180: 0 straight ahead, +90 to the right, -90 to the
    /// left, 180 behind (clockwise seen from above).
    /// </summary>
    public float AzimuthDegrees => MathF.Atan2(Direction.X, -Direction.Z) * (180f / MathF.PI);

    /// <summary>Gets the elevation in degrees, -90 (below) to 90 (above).</summary>
    public float ElevationDegrees => MathF.Asin(Math.Clamp(Direction.Y, -1f, 1f)) * (180f / MathF.PI);

    /// <summary>Parameters from angles.</summary>
    /// <param name="azimuthDegrees">Clockwise from straight ahead seen from above (+90 = right).</param>
    /// <param name="elevationDegrees">Up from the horizontal plane.</param>
    /// <param name="distance">Metres.</param>
    /// <returns>The parameters.</returns>
    public static HrtfRenderParameters FromAngles(float azimuthDegrees, float elevationDegrees, float distance)
    {
        float az = azimuthDegrees * (MathF.PI / 180f);
        float el = elevationDegrees * (MathF.PI / 180f);
        float horizontal = MathF.Cos(el);
        return new HrtfRenderParameters(new Vector3(horizontal * MathF.Sin(az), MathF.Sin(el), -horizontal * MathF.Cos(az)), distance);
    }
}
