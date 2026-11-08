using System;
using System.Collections.Generic;
using System.Diagnostics;
using CodeBrix.Audio.Engine.Abstracts;
using CodeBrix.Audio.Engine.Abstracts.Devices;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Engine.Utils;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Tests for the capture timestamps <see cref="AudioCaptureDevice"/> adds to every buffer, through a backend
/// that hands buffers to the base class exactly as a real one does - which is also what the Android backend
/// in its own repository does.
/// </summary>
public class AudioCaptureDeviceTests
{
    private sealed class TestConfig : DeviceConfig;

    private sealed class TestCaptureDevice : AudioCaptureDevice
    {
        public TestCaptureDevice(AudioEngine engine, AudioFormat format) : base(engine, format, new TestConfig())
        {
            Capability = Capability.Record;
        }

        public override void Start() => IsRunning = true;

        public override void Stop() => IsRunning = false;

        public override void Dispose() => IsDisposed = true;

        public void Deliver(float[] samples, long arrival) => InvokeOnAudioProcessed(samples, arrival);

        public void DeliverNow(float[] samples) => InvokeOnAudioProcessed(samples);

        public void SetLatency(TimeSpan latency) => CaptureLatency = latency;

        public void RestartClock() => ResetCaptureClock();
    }

    private static readonly AudioFormat Stereo48k = new() { Format = SampleFormat.F32, Channels = 2, SampleRate = 48000 };

    private static long Ticks(double seconds) => (long)(seconds * Stopwatch.Frequency);

    [Fact]
    public void OnAudioProcessed_still_receives_every_buffer_unchanged()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        var seen = new List<(int Length, float First, Capability Capability)>();
        device.OnAudioProcessed += (samples, capability) => seen.Add((samples.Length, samples[0], capability));

        //Act
        device.Deliver([0.25f, 0.5f, 0.75f, 1f], Ticks(10));

        //Assert
        seen.Should().Equal((4, 0.25f, Capability.Record));
    }

    [Fact]
    public void OnAudioCaptured_follows_OnAudioProcessed_with_the_timestamp_LastCaptureTimestamp_shows()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        var order = new List<string>();
        AudioCaptureTimestamp duringProcessed = default;
        AudioCaptureTimestamp captured = default;
        device.OnAudioProcessed += (_, _) => { order.Add("processed"); duringProcessed = device.LastCaptureTimestamp; };
        device.OnAudioCaptured += (samples, _, timestamp) => { order.Add("captured"); captured = timestamp; };

        //Act - 480 stereo frames (960 samples), 10 ms
        device.Deliver(new float[960], Ticks(10));

        //Assert
        order.Should().Equal("processed", "captured");
        captured.Should().Be(duringProcessed);
        captured.FrameIndex.Should().Be(0);
        captured.FrameCount.Should().Be(480);
        captured.SampleRate.Should().Be(48000);
        captured.IsDiscontinuity.Should().BeTrue();
        captured.Timestamp.Should().Be(Ticks(10) - Ticks(0.010));
    }

    [Fact]
    public void Frame_index_counts_frames_not_samples()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);

        //Act
        device.Deliver(new float[960], Ticks(10));
        device.Deliver(new float[960], Ticks(10.010));
        var third = device.LastCaptureTimestamp;
        device.Deliver(new float[960], Ticks(10.020));

        //Assert
        third.FrameIndex.Should().Be(480);
        device.LastCaptureTimestamp.FrameIndex.Should().Be(960);
        device.LastCaptureTimestamp.IsDiscontinuity.Should().BeFalse();
    }

    [Fact]
    public void CaptureLatency_is_subtracted_from_the_timestamp()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        device.SetLatency(TimeSpan.FromMilliseconds(12));

        //Act
        device.Deliver(new float[960], Ticks(10));

        //Assert
        device.CaptureLatency.Should().Be(TimeSpan.FromMilliseconds(12));
        device.LastCaptureTimestamp.LatencyTicks.Should().BeCloseTo(Ticks(0.012), 1);
        device.LastCaptureTimestamp.Timestamp.Should().BeCloseTo(Ticks(10) - Ticks(0.010) - Ticks(0.012), 1);
    }

    [Fact]
    public void Stopping_the_device_starts_a_new_timeline()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        device.Start();
        device.Deliver(new float[960], Ticks(10));
        device.Deliver(new float[960], Ticks(10.010));

        //Act
        device.Stop();
        device.Start();
        device.Deliver(new float[960], Ticks(20));

        //Assert
        device.LastCaptureTimestamp.FrameIndex.Should().Be(0);
        device.LastCaptureTimestamp.IsDiscontinuity.Should().BeTrue();
        device.LastCaptureTimestamp.Timestamp.Should().Be(Ticks(20) - Ticks(0.010));
    }

    [Fact]
    public void ResetCaptureClock_starts_a_new_timeline_without_stopping()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        device.Deliver(new float[960], Ticks(10));

        //Act
        device.RestartClock();
        device.Deliver(new float[960], Ticks(10.010));

        //Assert
        device.LastCaptureTimestamp.FrameIndex.Should().Be(0);
        device.LastCaptureTimestamp.IsDiscontinuity.Should().BeTrue();
    }

    [Fact]
    public void The_parameterless_overload_stamps_with_the_current_time()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var device = new TestCaptureDevice(engine, Stereo48k);
        var before = Stopwatch.GetTimestamp();

        //Act
        device.DeliverNow(new float[960]);
        var after = Stopwatch.GetTimestamp();

        //Assert
        device.LastCaptureTimestamp.ArrivalTimestamp.Should().BeInRange(before, after);
    }

    [Fact]
    public void Switching_devices_carries_both_kinds_of_subscriber_across()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var oldDevice = new TestCaptureDevice(engine, Stereo48k);
        var newDevice = new TestCaptureDevice(engine, Stereo48k);
        var calls = new List<string>();
        oldDevice.OnAudioProcessed += (_, _) => calls.Add("processed");
        oldDevice.OnAudioCaptured += (_, _, _) => calls.Add("captured");

        //Act
        DeviceSwitcher.RestoreCaptureState(newDevice, DeviceSwitcher.PreserveCaptureState(oldDevice));
        newDevice.Deliver(new float[960], Ticks(10));

        //Assert
        calls.Should().Equal("processed", "captured");
    }
}
