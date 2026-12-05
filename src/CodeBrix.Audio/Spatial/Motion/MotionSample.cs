using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>Where a moving thing is at a moment, and how fast it is moving.</summary>
public readonly struct MotionSample
{
    /// <summary>Creates a sample.</summary>
    /// <param name="position">The position, metres.</param>
    /// <param name="velocity">The velocity, metres per second.</param>
    public MotionSample(Vector3 position, Vector3 velocity)
    {
        Position = position;
        Velocity = velocity;
    }

    /// <summary>Gets the position, metres.</summary>
    public Vector3 Position { get; }

    /// <summary>Gets the velocity, metres per second.</summary>
    public Vector3 Velocity { get; }
}
