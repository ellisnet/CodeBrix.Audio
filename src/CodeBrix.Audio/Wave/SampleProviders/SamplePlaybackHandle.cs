namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// Refers to one play started by <see cref="SamplePlaybackPool.Play"/>, for stopping it or changing
/// its rate or gain while it sounds.
/// </summary>
/// <remarks>
/// A pool reuses a finished play's voice for the next play, so a handle remembers WHICH play it
/// was given for: once its play has ended, every method does nothing and returns false, and can
/// never reach a later play that happens to use the same voice. The default value is an invalid
/// handle, which is also what <see cref="SamplePlaybackPool.Play"/> returns when it had to drop a
/// play. All methods are safe from any control thread.
/// </remarks>
public readonly struct SamplePlaybackHandle
{
    private readonly SamplePlaybackPool pool;
    private readonly SamplePlayback voice;
    private readonly long generation;

    internal SamplePlaybackHandle(SamplePlaybackPool pool, SamplePlayback voice, long generation)
    {
        this.pool = pool;
        this.voice = voice;
        this.generation = generation;
    }

    /// <summary>Gets whether the handle refers to a play at all (false for a dropped play or the default value).</summary>
    public bool IsValid => pool != null;

    /// <summary>Gets whether the play is still sounding (or waiting out its delay).</summary>
    public bool IsPlaying => pool != null && pool.IsPlaying(voice, generation);

    /// <summary>
    /// Stops the play with a fade-out, taking effect at the start of the pool's next block.
    /// </summary>
    /// <param name="fadeSeconds">How long the fade takes, in seconds of output; 0 ends the play at the next block.</param>
    /// <returns>True when the play was still sounding and has been asked to stop.</returns>
    /// <exception cref="System.ArgumentOutOfRangeException"><paramref name="fadeSeconds"/> is negative or not finite.</exception>
    public bool Stop(double fadeSeconds = SamplePlayback.DefaultStopFadeSeconds) =>
        pool != null && pool.Stop(voice, generation, fadeSeconds);

    /// <summary>
    /// Changes the play's rate (a ratio of the recording's speed, as <see cref="SamplePlaybackOptions.Rate"/>),
    /// from the start of the pool's next block.
    /// </summary>
    /// <param name="rate">The new rate; must be positive.</param>
    /// <returns>True when the play was still sounding and has been changed.</returns>
    /// <exception cref="System.ArgumentOutOfRangeException"><paramref name="rate"/> is not a positive, finite number.</exception>
    public bool SetRate(double rate) => pool != null && pool.SetRate(voice, generation, rate);

    /// <summary>
    /// Changes the play's linear gain; the new gain glides in over a few milliseconds from the start
    /// of the pool's next block.
    /// </summary>
    /// <param name="gain">The new gain; must not be negative.</param>
    /// <returns>True when the play was still sounding and has been changed.</returns>
    /// <exception cref="System.ArgumentOutOfRangeException"><paramref name="gain"/> is negative or not finite.</exception>
    public bool SetGain(float gain) => pool != null && pool.SetGain(voice, generation, gain);
}
