using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Engine.Utils;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for <see cref="CaptureClock"/>, driven by a simulated device whose true sampling times are known:
/// a sample clock that may run fast or slow, callbacks that arrive late by a random amount, lost audio and
/// stalls. The clock runs on a nanosecond timebase (the Stopwatch's on Linux) with shortened windows.
/// </summary>
public class CaptureClockTests
{
    private const long Frequency = 1_000_000_000;
    private const int Rate = 48_000;
    private const int Frames = 960; // 20 ms
    private const long Ms = 1_000_000;

    private static readonly CaptureClock.Settings Fast = new(
        SettleWindow: TimeSpan.FromMilliseconds(500),
        DriftBlock: TimeSpan.FromSeconds(1),
        MaxDriftBlocks: 60,
        MinDriftBlocks: 5,
        DiscontinuityConfirmation: TimeSpan.FromMilliseconds(300),
        DiscontinuityConfirmationBuffers: 4,
        MinDiscontinuity: TimeSpan.FromMilliseconds(20));

    /// <summary>A capture device with a known sample clock, feeding a <see cref="CaptureClock"/>.</summary>
    private sealed class SimulatedDevice
    {
        private readonly CaptureClock _clock;
        private readonly Random _random;
        private readonly double _ppm;
        private readonly double _jitterMs;

        public SimulatedDevice(double ppm = 0, double jitterMs = 0, int seed = 1)
        {
            _clock = new CaptureClock(Frequency, Fast);
            _random = new Random(seed);
            _ppm = ppm;
            _jitterMs = jitterMs;
        }

        public const long TrueAnchor = 5_000_000_000;

        /// <summary>Frames the hardware has produced (delivered or lost).</summary>
        public long ProducedFrames { get; private set; }

        public List<AudioCaptureTimestamp> Stamps { get; } = [];

        public CaptureClock Clock => _clock;

        /// <summary>When frame <paramref name="frame"/> was truly sampled.</summary>
        public long TrueTimeOf(long frame) =>
            TrueAnchor + (long)Math.Round(frame * (double)Frequency / (Rate * (1 + _ppm / 1e6)));

        public long NextArrival(long extraDelay = 0)
        {
            var jitter = (long)(_random.NextDouble() * _jitterMs * Ms);
            return TrueTimeOf(ProducedFrames + Frames) + jitter + extraDelay;
        }

        public AudioCaptureTimestamp Deliver(long extraDelay = 0, long latency = 0, long? arrival = null)
        {
            var at = arrival ?? NextArrival(extraDelay);
            var stamp = _clock.Next(Frames, Rate, at, latency);
            ProducedFrames += Frames;
            Stamps.Add(stamp);
            return stamp;
        }

        public void DeliverFor(TimeSpan duration)
        {
            var count = (int)(duration.TotalSeconds * Rate / Frames);
            for (var i = 0; i < count; i++) Deliver();
        }

        public void Lose(int frames) => ProducedFrames += frames;
    }

    private static long FramesToTicks(long frames) => frames * Frequency / Rate;

    private static void AssertStrictlyIncreasing(IReadOnlyList<AudioCaptureTimestamp> stamps)
    {
        for (var i = 1; i < stamps.Count; i++)
            stamps[i].Timestamp.Should().BeGreaterThan(stamps[i - 1].Timestamp);
    }

    [Fact]
    public void Next_stamps_an_ideal_device_exactly_from_the_frame_count()
    {
        //Arrange
        var device = new SimulatedDevice();

        //Act
        device.DeliverFor(TimeSpan.FromSeconds(3));

        //Assert
        var stamps = device.Stamps;
        stamps[0].IsDiscontinuity.Should().BeTrue();
        stamps.Skip(1).Any(s => s.IsDiscontinuity).Should().BeFalse();
        for (var i = 0; i < stamps.Count; i++)
        {
            stamps[i].FrameIndex.Should().Be((long)i * Frames);
            stamps[i].FrameCount.Should().Be(Frames);
            stamps[i].SampleRate.Should().Be(Rate);
            stamps[i].Timestamp.Should().Be(SimulatedDevice.TrueAnchor + FramesToTicks(stamps[i].FrameIndex));
            stamps[i].EndTimestamp.Should().Be(SimulatedDevice.TrueAnchor + FramesToTicks(stamps[i].FrameIndex + Frames));
        }
        stamps[^1].IsSettled.Should().BeTrue();
    }

