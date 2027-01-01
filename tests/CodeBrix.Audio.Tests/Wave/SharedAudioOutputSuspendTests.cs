using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CodeBrix.Audio.Engine.Abstracts;
using CodeBrix.Audio.Engine.Abstracts.Devices;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave;

/// <summary>
/// <see cref="SharedAudioOutput.Suspend"/> and <see cref="SharedAudioOutput.Resume"/>, against a backend that only
/// keeps account of what is asked of it. One opt-in test uses the computer's own sound device, muted.
/// </summary>
[Collection("SharedAudioOutput")]
public sealed class SharedAudioOutputSuspendTests : IDisposable
{
    private const string PlaybackEnvVar = "CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS";

    private readonly TestEngine engine = new TestEngine();

    public SharedAudioOutputSuspendTests()
    {
        SharedAudioOutput.Shutdown();
        SharedAudioOutput.UseEngineFactory(() => engine);
    }

    public void Dispose()
    {
        SharedAudioOutput.Shutdown();
        SharedAudioOutput.UseOutputObserver(null);
        SharedAudioOutput.UseEngineFactory(() => new MiniAudioEngine());
    }

    [Fact]
    public void suspend_stops_the_device_and_resume_starts_the_same_one_with_its_players()
    {
        //Arrange
        using var player = PlaySilence();
        var device = engine.Playbacks[0];
        var voices = device.MasterMixer.Components.Count;

        //Act
        SharedAudioOutput.Suspend();
        var wasRunning = device.IsRunning;
        var wasSuspended = SharedAudioOutput.IsSuspended;
        SharedAudioOutput.Resume();

        //Assert
        wasRunning.Should().BeFalse();
        wasSuspended.Should().BeTrue();
        device.IsRunning.Should().BeTrue();
        SharedAudioOutput.IsSuspended.Should().BeFalse();
        SharedAudioOutput.IsRunning.Should().BeTrue();
        engine.Playbacks.Count.Should().Be(1);
        voices.Should().Be(1);
        device.MasterMixer.Components.Count.Should().Be(1);
        player.PlaybackState.Should().Be(PlaybackState.Playing);
    }

    [Fact]
    public void a_sound_started_while_suspended_waits_for_resume()
    {
        //Arrange
        SharedAudioOutput.Suspend();

        //Act
        using var player = PlaySilence();
        var startedEarly = engine.Playbacks[0].IsRunning;
        SharedAudioOutput.Resume();

        //Assert
        startedEarly.Should().BeFalse();
        engine.Playbacks.Count.Should().Be(1);
        engine.Playbacks[0].IsRunning.Should().BeTrue();
        engine.Playbacks[0].MasterMixer.Components.Count.Should().Be(1);
    }

    [Fact]
    public void repeated_calls_do_nothing()
    {
        //Arrange
        using var player = PlaySilence();
        var device = engine.Playbacks[0];

        //Act
        SharedAudioOutput.Resume();
        SharedAudioOutput.Suspend();
        SharedAudioOutput.Suspend();
        SharedAudioOutput.Resume();
        SharedAudioOutput.Resume();

        //Assert
        device.Starts.Should().Be(2);
        device.Stops.Should().Be(1);
    }

    [Fact]
    public void without_an_output_nothing_is_opened()
    {
        //Act
        SharedAudioOutput.Suspend();
        SharedAudioOutput.Resume();

        //Assert
        engine.Playbacks.Should().BeEmpty();
        SharedAudioOutput.IsRunning.Should().BeFalse();
        SharedAudioOutput.IsSuspended.Should().BeFalse();
    }

