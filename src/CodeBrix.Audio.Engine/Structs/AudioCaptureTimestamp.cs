using System.Diagnostics;

namespace CodeBrix.Audio.Engine.Structs;

/// <summary>
/// When one captured buffer's audio was sampled, on the <see cref="Stopwatch"/> timebase.
/// </summary>
/// <remarks>
/// <para>
/// Every time value here is in <see cref="Stopwatch"/> ticks - the units of <see cref="Stopwatch.GetTimestamp"/>,
/// <see cref="Stopwatch.Frequency"/> per second - so it compares directly with any other timestamp taken from
/// <see cref="Stopwatch.GetTimestamp"/> in the same process (video frames, say).
/// <see cref="Stopwatch.GetElapsedTime(long, long)"/> turns a difference into a <see cref="TimeSpan"/>.
/// </para>
/// <para>
/// <see cref="Timestamp"/> is derived from the running FRAME COUNT, not from when the callback happened to
/// run: <c>anchor + FrameIndex / SampleRate</c>, where the anchor ties frame 0 to the clock using the earliest
/// (least delayed) callback arrivals seen while the clock settles, minus the device's known capture latency.
/// Consecutive buffers are therefore exactly <c>FrameCount / SampleRate</c> apart, free of callback jitter. A
/// frame is one sample per channel.
/// </para>
/// <para>
/// The frame count runs on the DEVICE's sample clock, which drifts against the Stopwatch by some tens of parts
/// per million. That drift is not corrected here - <see cref="DriftPpm"/> and <see cref="DriftCorrectionTicks"/>
/// measure it, and correcting it is the job of whatever combines this audio with another clock.
/// </para>
/// </remarks>
public readonly record struct AudioCaptureTimestamp
{
    /// <summary>
    /// The running index of this buffer's first frame: the number of frames delivered before it since the
    /// capture clock was last reset (the device's first buffer after it starts is frame 0). It counts delivered
    /// frames only, so it does not advance over a gap; see <see cref="IsDiscontinuity"/>.
    /// </summary>
    public long FrameIndex { get; init; }

    /// <summary>The number of frames in this buffer (its sample count divided by the channel count).</summary>
    public int FrameCount { get; init; }

    /// <summary>The device's nominal sample rate, in frames per second.</summary>
    public int SampleRate { get; init; }

    /// <summary>
    /// When this buffer's FIRST frame was sampled, in <see cref="Stopwatch"/> ticks - from the frame count
    /// anchored to the clock, and with <see cref="LatencyTicks"/> already taken off.
    /// </summary>
    public long Timestamp { get; init; }

    /// <summary>
    /// When the sample just after this buffer's last frame is due, in <see cref="Stopwatch"/> ticks: the
    /// <see cref="Timestamp"/> the next buffer will carry when no discontinuity intervenes.
    /// </summary>
    public long EndTimestamp { get; init; }

    /// <summary>When this buffer reached the engine, in <see cref="Stopwatch"/> ticks - the raw observation.</summary>
    public long ArrivalTimestamp { get; init; }

    /// <summary>The capture latency, in <see cref="Stopwatch"/> ticks, that was subtracted from <see cref="Timestamp"/>.</summary>
    public long LatencyTicks { get; init; }

    /// <summary>
    /// True when this buffer does not continue the previous one on the timeline: the first buffer after the
    /// device starts (or the clock is reset), or the first buffer after audio was lost - the device delivered
    /// fewer frames than the time that passed - where <see cref="Timestamp"/> jumps forward by the measured gap.
    /// </summary>
    public bool IsDiscontinuity { get; init; }

    /// <summary>
    /// False while the clock is still settling after a (re)start - roughly its first two seconds - during which
    /// the anchor can move EARLIER as less-delayed callbacks are seen. It moves by at most a tenth of a buffer
    /// at a time, so <see cref="Timestamp"/> still increases strictly from buffer to buffer, but consecutive
    /// buffers can overlap slightly until this is true.
    /// </summary>
    public bool IsSettled { get; init; }

    /// <summary>
    /// The measured rate error of the device's sample clock against the <see cref="Stopwatch"/>, in parts per
    /// million: positive means the device delivers MORE frames per Stopwatch second than <see cref="SampleRate"/>
    /// (its true rate is <c>SampleRate * (1 + DriftPpm / 1e6)</c>). Null until about a minute of settled capture
    /// has been observed; afterwards a fit over roughly the last ten minutes.
    /// </summary>
    public double? DriftPpm { get; init; }

    /// <summary>
    /// How far the device clock has drifted from the <see cref="Stopwatch"/> by this buffer, in Stopwatch ticks:
    /// ADD it to <see cref="Timestamp"/> for a drift-corrected time. Positive when the device runs slow (fewer
    /// frames than time). Null whenever <see cref="DriftPpm"/> is.
    /// </summary>
    public long? DriftCorrectionTicks { get; init; }
}
