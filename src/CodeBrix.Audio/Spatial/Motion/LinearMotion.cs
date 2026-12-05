using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>
/// Moves in a straight line from a start point along a direction at a constant speed - endlessly,
/// or for a given length and then stopping, bouncing back or starting again.
/// </summary>
/// <remarks>
/// <see cref="Outward"/> and <see cref="Inward"/> build the common cases: a sound receding from a
/// point (often the listener) and one approaching it. Immutable and thread-safe.
/// </remarks>
public sealed class LinearMotion : SpatialMotion
{
    private readonly Vector3 unitDirection;

    /// <summary>Creates the motion.</summary>
    /// <param name="start">Where it starts, metres.</param>
    /// <param name="direction">Which way it moves (any length but zero).</param>
    /// <param name="speed">Metres per second, zero or more.</param>
    /// <param name="length">How far it goes before <paramref name="end"/> applies, metres; null = for ever.</param>
    /// <param name="end">What happens at the end of <paramref name="length"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range.</exception>
    public LinearMotion(Vector3 start, Vector3 direction, float speed, float? length = null, LinearMotionEnd end = LinearMotionEnd.Stop)
    {
        float directionLength = direction.Length();
        if (!(directionLength > 0f) || float.IsInfinity(directionLength))
        {
            throw new ArgumentOutOfRangeException(nameof(direction), direction, "The direction must be a non-zero, finite vector.");
        }
        if (!(speed >= 0f) || float.IsInfinity(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "The speed must be zero or a positive, finite number.");
        }
        if (length.HasValue && (!(length.Value >= 0f) || float.IsInfinity(length.Value)))
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "The length must be zero or a positive, finite number.");
        }

        Start = start;
        Direction = direction;
        Speed = speed;
        Length = length;
        End = end;
        unitDirection = direction / directionLength;
    }

    /// <summary>Gets where it starts, metres.</summary>
    public Vector3 Start { get; }

    /// <summary>Gets which way it moves (as given).</summary>
    public Vector3 Direction { get; }

    /// <summary>Gets the speed, metres per second.</summary>
    public float Speed { get; }

    /// <summary>Gets how far it goes before <see cref="End"/> applies, metres; null = for ever.</summary>
    public float? Length { get; }

    /// <summary>Gets what happens at the end of <see cref="Length"/>.</summary>
    public LinearMotionEnd End { get; }

    /// <summary>
    /// Moves away from a point: starting <paramref name="startDistance"/> metres from
    /// <paramref name="origin"/> along <paramref name="direction"/> and going further out.
    /// </summary>
    /// <param name="origin">The point it moves away from.</param>
    /// <param name="direction">The direction from the origin.</param>
    /// <param name="speed">Metres per second.</param>
    /// <param name="startDistance">How far from the origin it starts, metres.</param>
    /// <param name="stopDistance">How far from the origin it stops, metres; null = never.</param>
    /// <param name="relativeToListener">True: the origin is the listener's position (the origin argument is then an offset from it).</param>
    /// <returns>The motion.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range, or the stop is nearer than the start.</exception>
    public static LinearMotion Outward(Vector3 origin, Vector3 direction, float speed, float startDistance = 0f,
        float? stopDistance = null, bool relativeToListener = false)
    {
        Vector3 unit = Normalised(direction, nameof(direction));
        float? length = null;
        if (stopDistance.HasValue)
        {
            if (!(stopDistance.Value >= startDistance))
            {
                throw new ArgumentOutOfRangeException(nameof(stopDistance), stopDistance, "Moving outward, the stop distance must be at least the start distance.");
            }
            length = stopDistance.Value - startDistance;
        }
        return new LinearMotion(origin + unit * startDistance, unit, speed, length) { RelativeToListener = relativeToListener };
    }

    /// <summary>
    /// Moves towards a point: starting <paramref name="startDistance"/> metres from
    /// <paramref name="origin"/> along <paramref name="direction"/> and coming in, stopping
    /// <paramref name="stopDistance"/> metres from it.
    /// </summary>
    /// <param name="origin">The point it moves towards.</param>
    /// <param name="direction">The direction from the origin to the start point.</param>
    /// <param name="speed">Metres per second.</param>
    /// <param name="startDistance">How far from the origin it starts, metres.</param>
    /// <param name="stopDistance">How far from the origin it stops, metres (default 0: at the origin).</param>
    /// <param name="relativeToListener">True: the origin is the listener's position (the origin argument is then an offset from it).</param>
    /// <returns>The motion.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of range, or the stop is further than the start.</exception>
    public static LinearMotion Inward(Vector3 origin, Vector3 direction, float speed, float startDistance,
        float stopDistance = 0f, bool relativeToListener = false)
    {
        Vector3 unit = Normalised(direction, nameof(direction));
        if (!(stopDistance >= 0f && stopDistance <= startDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(stopDistance), stopDistance, "Moving inward, the stop distance must be 0 to the start distance.");
        }
        return new LinearMotion(origin + unit * startDistance, -unit, speed, startDistance - stopDistance) { RelativeToListener = relativeToListener };
    }

    /// <summary>Moves from one point to another at a constant speed.</summary>
    /// <param name="from">The start, metres.</param>
    /// <param name="to">The end, metres (different from the start).</param>
    /// <param name="speed">Metres per second.</param>
    /// <param name="end">What happens on arrival (default: stop).</param>
    /// <returns>The motion.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The points are the same, or the speed is out of range.</exception>
    public static LinearMotion Between(Vector3 from, Vector3 to, float speed, LinearMotionEnd end = LinearMotionEnd.Stop)
    {
        Vector3 path = to - from;
        return new LinearMotion(from, Normalised(path, nameof(to)), speed, path.Length(), end);
    }

    /// <inheritdoc />
    public override MotionSample Evaluate(double seconds)
    {
        double travelled = Speed * Math.Max(seconds, 0.0);
        double along = travelled;
        double sign = 1.0;
        if (Length.HasValue)
        {
            double length = Length.Value;
            switch (End)
            {
                case LinearMotionEnd.Bounce:
                    if (length <= 0.0)
                    {
                        along = 0.0;
                        sign = 0.0;
                        break;
                    }
                    double cycle = travelled % (2.0 * length);
                    if (cycle <= length)
                    {
                        along = cycle;
                    }
                    else
                    {
                        along = 2.0 * length - cycle;
                        sign = -1.0;
                    }
                    break;
                case LinearMotionEnd.Loop:
                    along = length > 0.0 ? travelled % length : 0.0;
                    if (length <= 0.0)
                    {
                        sign = 0.0;
                    }
                    break;
                default:
                    if (travelled >= length)
                    {
                        along = length;
                        sign = 0.0;
                    }
                    break;
            }
        }

        Vector3 position = Start + unitDirection * (float)along;
        Vector3 velocity = unitDirection * (float)(Speed * sign);
        return new MotionSample(position, velocity);
    }

    private static Vector3 Normalised(Vector3 direction, string name)
    {
        float length = direction.Length();
        if (!(length > 0f) || float.IsInfinity(length))
        {
            throw new ArgumentOutOfRangeException(name, direction, "The direction must be a non-zero, finite vector.");
        }
        return direction / length;
    }
}
