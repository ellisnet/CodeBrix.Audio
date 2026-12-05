namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>Which way an <see cref="OrbitMotion"/> turns, seen looking down its axis from the axis's positive end.</summary>
public enum OrbitDirection
{
    /// <summary>Clockwise (with the default vertical axis: from ahead to the right, behind, the left).</summary>
    Clockwise = 0,

    /// <summary>Counter-clockwise (with the default vertical axis: from ahead to the left, behind, the right).</summary>
    CounterClockwise = 1,
}