    [Fact]
    public void shutdown_ends_the_suspension()
    {
        //Arrange
        PlaySilence().Dispose();
        SharedAudioOutput.Suspend();

        //Act
        SharedAudioOutput.Shutdown();
        SharedAudioOutput.UseEngineFactory(() => new TestEngine());
        var next = SharedAudioOutput.EnsureStarted(48000);

        //Assert
        SharedAudioOutput.IsSuspended.Should().BeFalse();
        next.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void a_device_that_is_gone_is_replaced_and_the_players_move()
    {
        //Arrange
        var observed = new List<AudioPlaybackDevice>();
        var detached = 0;
        SharedAudioOutput.UseOutputObserver((_, device) =>
        {
            observed.Add(device);
            return new Subscription(() => detached++);
        });
        using var player = PlaySilence();
        var gone = engine.Playbacks[0];
        gone.MasterMixer.Volume = 0.25f;
        SharedAudioOutput.Suspend();
        gone.IsGone = true;

        //Act
        SharedAudioOutput.Resume();

        //Assert
        engine.Playbacks.Count.Should().Be(2);
        var replacement = engine.Playbacks[1];
        replacement.IsRunning.Should().BeTrue();
        replacement.Format.SampleRate.Should().Be(gone.Format.SampleRate);
        replacement.MasterMixer.Components.Count.Should().Be(1);
        replacement.MasterMixer.Volume.Should().Be(0.25f);
        gone.IsDisposed.Should().BeTrue();
        detached.Should().Be(1);
        observed.Count.Should().Be(2);
        observed[1].Should().BeSameAs(replacement);

        //Act
        player.Stop();

        //Assert
        replacement.MasterMixer.Components.Should().BeEmpty();
    }

    [Fact]
    public void a_resume_that_fails_leaves_the_output_suspended_and_can_be_repeated()
    {
        //Arrange
        using var player = PlaySilence();
        SharedAudioOutput.Suspend();
        engine.Playbacks[0].IsGone = true;
        engine.OpenError = new IOException("no device");

        //Act
        var error = Assert.Throws<IOException>(SharedAudioOutput.Resume);
        var suspended = SharedAudioOutput.IsSuspended;
        engine.OpenError = null;
        SharedAudioOutput.Resume();

        //Assert
        error.Message.Should().Be("no device");
        suspended.Should().BeTrue();
        SharedAudioOutput.IsSuspended.Should().BeFalse();
        engine.Playbacks[1].IsRunning.Should().BeTrue();
        engine.Playbacks[1].MasterMixer.Components.Count.Should().Be(1);
    }

    [Fact]
    public void an_observer_cannot_suspend_or_resume()
    {
        //Arrange
        PlaySilence().Dispose();

        //Act
        SharedAudioOutput.TryObserveOutput((_, _) =>
        {
            //Assert
            Assert.Throws<InvalidOperationException>(SharedAudioOutput.Suspend);
            Assert.Throws<InvalidOperationException>(SharedAudioOutput.Resume);
        }).Should().BeTrue();
        SharedAudioOutput.IsSuspended.Should().BeFalse();
    }

    [Fact]
    public void the_sound_device_of_this_computer_reads_nothing_while_suspended()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(PlaybackEnvVar) == "1",
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device.");

        //Arrange
        SharedAudioOutput.UseEngineFactory(() => new MiniAudioEngine());
        var source = new CountingSilence();
        using var player = new WaveOutEvent();
        player.Init(source);
        player.Play();
        WaitForMore(source, 0).Should().BeTrue();

        //Act
        SharedAudioOutput.Suspend();
        var atSuspend = source.SamplesRead;
        Thread.Sleep(300);
        var later = source.SamplesRead;
        SharedAudioOutput.Resume();

        //Assert
        later.Should().Be(atSuspend);
        WaitForMore(source, later).Should().BeTrue();
    }

    private static WaveOutEvent PlaySilence()
    {
        var player = new WaveOutEvent();
        player.Init(new CountingSilence());
        player.Play();
        return player;
    }

    private static bool WaitForMore(CountingSilence source, long than)
        => SpinWait.SpinUntil(() => source.SamplesRead > than, TimeSpan.FromSeconds(5));

    private sealed class CountingSilence : ISampleProvider
    {
        private long samplesRead;

        public long SamplesRead => Interlocked.Read(ref samplesRead);

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public int Read(Span<float> buffer)
        {
            buffer.Clear();
            Interlocked.Add(ref samplesRead, buffer.Length);
            return buffer.Length;
        }
    }

    private sealed class Subscription(Action detach) : IDisposable
    {
        public void Dispose() => detach();
    }

    private sealed class Options : DeviceConfig;

    private sealed class TestEngine : AudioEngine
    {
        internal readonly List<Playback> Playbacks = new List<Playback>();
        internal Exception OpenError;

        protected override void CleanupBackend()
        {
            foreach (var device in Playbacks) device.Dispose();
        }

        public override void UpdateAudioDevicesInfo() { }

        public override AudioPlaybackDevice InitializePlaybackDevice(DeviceInfo? info, AudioFormat format, DeviceConfig config = null)
        {
            if (OpenError != null) throw OpenError;
            var device = new Playback(this, format);
            Playbacks.Add(device);
            return device;
        }

        public override AudioCaptureDevice InitializeCaptureDevice(DeviceInfo? info, AudioFormat format, DeviceConfig config = null) => throw new NotSupportedException();
        public override FullDuplexDevice InitializeFullDuplexDevice(DeviceInfo? output, DeviceInfo? input, AudioFormat format, DeviceConfig config = null) => throw new NotSupportedException();
        public override AudioCaptureDevice InitializeLoopbackDevice(AudioFormat format, DeviceConfig config = null) => throw new NotSupportedException();
        public override AudioPlaybackDevice SwitchDevice(AudioPlaybackDevice old, DeviceInfo info, DeviceConfig config = null) => throw new NotSupportedException();
        public override AudioCaptureDevice SwitchDevice(AudioCaptureDevice old, DeviceInfo info, DeviceConfig config = null) => throw new NotSupportedException();
        public override FullDuplexDevice SwitchDevice(FullDuplexDevice old, DeviceInfo? output, DeviceInfo? input, DeviceConfig config = null) => throw new NotSupportedException();
    }

    private sealed class Playback(AudioEngine engine, AudioFormat format) : AudioPlaybackDevice(engine, format, new Options())
    {
        internal bool IsGone;
        internal int Starts;
        internal int Stops;

        public override void Start()
        {
            if (IsGone) throw new InvalidOperationException("The device was disconnected.");
            Starts++;
            IsRunning = true;
        }

        public override void Stop()
        {
            if (!IsRunning) return;
            Stops++;
            IsRunning = false;
        }

        public override void Dispose()
        {
            Stop();
            IsDisposed = true;
        }
    }
}
