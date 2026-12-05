namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// How much duller and quieter a source straight behind the listener is than the same source in
/// front - the analytic head model's cue for telling front from back.
/// </summary>
/// <param name="HighCutDb">Cut of the high frequencies directly behind, dB (a high shelf at 2 kHz).</param>
/// <param name="LevelDb">Level drop of the whole sound directly behind, dB.</param>
/// <remarks>
/// It grows from nothing at the sides to its full amount straight behind (as b^1.5 with b the
/// backward component of the direction).
/// </remarks>
public readonly record struct RearCue(float HighCutDb, float LevelDb)
{
    /// <summary>Gets the default: an 8 dB high cut and a 2 dB level drop straight behind.</summary>
    public static RearCue Default => new RearCue(8f, 2f);

    /// <summary>Gets no rear cue.</summary>
    public static RearCue Off => new RearCue(0f, 0f);
}
