using System;

namespace CodeBrix.Audio.Spatial.Models;

/// <summary>
/// How an emitter's level falls with its distance from the listener.
/// </summary>
/// <remarks>
/// <para>
/// Built in: <see cref="Default"/> (a <see cref="KneeDistanceModel"/>: 1/d up to a knee, then
/// 3 dB per doubling, fading out before a maximum distance), <see cref="InverseDistanceModel"/>
/// (1/d from a minimum distance, with a roll-off factor) and <see cref="FromFunction"/> (any
/// curve). Derive from this class for anything else.
/// </para>
/// <para>
/// THREADING. <see cref="GetGain"/> is called on the audio thread, once per emitter per sub-block
/// (every 32 samples by default). Implementations must be fast, must not allocate or lock, and
/// must be safe to call from any thread; the built-in models are immutable. A model may be shared
/// by any number of emitters and scenes.
/// </para>
/// </remarks>
public abstract class DistanceModel
{
    /// <summary>
    /// Gets the built-in default: a <see cref="KneeDistanceModel"/> with its default settings (gain 1
    /// at 1 m, 1/d to 12 m, then 3 dB per doubling, fading to silence between 70 and 80 m).
    /// </summary>
    public static DistanceModel Default { get; } = new KneeDistanceModel();

    /// <summary>Gets a model that does not change the level with distance at all.</summary>
    public static DistanceModel None { get; } = FromFunction(_ => 1f);

    /// <summary>The linear gain for a source <paramref name="distance"/> metres from the listener.</summary>
    /// <param name="distance">Metres, zero or more.</param>
    /// <returns>A linear gain, zero or more (NaN and negative results are treated as 0).</returns>
    public abstract float GetGain(float distance);

    /// <summary>A model from any curve.</summary>
    /// <param name="gainForDistance">
    /// Returns the linear gain for a distance in metres. Called on the audio thread: keep it fast,
    /// allocation-free and thread-safe.
    /// </param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="gainForDistance"/> is null.</exception>
    public static DistanceModel FromFunction(Func<float, float> gainForDistance)
    {
        if (gainForDistance == null)
        {
            throw new ArgumentNullException(nameof(gainForDistance));
        }
        return new FunctionDistanceModel(gainForDistance);
    }

    private sealed class FunctionDistanceModel : DistanceModel
    {
        private readonly Func<float, float> function;

        public FunctionDistanceModel(Func<float, float> function) => this.function = function;

        public override float GetGain(float distance) => function(distance);
    }
}
