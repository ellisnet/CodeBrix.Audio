using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>A point a <see cref="WaypointPathMotion"/> passes through at a given time.</summary>
public readonly struct Waypoint
{
    /// <summary>Creates a waypoint.</summary>
    /// <param name="timeSeconds">When the path is here, seconds after the motion starts.</param>
    /// <param name="position">Where, metres.</param>
    public Waypoint(double timeSeconds, Vector3 position)
    {
        TimeSeconds = timeSeconds;
        Position = position;
    }

    /// <summary>Gets when the path is here, seconds after the motion starts.</summary>
    public double TimeSeconds { get; }

    /// <summary>Gets where, metres.</summary>
    public Vector3 Position { get; }
}
