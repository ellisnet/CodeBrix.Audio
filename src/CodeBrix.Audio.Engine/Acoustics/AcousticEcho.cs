namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A discrete echo: the sound coming back from a distant surface (a canyon wall, the far end of a
/// cave) after a delay long enough to be heard as a separate repeat, losing treble on the way and, with
/// feedback, repeating as it bounces back and forth.
/// </summary>
/// <param name="DelaySeconds">When the first repeat arrives after the direct sound, seconds (0.01 to 4).</param>
/// <param name="Level">The first repeat's amplitude relative to the direct sound (0 to 1).</param>
/// <param name="Damping">How much treble each pass loses, 0 (none) to 0.95 (very dull).</param>
/// <param name="Feedback">How much of each repeat comes back again after the same delay, 0 (one repeat) to 0.9.</param>
public readonly record struct AcousticEcho(float DelaySeconds, float Level, float Damping = 0.3f, float Feedback = 0f)
{
    /// <summary>The longest echo delay a location may have, seconds.</summary>
    public const float MaximumDelaySeconds = 4f;

    internal void Validate(string name)
    {
        if (!(DelaySeconds >= 0.01f && DelaySeconds <= MaximumDelaySeconds))
        {
            throw new ArgumentOutOfRangeException(name, DelaySeconds, "An echo's delay must be 0.01 to 4 seconds.");
        }

        if (!(Level >= 0f && Level <= 1f))
        {
            throw new ArgumentOutOfRangeException(name, Level, "An echo's level must be 0 to 1.");
        }

        if (!(Damping >= 0f && Damping <= 0.95f))
        {
            throw new ArgumentOutOfRangeException(name, Damping, "An echo's damping must be 0 to 0.95.");
        }

        if (!(Feedback >= 0f && Feedback <= 0.9f))
        {
            throw new ArgumentOutOfRangeException(name, Feedback, "An echo's feedback must be 0 to 0.9.");
        }
    }
}
