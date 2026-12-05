namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>How a <see cref="WaypointPathMotion"/> moves between its waypoints.</summary>
public enum WaypointInterpolation
{
    /// <summary>Straight lines at constant speed between waypoints (the velocity jumps at each one).</summary>
    Linear = 0,

    /// <summary>
    /// A smooth curve through every waypoint (a cubic Hermite spline with Catmull-Rom tangents
    /// scaled for uneven timing): position and velocity are continuous.
    /// </summary>
    Smooth = 1,
}
