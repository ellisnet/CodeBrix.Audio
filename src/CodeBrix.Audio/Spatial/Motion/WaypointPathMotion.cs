using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>
/// Follows timed waypoints, in straight lines or a smooth curve, once or looping.
/// </summary>
/// <remarks>
/// <para>
/// Before the first waypoint's time it waits at the first waypoint; after the last (when not
/// looping) it stays at the last, with zero velocity. When looping, the time wraps round every
/// <c>last waypoint's time</c> seconds, so for a seamless loop start at time 0 and make the last
/// waypoint the same place as the first - the smooth curve then also joins smoothly.
/// </para>
/// <para>Immutable and thread-safe (the waypoints are copied).</para>
/// </remarks>
public sealed class WaypointPathMotion : SpatialMotion
{
    private readonly Waypoint[] points;

    /// <summary>Creates the path.</summary>
    /// <param name="waypoints">At least one waypoint, in strictly increasing time order, times zero or more.</param>
    /// <param name="interpolation">Straight lines or a smooth curve.</param>
    /// <param name="loop">Whether to start again after the last waypoint.</param>
    /// <exception cref="ArgumentNullException"><paramref name="waypoints"/> is null.</exception>
    /// <exception cref="ArgumentException">There are no waypoints, the times are not increasing, or a loop has no length.</exception>
    public WaypointPathMotion(IEnumerable<Waypoint> waypoints, WaypointInterpolation interpolation = WaypointInterpolation.Linear, bool loop = false)
    {
        if (waypoints == null)
        {
            throw new ArgumentNullException(nameof(waypoints));
        }
        points = waypoints.ToArray();
        if (points.Length == 0)
        {
            throw new ArgumentException("A path needs at least one waypoint.", nameof(waypoints));
        }
        for (int i = 0; i < points.Length; i++)
        {
            if (!double.IsFinite(points[i].TimeSeconds) || points[i].TimeSeconds < 0.0 || (i > 0 && points[i].TimeSeconds <= points[i - 1].TimeSeconds))
            {
                throw new ArgumentException("Waypoint times must be finite, zero or more and strictly increasing.", nameof(waypoints));
            }
        }
        if (loop && points[^1].TimeSeconds <= 0.0)
        {
            throw new ArgumentException("A looping path's last waypoint must have a time after 0.", nameof(waypoints));
        }

        Interpolation = interpolation;
        Loop = loop;
    }

    /// <summary>Gets the waypoints (a copy).</summary>
    public IReadOnlyList<Waypoint> Waypoints => points.ToArray();

    /// <summary>Gets how the path moves between waypoints.</summary>
    public WaypointInterpolation Interpolation { get; }

    /// <summary>Gets whether the path starts again after the last waypoint.</summary>
    public bool Loop { get; }

    /// <summary>Gets the time of the last waypoint, seconds (the loop length when looping).</summary>
    public double DurationSeconds => points[^1].TimeSeconds;

    /// <inheritdoc />
    public override MotionSample Evaluate(double seconds)
    {
        double t = Math.Max(seconds, 0.0);
        if (Loop)
        {
            t %= DurationSeconds;
        }
        if (points.Length == 1 || t <= points[0].TimeSeconds)
        {
            return new MotionSample(points[0].Position, Vector3.Zero);
        }
        if (t >= points[^1].TimeSeconds)
        {
            return new MotionSample(points[^1].Position, Vector3.Zero);
        }

        int i = Segment(t);
        Waypoint a = points[i];
        Waypoint b = points[i + 1];
        double h = b.TimeSeconds - a.TimeSeconds;
        double u = (t - a.TimeSeconds) / h;

        if (Interpolation == WaypointInterpolation.Linear)
        {
            Vector3 delta = b.Position - a.Position;
            return new MotionSample(a.Position + delta * (float)u, delta / (float)h);
        }

        Vector3 m0 = Tangent(i);
        Vector3 m1 = Tangent(i + 1);
        double u2 = u * u;
        double u3 = u2 * u;
        float h00 = (float)(2 * u3 - 3 * u2 + 1);
        float h10 = (float)(u3 - 2 * u2 + u);
        float h01 = (float)(-2 * u3 + 3 * u2);
        float h11 = (float)(u3 - u2);
        float hf = (float)h;
        Vector3 position = h00 * a.Position + h10 * hf * m0 + h01 * b.Position + h11 * hf * m1;
        float d00 = (float)(6 * u2 - 6 * u);
        float d10 = (float)(3 * u2 - 4 * u + 1);
        float d01 = (float)(-6 * u2 + 6 * u);
        float d11 = (float)(3 * u2 - 2 * u);
        Vector3 velocity = (d00 * a.Position + d01 * b.Position) / hf + d10 * m0 + d11 * m1;
        return new MotionSample(position, velocity);
    }

    // The index of the waypoint that starts the segment holding t (points[0].Time < t < points[^1].Time).
    private int Segment(double t)
    {
        int low = 0;
        int high = points.Length - 1;
        while (high - low > 1)
        {
            int middle = (low + high) / 2;
            if (points[middle].TimeSeconds <= t)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return low;
    }

    // The velocity the smooth curve has at waypoint i: Catmull-Rom's tangent for uneven times,
    // one-sided at the ends of an open path, wrapped round at the ends of a looping one.
    private Vector3 Tangent(int i)
    {
        int last = points.Length - 1;
        if (points.Length == 2 && !Loop)
        {
            return (points[1].Position - points[0].Position) / (float)(points[1].TimeSeconds - points[0].TimeSeconds);
        }

        Vector3 before;
        Vector3 after;
        double span;
        if (i > 0 && i < last)
        {
            before = points[i - 1].Position;
            after = points[i + 1].Position;
            span = points[i + 1].TimeSeconds - points[i - 1].TimeSeconds;
        }
        else if (Loop && points.Length >= 3)
        {
            // The end points are one place (for a seamless loop): its neighbours are the second
            // waypoint and the one before the last, a loop's length apart.
            before = points[last - 1].Position;
            after = points[1].Position;
            span = points[1].TimeSeconds + (DurationSeconds - points[last - 1].TimeSeconds);
        }
        else if (i == 0)
        {
            before = points[0].Position;
            after = points[1].Position;
            span = points[1].TimeSeconds - points[0].TimeSeconds;
        }
        else
        {
            before = points[last - 1].Position;
            after = points[last].Position;
            span = points[last].TimeSeconds - points[last - 1].TimeSeconds;
        }
        return (after - before) / (float)span;
    }
}
