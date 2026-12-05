namespace CodeBrix.Audio.Spatial.Motion;

/// <summary>What a <see cref="LinearMotion"/> with a length does when it reaches the end.</summary>
public enum LinearMotionEnd
{
    /// <summary>Stops there and stays.</summary>
    Stop = 0,

    /// <summary>Turns round and comes back, and so on for ever.</summary>
    Bounce = 1,

    /// <summary>Jumps back to the start and goes again (a jump, so give the sound a reason to be silent there).</summary>
    Loop = 2,
}
