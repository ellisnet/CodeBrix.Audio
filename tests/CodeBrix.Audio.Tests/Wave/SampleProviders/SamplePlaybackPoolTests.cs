using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

public class SamplePlaybackPoolTests
{
    [Fact]
    public void Play_shares_one_buffer_among_many_plays_without_copying()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(4000, 1), 44100);
        var pool = new SamplePlaybackPool(44100, 1);

        //Act
        var handles = Enumerable.Range(0, 24)
            .Select(i => pool.Play(buffer, new SamplePlaybackOptions { Rate = 0.5 + i * 0.05, Gain = 0.1f + i * 0.01f }))
            .ToArray();
        var voices = ReadVoices(pool);

        //Assert
        handles.Should().OnlyContain(handle => handle.IsValid && handle.IsPlaying);
        pool.ActiveCount.Should().Be(24);
        voices.Should().HaveCount(24);
        voices.Should().OnlyContain(voice => ReferenceEquals(voice.Buffer, buffer));
        voices.Should().OnlyContain(voice => ReferenceEquals(ReadData(voice), buffer.Data));
    }

    [Fact]
    public void Read_mixes_each_play_at_its_own_rate_and_gain()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(300.0, 44100, 8000), 44100);
        var settings = Enumerable.Range(0, 6)
            .Select(i => new SamplePlaybackOptions { Rate = PitchRatio.FromSemitones(i * 2 - 5), Gain = 0.15f + 0.05f * i })
            .ToArray();
        var pool = new SamplePlaybackPool(48000, 1);
        foreach (var options in settings)
        {
            pool.Play(buffer, options);
        }

        //Act
        var mixed = SamplePlaybackSignals.ReadExactly(pool, 20000, 256);

        //Assert
        var expected = new float[20000];
        foreach (var options in settings)
        {
            var alone = SamplePlaybackSignals.ReadAll(new SamplePlayback(buffer, 48000, options), 256);
            for (int i = 0; i < alone.Length; i++)
            {
                expected[i] += alone[i];
            }
        }
        mixed.Should().Equal(expected);
    }

    [Fact]
    public void Read_puts_a_mono_play_on_every_channel_and_averages_a_stereo_play_into_mono()
    {
        //Arrange
        var mono = SampleBuffer.FromSamples(new[] { 0.25f, 0.5f }, 48000);
        var stereo = SampleBuffer.FromSamples(new[] { 0.2f, 0.4f, 0.6f, 0.8f }, 48000, 2);
        var stereoPool = new SamplePlaybackPool(48000, 2);
        var monoPool = new SamplePlaybackPool(48000, 1);
        stereoPool.Play(mono);
        monoPool.Play(stereo);

        //Act
        var stereoOut = SamplePlaybackSignals.ReadExactly(stereoPool, 4, 4);
        var monoOut = SamplePlaybackSignals.ReadExactly(monoPool, 2, 2);

        //Assert
        stereoOut.Should().Equal(0.25f, 0.25f, 0.5f, 0.5f);
        monoOut[0].Should().BeApproximately(0.3f, 1e-6f);
        monoOut[1].Should().BeApproximately(0.7f, 1e-6f);
    }

    [Fact]
    public void Read_never_ends_and_is_silent_when_nothing_plays()
    {
        //Arrange
        var pool = new SamplePlaybackPool(48000, 2);
        var block = Enumerable.Repeat(1f, 1000).ToArray();

        //Act
        int read = pool.Read(block);

        //Assert
        read.Should().Be(1000);
        block.Should().OnlyContain(value => value == 0f);
        pool.FramesRendered.Should().Be(500);
    }

    [Fact]
    public void Read_recycles_finished_voices()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[100], 48000);
        var pool = new SamplePlaybackPool(48000, 2);
        var block = new float[512];

        //Act
        for (int round = 0; round < 200; round++)
        {
            pool.Play(buffer);
            pool.Play(buffer);
            pool.Play(buffer);
            pool.Read(block);
        }

        //Assert
        pool.ActiveCount.Should().Be(0);
        pool.Capacity.Should().Be(16);
        pool.DroppedPlayCount.Should().Be(0);
    }

    [Fact]
    public void Play_grows_the_pool_up_to_its_limit_then_drops()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[48000], 48000);
        var pool = new SamplePlaybackPool(48000, 2, maxVoices: 20);

        //Act
        var handles = Enumerable.Range(0, 22).Select(_ => pool.Play(buffer)).ToArray();

        //Assert
        handles.Take(20).Should().OnlyContain(handle => handle.IsValid);
        handles.Skip(20).Should().OnlyContain(handle => !handle.IsValid && !handle.IsPlaying);
        pool.Capacity.Should().Be(20);
        pool.ActiveCount.Should().Be(20);
        pool.DroppedPlayCount.Should().Be(2);
    }

    [Fact]
    public void a_handle_cannot_reach_a_later_play_on_the_same_voice()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(Enumerable.Repeat(0.5f, 100).ToArray(), 48000);
        var pool = new SamplePlaybackPool(48000, 1, maxVoices: 1);
        var old = pool.Play(buffer);
        pool.Read(new float[200]);
        var current = pool.Play(buffer, new SamplePlaybackOptions { Loop = true });

        //Act
        bool stopped = old.Stop(0.0);
        bool changed = old.SetGain(0f);
        var output = SamplePlaybackSignals.ReadExactly(pool, 200, 200);

        //Assert
        stopped.Should().BeFalse();
        changed.Should().BeFalse();
        old.IsPlaying.Should().BeFalse();
        current.IsPlaying.Should().BeTrue();
        output.Should().OnlyContain(value => value == 0.5f);
    }

    [Fact]
    public void handle_Stop_fades_its_play_out_and_frees_the_voice()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(Enumerable.Repeat(0.5f, 100).ToArray(), 48000);
        var pool = new SamplePlaybackPool(48000, 1);
        var handle = pool.Play(buffer, new SamplePlaybackOptions { Loop = true });
        pool.Read(new float[480]);

        //Act
        bool stopped = handle.Stop(0.005);
        var tail = SamplePlaybackSignals.ReadExactly(pool, 480, 480);

        //Assert
        stopped.Should().BeTrue();
        tail[0].Should().Be(0.5f);
        tail[120].Should().BeApproximately(0.25f, 0.01f);
        tail.Skip(240).Should().OnlyContain(value => value == 0f);
        handle.IsPlaying.Should().BeFalse();
        pool.ActiveCount.Should().Be(0);
    }

    [Fact]
    public void StopAll_stops_every_play()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[100], 48000);
        var pool = new SamplePlaybackPool(48000, 2);
        for (int i = 0; i < 10; i++)
        {
            pool.Play(buffer, new SamplePlaybackOptions { Loop = true });
        }

        //Act
        pool.StopAll(0.001);
        pool.Read(new float[2000]);

        //Assert
        pool.ActiveCount.Should().Be(0);
    }

    [Theory]
    [InlineData(SampleInterpolation.CatmullRom)]
    [InlineData(SampleInterpolation.WindowedSinc)]
    public void Read_output_does_not_depend_on_the_block_size(SampleInterpolation interpolation)
    {
        //Arrange
        var noise = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(2 * 6000, 8), 44100, 2);
        var tone = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(220.0, 32000, 3200), 32000);
        float[] Render(int blockSamples)
        {
            var pool = new SamplePlaybackPool(48000, 2);
            var options = new SamplePlaybackOptions
            {
                Interpolation = interpolation,
                FadeInSeconds = 0.004,
                Variation = new PlaybackVariation(3) { MinPitchCents = -300, MaxPitchCents = 300, MinGainDb = -6, MaxStartOffsetSeconds = 0.01 },
            };
            for (int i = 0; i < 12; i++)
            {
                options.DelaySeconds = i * 0.0377;
                pool.Play(noise, options);
            }
            var loopOptions = new SamplePlaybackOptions
            {
                Interpolation = interpolation, Rate = 1.37, Loop = true, LoopStartFrame = 400, LoopEndFrame = 2800, DelaySeconds = 0.05,
            };
            pool.Play(tone, loopOptions);
            return SamplePlaybackSignals.ReadExactly(pool, 2 * 48000, blockSamples);
        }

        //Act
        var reference = Render(2 * 64);
        var odd = Render(2 * 441);
        var large = Render(2 * 4096);

        //Assert
        odd.Should().Equal(reference);
        large.Should().Equal(reference);
        reference.Should().Contain(value => value != 0f);
    }

    [Theory]
    [InlineData(SampleInterpolation.CatmullRom)]
    [InlineData(SampleInterpolation.WindowedSinc)]
    public void Read_allocates_nothing_in_steady_state(SampleInterpolation interpolation)
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(48000, 2), 48000);
        var pool = new SamplePlaybackPool(48000, 2);
        for (int i = 0; i < 32; i++)
        {
            pool.Play(buffer, new SamplePlaybackOptions { Rate = 0.8 + i * 0.01, Loop = true, Interpolation = interpolation });
        }
        var block = new float[1024];
        for (int i = 0; i < 8; i++)
        {
            pool.Read(block);
        }
        Action fiftyReads = () =>
        {
            for (int i = 0; i < 50; i++)
            {
                pool.Read(block);
            }
        };

        //Act
        // The lowest of several measurements: a collection started by another test's thread while
        // this one measures overstates a single measurement (see AllocationProbe), which made this
        // test fail now and then in full parallel runs. Reads that really allocated would allocate
        // in every attempt.
        long allocated = AllocationProbe.LowestBytes(fiftyReads);

        //Assert
        allocated.Should().Be(0);
        pool.ActiveCount.Should().Be(32);
    }

    [Fact]
    public async Task Play_from_another_thread_while_reading_is_safe()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(300, 6), 48000);
        var pool = new SamplePlaybackPool(48000, 2, maxVoices: 64);
        var token = TestContext.Current.CancellationToken;
        using var done = new ManualResetEventSlim(false);
        var block = new float[256];

        //Act
        var control = Task.Run(() =>
        {
            var options = new SamplePlaybackOptions();
            for (int i = 0; i < 5000; i++)
            {
                options.Rate = 0.5 + (i % 7) * 0.25;
                var handle = pool.Play(buffer, options);
                if (i % 3 == 0)
                {
                    handle.Stop(0.001);
                }
                if (i % 5 == 0)
                {
                    handle.SetGain(0.5f);
                }
            }
            done.Set();
        }, token);
        while (!done.IsSet)
        {
            pool.Read(block);
        }
        await control.WaitAsync(token);
        for (int i = 0; i < 50; i++)
        {
            pool.Read(block);
        }

        //Assert
        control.IsCompletedSuccessfully.Should().BeTrue();
        pool.ActiveCount.Should().Be(0);
        pool.Capacity.Should().BeLessThanOrEqualTo(64);
        block.Should().OnlyContain(value => value == 0f);
    }

    private static SamplePlayback[] ReadVoices(SamplePlaybackPool pool)
    {
        var field = typeof(SamplePlaybackPool).GetField("voices", BindingFlags.NonPublic | BindingFlags.Instance);
        var voices = (SamplePlayback[])field.GetValue(pool);
        return voices.Where(voice => voice.PoolState == 1).ToArray();
    }

    private static float[] ReadData(SamplePlayback voice)
    {
        var field = typeof(SamplePlayback).GetField("data", BindingFlags.NonPublic | BindingFlags.Instance);
        return (float[])field.GetValue(voice);
    }
}
