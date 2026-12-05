using System.Numerics;

namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>Stays at one position.</summary>
public sealed class StaticMotion : SpatialMotion
{
    /// <summary>Creates the motion.</summary>
    /// <param name="position">The position, metres.</param>
    public StaticMotion(Vector3 position)
    {
        Position = position;
    }

    /// <summary>Gets the position, metres.</summary>
    public Vector3 Position { get; }

    /// <inheritdoc />
    public override MotionSample Evaluate(double seconds) => new MotionSample(Position, Vector3.Zero);
}