    [Fact]
    public void Next_settles_on_the_least_delayed_arrivals_and_keeps_timestamps_increasing()
    {
        //Arrange - the first callback is 60 ms late, every one after it up to 5 ms late
        var device = new SimulatedDevice(jitterMs: 5, seed: 7);
        device.Deliver(extraDelay: 60 * Ms);

        //Act
        device.DeliverFor(TimeSpan.FromSeconds(4));

        //Assert
        AssertStrictlyIncreasing(device.Stamps);
        device.Stamps[0].IsSettled.Should().BeFalse();
        var last = device.Stamps[^1];
        last.IsSettled.Should().BeTrue();
        var error = last.Timestamp - device.TrueTimeOf(last.FrameIndex);
        error.Should().BeInRange(0, 1 * Ms);
    }

    [Fact]
    public void Next_never_stamps_a_buffer_before_the_previous_one_while_settling()
    {
        //Arrange - a very late first callback forces the anchor a long way back
        var device = new SimulatedDevice(jitterMs: 2, seed: 3);
        device.Deliver(extraDelay: 300 * Ms);

        //Act
        device.DeliverFor(TimeSpan.FromSeconds(6));

        //Assert
        AssertStrictlyIncreasing(device.Stamps);
        for (var i = 1; i < device.Stamps.Count; i++)
        {
            var step = device.Stamps[i].Timestamp - device.Stamps[i - 1].Timestamp;
            step.Should().BeGreaterThanOrEqualTo(FramesToTicks(Frames) * 9 / 10);
        }
        device.Stamps[^1].IsSettled.Should().BeTrue();
    }

    [Fact]
    public void Next_subtracts_the_capture_latency()
    {
        //Arrange
        var plain = new SimulatedDevice();
        var delayed = new SimulatedDevice();

        //Act
        var a = Enumerable.Range(0, 50).Select(_ => plain.Deliver()).ToArray();
        var b = Enumerable.Range(0, 50).Select(_ => delayed.Deliver(latency: 7 * Ms)).ToArray();

        //Assert
        for (var i = 0; i < a.Length; i++)
        {
            (a[i].Timestamp - b[i].Timestamp).Should().Be(7 * Ms);
            b[i].LatencyTicks.Should().Be(7 * Ms);
            b[i].ArrivalTimestamp.Should().Be(a[i].ArrivalTimestamp);
        }
    }

    [Theory]
    [InlineData(50.0)]
    [InlineData(-80.0)]
    [InlineData(0.0)]
    public void Next_measures_the_drift_of_the_device_clock(double ppm)
    {
        //Arrange
        var device = new SimulatedDevice(ppm: ppm, jitterMs: 3, seed: 11);

        //Act
        device.DeliverFor(TimeSpan.FromSeconds(40));

        //Assert
        AssertStrictlyIncreasing(device.Stamps);
        var last = device.Stamps[^1];
        last.DriftPpm.Should().NotBeNull();
        last.DriftPpm.Value.Should().BeApproximately(ppm, 3.0);

        var corrected = last.Timestamp + last.DriftCorrectionTicks.Value;
        var truth = device.TrueTimeOf(last.FrameIndex);
        (corrected - truth).Should().BeInRange(-1 * Ms, 1 * Ms);
    }

    [Fact]
    public void Next_reports_no_drift_until_enough_blocks_are_measured()
    {
        //Arrange
        var device = new SimulatedDevice(ppm: 50);

        //Act
        device.DeliverFor(TimeSpan.FromSeconds(3));

        //Assert
        device.Stamps.All(s => s.DriftPpm is null && s.DriftCorrectionTicks is null).Should().BeTrue();
    }

