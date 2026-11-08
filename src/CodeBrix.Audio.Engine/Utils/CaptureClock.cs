using System.Diagnostics;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Utils;

/// <summary>
/// Turns a capture device's stream of buffers into <see cref="AudioCaptureTimestamp"/> values: timestamps
/// from the running frame count anchored to the <see cref="Stopwatch"/>, discontinuity detection and a drift
/// estimate. Backend-neutral - it sees only frame counts, the sample rate and arrival times - so every
/// <see cref="Abstracts.Devices.AudioCaptureDevice"/> gets the same behaviour.
/// </summary>
/// <remarks>
/// <para>
/// THE MODEL. A buffer of <c>f</c> frames whose first frame is frame <c>n</c> arrives at <c>arrival</c>. Its
/// last frame cannot have been sampled after it arrived, so <c>arrival - ticks(n + f)</c> - the "implied
/// anchor" - is the latest moment frame 0 can have been sampled, plus whatever delay this callback had.
/// Callback delay is never negative, so the EARLIEST implied anchor seen is the best estimate of the true
/// anchor. That minimum is taken over the settle window only: after it, a falling implied anchor means the
/// device clock runs fast, which is drift to be measured, not an anchor error to be absorbed.
/// </para>
/// <para>
/// DRIFT. After settling, each buffer's residual (its implied anchor minus the anchor) is the callback delay
/// plus the drift accumulated so far. The minimum residual of each block of device time strips the delay, and
/// a least-squares line through the recent block minima gives the drift slope.
/// </para>
/// <para>
/// DISCONTINUITIES. Lost audio (an overrun) makes every later residual jump up by the lost time and stay
/// there; a stall without loss makes callbacks late and then catches up. So a jump is only believed when
/// EVERY buffer for a confirmation window stays above the floor by more than a threshold; the anchor then
/// moves forward by the smallest residual excess seen in that window and the buffer is flagged.
/// </para>
/// Not thread-safe: one instance is driven by one capture thread. <see cref="Reset"/> is called on it too.
/// </remarks>
internal sealed class CaptureClock
{
    /// <summary>Tuning for a <see cref="CaptureClock"/>; tests shrink the windows.</summary>
    internal readonly record struct Settings(
        TimeSpan SettleWindow,
        TimeSpan DriftBlock,
        int MaxDriftBlocks,
        int MinDriftBlocks,
        TimeSpan DiscontinuityConfirmation,
        int DiscontinuityConfirmationBuffers,
        TimeSpan MinDiscontinuity)
    {
        /// <summary>
        /// Two seconds to settle; five-second drift blocks, fitted over the last ten minutes once a minute's
        /// worth exist; a gap must persist for a second and four buffers, and exceed 20 ms (or two of the
        /// largest buffers seen, whichever is more).
        /// </summary>
        public static Settings Default { get; } = new(
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), 120, 12,
            TimeSpan.FromSeconds(1), 4, TimeSpan.FromMilliseconds(20));
    }

    private readonly long _frequency;
    private readonly long _settleTicks;
    private readonly long _blockTicks;
    private readonly int _minDriftBlocks;
    private readonly long _confirmTicks;
    private readonly int _confirmBuffers;
    private readonly long _minGapTicks;

    private bool _started;
    private int _rate;
    private long _frameIndex;
    private long _anchor;
    private long _target;
    private long _settleStart;
    private bool _settled;
    private int _previousFrames;
    private long _maxBufferTicks;

    private long _floor;
    private bool _highRun;
    private long _highRunStart;
    private long _highRunMin;
    private int _highRunCount;

    private long _blockEndX;
    private long _blockMinX;
    private long _blockMinY;
    private readonly double[] _blockX;
    private readonly double[] _blockY;
    private int _blockCount;
    private int _blockHead;
    private double? _slope;

    /// <summary>Creates a clock on the real <see cref="Stopwatch"/> with the default settings.</summary>
    public CaptureClock() : this(Stopwatch.Frequency, Settings.Default) { }

    /// <summary>Creates a clock for a timebase of <paramref name="frequency"/> ticks per second.</summary>
    internal CaptureClock(long frequency, Settings settings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.MaxDriftBlocks, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.MinDriftBlocks, 2);

        _frequency = frequency;
        _settleTicks = ToTicks(settings.SettleWindow);
        _blockTicks = Math.Max(1, ToTicks(settings.DriftBlock));
        _minDriftBlocks = Math.Min(settings.MinDriftBlocks, settings.MaxDriftBlocks);
        _confirmTicks = ToTicks(settings.DiscontinuityConfirmation);
        _confirmBuffers = Math.Max(1, settings.DiscontinuityConfirmationBuffers);
        _minGapTicks = ToTicks(settings.MinDiscontinuity);
        _blockX = new double[settings.MaxDriftBlocks];
        _blockY = new double[settings.MaxDriftBlocks];
    }

    /// <summary>Forgets everything: the next buffer is frame 0 and is flagged as a discontinuity.</summary>
    public void Reset() => _started = false;

    /// <summary>Stamps the next buffer.</summary>
    /// <param name="frameCount">Frames in the buffer.</param>
    /// <param name="sampleRate">The device's nominal sample rate.</param>
    /// <param name="arrival">When the buffer arrived, in this clock's ticks.</param>
    /// <param name="latencyTicks">Known capture latency to subtract, in this clock's ticks.</param>
    public AudioCaptureTimestamp Next(int frameCount, int sampleRate, long arrival, long latencyTicks)
    {
        if (frameCount < 0) frameCount = 0;

        if (sampleRate <= 0)
        {
            // Nothing to count frames against: report the arrival and keep no state.
            _started = false;
            return new AudioCaptureTimestamp
            {
                FrameCount = frameCount, Timestamp = arrival - latencyTicks, EndTimestamp = arrival - latencyTicks,
                ArrivalTimestamp = arrival, LatencyTicks = latencyTicks, IsDiscontinuity = true
            };
        }

        bool discontinuity;
        if (!_started || sampleRate != _rate)
        {
            Start(frameCount, sampleRate, arrival);
            discontinuity = true;
        }
        else
        {
            discontinuity = Observe(frameCount, arrival);
        }

        var n = _frameIndex;
        var start = _anchor + FramesToTicks(n) - latencyTicks;
        var end = _anchor + FramesToTicks(n + frameCount) - latencyTicks;

        double? ppm = null;
        long? correction = null;
        if (_slope is { } slope)
        {
            ppm = (1.0 / (1.0 + slope) - 1.0) * 1e6;
            correction = (long)Math.Round(slope * FramesToTicks(n));
        }

        _frameIndex = n + frameCount;
        _previousFrames = frameCount;

        return new AudioCaptureTimestamp
        {
            FrameIndex = n,
            FrameCount = frameCount,
            SampleRate = sampleRate,
            Timestamp = start,
            EndTimestamp = end,
            ArrivalTimestamp = arrival,
            LatencyTicks = latencyTicks,
            IsDiscontinuity = discontinuity,
            IsSettled = _settled && _anchor == _target,
            DriftPpm = ppm,
            DriftCorrectionTicks = correction
        };
    }

    private void Start(int frameCount, int sampleRate, long arrival)
    {
        _started = true;
        _rate = sampleRate;
        _frameIndex = 0;
        _anchor = _target = arrival - FramesToTicks(frameCount);
        _settleStart = arrival;
        _settled = false;
        _previousFrames = frameCount;
        _maxBufferTicks = FramesToTicks(frameCount);
        _floor = 0;
        _highRun = false;
        _blockCount = 0;
        _blockHead = 0;
        _slope = null;
    }

    /// <summary>Folds one buffer into the estimates; true when it starts a new segment after lost audio.</summary>
    private bool Observe(int frameCount, long arrival)
    {
        var endX = FramesToTicks(_frameIndex + frameCount);
        var implied = arrival - endX;
        _maxBufferTicks = Math.Max(_maxBufferTicks, FramesToTicks(frameCount));

        if (!_settled)
        {
            if (implied < _target) _target = implied;
            if (arrival - _settleStart >= _settleTicks)
            {
                _settled = true;
                StartBlock(endX);
            }
        }
        else
        {
            var residual = implied - _target;
            var threshold = Math.Max(_minGapTicks, 2 * _maxBufferTicks);

            if (residual - _floor > threshold)
            {
                if (!_highRun)
                {
                    _highRun = true;
                    _highRunStart = arrival;
                    _highRunMin = residual;
                    _highRunCount = 1;
                }
                else
                {
                    _highRunMin = Math.Min(_highRunMin, residual);
                    _highRunCount++;
                }

                if (arrival - _highRunStart >= _confirmTicks && _highRunCount >= _confirmBuffers)
                {
                    // Audio was lost: move the timeline forward by the gap. Residuals measured from the new
                    // anchor sit on the old floor again, so the completed drift blocks stay valid; only the
                    // block in progress, which straddles the gap, is dropped.
                    var jump = _highRunMin - _floor;
                    _target += jump;
                    _anchor += jump;
                    _highRun = false;
                    StartBlock(endX);
                    return true;
                }
            }
            else
            {
                _highRun = false;
            }

            AccumulateBlock(endX, residual);
        }

        // The applied anchor follows a lower target gradually - at most a tenth of the previous buffer per
        // buffer - so the reported timestamps keep increasing strictly while the clock settles.
        if (_anchor > _target)
        {
            var step = FramesToTicks(_previousFrames) / 10;
            _anchor -= Math.Min(step, _anchor - _target);
        }

        return false;
    }

    private void StartBlock(long x)
    {
        _blockEndX = x + _blockTicks;
        _blockMinY = long.MaxValue;
        _blockMinX = x;
    }

    private void AccumulateBlock(long x, long residual)
    {
        if (residual < _blockMinY)
        {
            _blockMinY = residual;
            _blockMinX = x;
        }

        if (x < _blockEndX) return;

        _blockX[_blockHead] = _blockMinX;
        _blockY[_blockHead] = _blockMinY;
        _blockHead = (_blockHead + 1) % _blockX.Length;
        if (_blockCount < _blockX.Length) _blockCount++;
        _floor = _blockMinY;
        if (_blockCount >= _minDriftBlocks) _slope = FitSlope();

        StartBlock(x);
    }

    private double? FitSlope()
    {
        double meanX = 0, meanY = 0;
        for (var i = 0; i < _blockCount; i++)
        {
            meanX += _blockX[i];
            meanY += _blockY[i];
        }
        meanX /= _blockCount;
        meanY /= _blockCount;

        double sxy = 0, sxx = 0;
        for (var i = 0; i < _blockCount; i++)
        {
            var dx = _blockX[i] - meanX;
            sxy += dx * (_blockY[i] - meanY);
            sxx += dx * dx;
        }

        return sxx > 0 ? sxy / sxx : _slope;
    }

    private long FramesToTicks(long frames) => (long)((Int128)frames * _frequency / _rate);

    private long ToTicks(TimeSpan span) => (long)((Int128)span.Ticks * _frequency / TimeSpan.TicksPerSecond);
}
