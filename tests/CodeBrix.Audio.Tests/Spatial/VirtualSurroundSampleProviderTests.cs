using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>Surround beds to headphones through virtual loudspeakers.</summary>
public class VirtualSurroundSampleProviderTests
{
    private const int Rate = SpatialSignals.Rate;

    // A bed with one signal in one channel and silence elsewhere.
    private static SpatialSignals.ArraySource Bed(SpeakerLayout layout, int channel, float[] signal)
    {
        int n = layout.ChannelCount;
        var samples = new float[signal.Length * n];
        for (int f = 0; f < signal.Length; f++)
        {
            samples[f * n + channel] = signal[f];
        }
        return new SpatialSignals.ArraySource(samples, channels: n);
    }

    private static float[] ReadAll(ISampleProvider provider, int frames, int block = 500)
    {
        var output = new float[frames * 2];
        int done = 0;
        while (done < frames)
        {
            int read = provider.Read(output.AsSpan(done * 2, Math.Min(block, frames - done) * 2));
            if (read == 0)
            {
                break;
            }
            done += read / 2;
        }
        return output;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void each_channel_alone_is_rendered_exactly_as_the_head_model_renders_its_direction(int channel)
    {
        //Arrange
        var layout = SpeakerLayout.Surround71;
        var signal = SpatialSignals.Noise(Rate / 2, (ulong)(channel + 1));
        var provider = new VirtualSurroundSampleProvider(Bed(layout, channel, signal));
        var reference = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, 32));
        var expectedLeft = new float[signal.Length];
        var expectedRight = new float[signal.Length];
        var parameters = new HrtfRenderParameters(layout.Speakers[channel].Direction, 2f);
        for (int f = 0; f < signal.Length; f += 32)
        {
            reference.Process(signal.AsSpan(f, 32), parameters, expectedLeft.AsSpan(f, 32), expectedRight.AsSpan(f, 32));
        }

        //Act
        var output = ReadAll(provider, signal.Length);

        //Assert: the same renderer, so the same signal - interaural level and time cues and all (the other,
        // silent virtual speakers add only the head model's tiny anti-denormal offsets)
        var left = SpatialSignals.Channel(output, 0);
        var right = SpatialSignals.Channel(output, 1);
        for (int i = 0; i < signal.Length; i++)
        {
            left[i].Should().BeApproximately(expectedLeft[i], 1e-6f);
            right[i].Should().BeApproximately(expectedRight[i], 1e-6f);
        }
        double ild = SpatialSignals.Db(SpatialSignals.Rms(expectedLeft) / SpatialSignals.Rms(expectedRight));
        float azimuth = layout.Speakers[channel].AzimuthDegrees;
        if (azimuth < -20f && azimuth > -160f)
        {
            ild.Should().BeGreaterThan(2.0);
        }
        else if (azimuth > 20f && azimuth < 160f)
        {
            ild.Should().BeLessThan(-2.0);
        }
    }

    [Fact]
    public void the_LFE_reaches_both_ears_at_its_level_lined_up_with_the_speakers()
    {
        //Arrange
        var layout = SpeakerLayout.Surround51;
        var signal = SpatialSignals.Sine(60.0, Rate / 2);
        var provider = new VirtualSurroundSampleProvider(Bed(layout, 3, signal), new VirtualSurroundOptions { LfeGain = 0.5f });
        int latency = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, 32)).LatencyFrames;

        //Act
        var output = ReadAll(provider, signal.Length);

        //Assert
        for (int f = latency; f < signal.Length; f++)
        {
            output[2 * f].Should().BeApproximately(signal[f - latency] * 0.5f, 1e-6f);
            output[2 * f + 1].Should().BeApproximately(signal[f - latency] * 0.5f, 1e-6f);
        }
    }

    [Fact]
    public void head_tracking_keeps_the_virtual_speakers_in_the_room()
    {
        //Arrange: only the centre speaker plays; the head turns 90 degrees to the left
        var layout = SpeakerLayout.Surround51;
        var signal = SpatialSignals.Noise(Rate / 2, 9);
        var tracked = new VirtualSurroundSampleProvider(Bed(layout, 2, signal))
        {
            ListenerOrientation = Quaternion.CreateFromYawPitchRoll(MathF.PI / 2f, 0f, 0f),
        };
        var fixedToHead = new VirtualSurroundSampleProvider(Bed(layout, 2, signal));

        //Act
        var turned = ReadAll(tracked, signal.Length);
        var ahead = ReadAll(fixedToHead, signal.Length);

        //Assert: the centre is now at the listener's right
        double turnedIld = SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(turned, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(turned, 1)));
        double aheadIld = SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(ahead, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(ahead, 1)));
        turnedIld.Should().BeLessThan(-6.0);
        Math.Abs(aheadIld).Should().BeLessThan(0.5);
    }

    [Fact]
    public void changing_the_model_while_playing_dips_briefly_without_a_click()
    {
        //Arrange: a low tone in the left speaker; switch to a model of much longer latency
        var layout = SpeakerLayout.Surround51;
        var signal = SpatialSignals.Sine(200.0, Rate);
        var provider = new VirtualSurroundSampleProvider(Bed(layout, 0, signal), new VirtualSurroundOptions { Hrtf = new DelayHeadModel(20) });
        var first = ReadAll(provider, Rate / 4);

        //Act
        provider.Hrtf = new DelayHeadModel(300);
        var rest = ReadAll(provider, Rate / 2);

        //Assert: no sample-to-sample step beyond what the tone itself makes
        var left = SpatialSignals.Channel(rest, 0);
        double largest = 0.0;
        for (int i = 1; i < left.Length; i++)
        {
            largest = Math.Max(largest, Math.Abs(left[i] - left[i - 1]));
        }
        largest.Should().BeLessThan(2.0 * Math.PI * 200.0 / Rate * 0.5 * 1.1);
        SpatialSignals.Rms(SpatialSignals.Channel(rest, 0).AsSpan(Rate / 4)).Should().BeGreaterThan(0.2);
        first.Should().Contain(v => v != 0f);
    }

    [Fact]
    public void a_layout_is_chosen_by_channel_count_and_validated()
    {
        //Act
        var quad = new VirtualSurroundSampleProvider(new SpatialSignals.ArraySource(new float[400], channels: 4));
        Action three = () => _ = new VirtualSurroundSampleProvider(new SpatialSignals.ArraySource(new float[300], channels: 3));
        Action mismatch = () => _ = new VirtualSurroundSampleProvider(new SpatialSignals.ArraySource(new float[600], channels: 6),
            new VirtualSurroundOptions { Layout = SpeakerLayout.Surround71 });

        //Assert
        quad.Layout.Should().BeSameAs(SpeakerLayout.Quad);
        quad.WaveFormat.Channels.Should().Be(2);
        three.Should().Throw<ArgumentException>();
        mismatch.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Read_allocates_nothing_while_playing()
    {
        //Arrange
        var provider = new VirtualSurroundSampleProvider(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate * 12, 3), channels: 12));
        var block = new float[2 * 512];
        provider.Read(block);
        Action reads = () =>
        {
            for (int i = 0; i < 20; i++)
            {
                provider.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(i * 0.05f, 0f, 0f);
                provider.Read(block);
            }
        };

        //Act
        long allocated = AllocationProbe.LowestBytes(reads);

        //Assert
        allocated.Should().Be(0);
        provider.Layout.Should().BeSameAs(SpeakerLayout.Surround714);
    }
}