    [Fact]
    public void Next_moves_the_timeline_forward_once_when_audio_is_lost()
    {
        //Arrange
        var device = new SimulatedDevice(jitterMs: 3, seed: 5);
        device.DeliverFor(TimeSpan.FromSeconds(5));
        var beforeGap = device.Stamps.Count;

        //Act - 200 ms of audio never reaches the engine
        device.Lose(Rate / 5);
        device.DeliverFor(TimeSpan.FromSeconds(3));

        //Assert
        var after = device.Stamps.Skip(beforeGap).ToArray();
        var flagged = after.Where(s => s.IsDiscontinuity).ToArray();
        flagged.Length.Should().Be(1);
        AssertStrictlyIncreasing(device.Stamps);

        var last = device.Stamps[^1];
        var produced = last.FrameIndex + Rate / 5;
        (last.Timestamp - device.TrueTimeOf(produced)).Should().BeInRange(-1 * Ms, 4 * Ms);
    }

    [Fact]
    public void Next_does_not_treat_a_stall_that_catches_up_as_lost_audio()
    {
        //Arrange
        var device = new SimulatedDevice(jitterMs: 2, seed: 9);
        device.DeliverFor(TimeSpan.FromSeconds(5));
        var anchorBefore = device.Stamps[^1].Timestamp - FramesToTicks(device.Stamps[^1].FrameIndex);

        //Act - nothing arrives for 400 ms, then the queued buffers arrive back to back
        var stallEnd = device.NextArrival() + 400 * Ms;
        for (var i = 0; i < 25; i++)
        {
            var natural = device.NextArrival();
            device.Deliver(arrival: Math.Max(natural, stallEnd + i * 100_000));
        }
        device.DeliverFor(TimeSpan.FromSeconds(3));

        //Assert
        device.Stamps.Skip(1).Any(s => s.IsDiscontinuity).Should().BeFalse();
        var last = device.Stamps[^1];
        (last.Timestamp - FramesToTicks(last.FrameIndex)).Should().Be(anchorBefore);
    }

    [Fact]
    public void Reset_starts_a_new_timeline_at_frame_zero()
    {
        //Arrange
        var device = new SimulatedDevice();
        device.DeliverFor(TimeSpan.FromSeconds(1));

        //Act
        device.Clock.Reset();
        var stamp = device.Deliver();

        //Assert
        stamp.FrameIndex.Should().Be(0);
        stamp.IsDiscontinuity.Should().BeTrue();
        stamp.IsSettled.Should().BeFalse();
    }

    [Fact]
    public void Next_starts_a_new_timeline_when_the_sample_rate_changes()
    {
        //Arrange
        var clock = new CaptureClock(Frequency, Fast);
        clock.Next(Frames, Rate, 1_000 * Ms, 0);
        clock.Next(Frames, Rate, 1_020 * Ms, 0);

        //Act
        var stamp = clock.Next(441, 44_100, 1_040 * Ms, 0);

        //Assert
        stamp.FrameIndex.Should().Be(0);
        stamp.SampleRate.Should().Be(44_100);
        stamp.IsDiscontinuity.Should().BeTrue();
        stamp.Timestamp.Should().Be(1_030 * Ms);
    }

    [Fact]
    public void Next_without_a_sample_rate_reports_the_arrival_time()
    {
        //Arrange
        var clock = new CaptureClock(Frequency, Fast);

        //Act
        var stamp = clock.Next(100, 0, 50 * Ms, 2 * Ms);

        //Assert
        stamp.Timestamp.Should().Be(48 * Ms);
        stamp.IsDiscontinuity.Should().BeTrue();
    }

    [Fact]
    public void Next_counts_buffers_of_varying_size()
    {
        //Arrange
        var clock = new CaptureClock(Frequency, Fast);
        int[] sizes = [480, 1024, 7, 960];
        var arrival = 1_000 * Ms;
        var stamps = new List<AudioCaptureTimestamp>();

        //Act
        foreach (var size in sizes)
        {
            arrival += FramesToTicks(size);
            stamps.Add(clock.Next(size, Rate, arrival, 0));
        }

        //Assert
        stamps.Select(s => s.FrameIndex).Should().Equal(0L, 480L, 1504L, 1511L);
        stamps.Select(s => s.FrameCount).Should().Equal(480, 1024, 7, 960);
        AssertStrictlyIncreasing(stamps);
    }
}
