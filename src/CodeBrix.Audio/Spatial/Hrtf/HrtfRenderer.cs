using System;

namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>
/// The per-source half of an <see cref="HrtfModel"/>: renders one mono signal to the two ears
/// from a direction and distance that change as it plays, smoothing its own parameters so that
/// movement never clicks.
/// </summary>
/// <remarks>
/// <para>
/// CONTRACT (for implementers and for anything that drives a renderer):
/// </para>
/// <list type="bullet">
/// <item><description>
/// <see cref="Process"/> is called on the audio thread, by one thread at a time, in signal order.
/// It must not allocate, lock, block or throw in normal operation. It is called with at most
/// <see cref="HrtfRendererSetup.MaxFramesPerCall"/> frames (a scene passes exactly its sub-block,
/// 32 frames by default, every time).
/// </description></item>
/// <item><description>
/// The parameters given to a call are the TARGET for the END of that call. The renderer moves
/// towards them in its own way (the analytic head approaches them with a short time constant and
/// interpolates per sample; a measured HRTF may crossfade between filters), and the first call
/// after creation or <see cref="Reset"/> may jump straight to them.
/// </description></item>
/// <item><description>
/// The output is ADDED to <c>left</c> and <c>right</c>, which the caller has cleared or is
/// accumulating into; spans are the same length as the input. The renderer is linear in its
/// input for fixed parameters, so a caller may fade one in or out by scaling the input.
/// </description></item>
/// <item><description>
/// <see cref="LatencyFrames"/> is the constant delay the renderer adds to a source straight ahead
/// (the delay it uses to make interaural time differences possible, or a filter's bulk delay). It
/// must not change during the renderer's life. Callers use it to line up anything mixed with the
/// rendered signal (the scene delays its unspatialised path by it).
/// </description></item>
/// <item><description>
/// <see cref="Reset"/> forgets all history (delay lines, filter states, smoothing), as if newly
/// created. It is called on the audio thread, so it must not allocate either.
/// </description></item>
/// </list>
/// </remarks>
public abstract class HrtfRenderer
{
    /// <summary>Gets the constant delay this renderer adds, in frames (zero or more).</summary>
    public abstract int LatencyFrames { get; }

    /// <summary>
    /// Renders a block of mono input towards the given direction and distance, ADDING the result
    /// to the two ear signals.
    /// </summary>
    /// <param name="input">The mono input, at most the setup's maximum frames.</param>
    /// <param name="target">Where the source is by the end of this block.</param>
    /// <param name="left">The left ear, same length as the input; added to.</param>
    /// <param name="right">The right ear, same length as the input; added to.</param>
    public abstract void Process(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right);

    /// <summary>Forgets all history, as if newly created. Must not allocate.</summary>
    public abstract void Reset();
}
