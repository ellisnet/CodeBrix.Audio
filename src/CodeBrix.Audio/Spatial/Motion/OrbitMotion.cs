using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>
/// Circles a centre at a constant radius and angular speed, in the plane perpendicular to an axis.
/// </summary>
/// <remarks>
/// <para>
/// The axis defaults to +Y (up), giving a horizontal circle. The start angle is measured in the
/// plane from the "ahead" direction: the part of -Z (forward) perpendicular to the axis, or, when
/// the axis is along Z, from +Y (up). With the default axis, angle 0 is straight ahead of the
/// centre and 90 degrees is to its right when turning <see cref="OrbitDirection.Clockwise"/>.
/// </para>
/// <para>
/// <see cref="AroundListener"/> builds the classic test: a sound circling the listener's head
/// (and following the listener if the listener walks). Immutable and thread-safe.
/// </para>
/// </remarks>
public sealed class OrbitMotion : SpatialMotion
{
    private readonly Vector3 zeroDirection;
    private readonly Vector3 quarterDirection;
    private readonly double radiansPerSecond;
    private readonly double startRadians;

    /// <summary>Creates the motion.</summary>
    /// <param name="centre">The centre, metres (an offset from the listener when <see cref="SpatialMotion.RelativeToListener"/> is set).</param>
    /// <param name="radius">The radius, metres (zero or more).</param>
    /// <param name="degreesPerSecond">The angular speed, degrees per second (zero or more; 90 = a turn every 4 s).</param>
    /// <param name="direction">Which way it turns.</param>
    /// <param name="startAngleDegrees">Where on the circle it starts, degrees from "ahead" in the direction of travel.</param>
    /// <param name="axis">The axis of the circle; null = +Y (a horizontal circle).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public OrbitMotion(Vector3 centre, float radius, float degreesPerSecond, OrbitDirection direction = OrbitDirection.Clockwise,
        float startAngleDegrees = 0f, Vector3? axis = null)
    {
        if (!(radius >= 0f) || float.IsInfinity(radius))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "The radius must be zero or a positive, finite number.");
        }
        if (!(degreesPerSecond >= 0f) || float.IsInfinity(degreesPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(degreesPerSecond), degreesPerSecond, "The angular speed must be zero or a positive, finite number.");
        }
        if (!float.IsFinite(startAngleDegrees))
        {
            throw new ArgumentOutOfRangeException(nameof(startAngleDegrees), startAngleDegrees, "The start angle must be finite.");
        }
        Vector3 axisValue = axis ?? Vector3.UnitY;
        float axisLength = axisValue.Length();
        if (!(axisLength > 0f) || float.IsInfinity(axisLength))
        {
            throw new ArgumentOutOfRangeException(nameof(axis), axis, "The axis must be a non-zero, finite vector.");
        }

        Centre = centre;
        Radius = radius;
        DegreesPerSecond = degreesPerSecond;
        Direction = direction;
        StartAngleDegrees = startAngleDegrees;
        Axis = axisValue / axisLength;

        Vector3 ahead = -Vector3.UnitZ - Vector3.Dot(-Vector3.UnitZ, Axis) * Axis;
        if (ahead.Length() < 1e-4f)
        {
            ahead = Vector3.UnitY - Vector3.Dot(Vector3.UnitY, Axis) * Axis;
        }
        zeroDirection = Vector3.Normalize(ahead);
        // e0 x axis turns clockwise seen from the axis's positive end; axis x e0 counter-clockwise.
        quarterDirection = direction == OrbitDirection.Clockwise
            ? Vector3.Cross(zeroDirection, Axis)
            : Vector3.Cross(Axis, zeroDirection);
        radiansPerSecond = degreesPerSecond * Math.PI / 180.0;
        startRadians = startAngleDegrees * Math.PI / 180.0;
    }

    /// <summary>Gets the centre, metres.</summary>
    public Vector3 Centre { get; }

    /// <summary>Gets the radius, metres.</summary>
    public float Radius { get; }

    /// <summary>Gets the angular speed, degrees per second.</summary>
    public float DegreesPerSecond { get; }

    /// <summary>Gets which way it turns.</summary>
    public OrbitDirection Direction { get; }

    /// <summary>Gets where on the circle it starts, degrees from "ahead".</summary>
    public float StartAngleDegrees { get; }

    /// <summary>Gets the axis of the circle (unit length).</summary>
    public Vector3 Axis { get; }

    /// <summary>
    /// A horizontal circle around the listener's head, starting straight ahead.
    /// </summary>
    /// <param name="radius">The radius, metres.</param>
    /// <param name="secondsPerTurn">How long one full turn takes, seconds (positive).</param>
    /// <param name="direction">Which way it turns (default clockwise: ahead, right, behind, left).</param>
    /// <param name="height">How far above (positive) or below the listener's ears the circle is, metres.</param>
    /// <returns>The motion, relative to the listener.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public static OrbitMotion AroundListener(float radius, float secondsPerTurn, OrbitDirection direction = OrbitDirection.Clockwise, float height = 0f)
    {
        if (!(secondsPerTurn > 0f) || float.IsInfinity(secondsPerTurn))
        {
            throw new ArgumentOutOfRangeException(nameof(secondsPerTurn), secondsPerTurn, "A turn must take a positive, finite time.");
        }
        return new OrbitMotion(new Vector3(0f, height, 0f), radius, 360f / secondsPerTurn, direction) { RelativeToListener = true };
    }

    /// <inheritdoc />
    public override MotionSample Evaluate(double seconds)
    {
        double angle = startRadians + radiansPerSecond * Math.Max(seconds, 0.0);
        angle %= 2.0 * Math.PI;
        float cos = (float)Math.Cos(angle);
        float sin = (float)Math.Sin(angle);
        Vector3 position = Centre + Radius * (cos * zeroDirection + sin * quarterDirection);
        float speed = (float)(Radius * radiansPerSecond);
        Vector3 velocity = speed * (-sin * zeroDirection + cos * quarterDirection);
        return new MotionSample(position, velocity);
    }
}
