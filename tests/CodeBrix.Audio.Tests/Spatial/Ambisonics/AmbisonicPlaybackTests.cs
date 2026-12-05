using System;
using System.IO;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Ambisonics;

/// <summary>
/// Playing a sound field from a FILE: a synthetic AmbiX fixture is written by the test (a noise source
/// encoded to the listener's left), read back through the library's readers, rotated and decoded.
/// </summary>
public sealed class AmbisonicPlaybackTests : IDisposable
{
    private const int Rate = SpatialSignals.Rate;
    private readonly string folder = Path.Combine(Path.GetTempPath(), "codebrix-ambix-" + Guid.NewGuid().ToString("N"));

    public AmbisonicPlaybackTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
    }

    // A field with one noise source in a direction (library frame), written as a WAV file.
    private string WriteFixture(int order, Vector3 direction, bool pcm16, int frames = Rate)
    {
        int k = AmbiX.ChannelCount(order);
        var c = new float[k];
        AmbiX.Encode(direction, order, c);
        var noise = SpatialSignals.Noise(frames, 21, 0.25f);
        var samples = new float[frames * k];
        for (int f = 0; f < frames; f++)
        {
            for (int ch = 0; ch < k; ch++)
            {
                samples[f * k + ch] = noise[f] * c[ch];
            }
        }
        string path = Path.Combine(folder, $"field-o{order}-{(pcm16 ? "pcm16" : "float")}-{Guid.NewGuid():N}.wav");
        var format = pcm16 ? new WaveFormat(Rate, 16, k) : WaveFormat.CreateIeeeFloatWaveFormat(Rate, k);
        using (var writer = new WaveFileWriter(path, format))
        {
            writer.WriteSamples(samples, 0, samples.Length);
        }
        return path;
    }

    private static float[] ReadAll(ISampleProvider provider, int frames)
    {
        int channels = provider.WaveFormat.Channels;
        var output = new float[frames * channels];
        int done = 0;
        while (done < frames)
        {
            int read = provider.Read(output.AsSpan(done * channels, Math.Min(4096, frames - done) * channels));
            if (read == 0)
            {
                break;
            }
            done += read / channels;
        }
        return output;
    }

    private static double IldDb(float[] stereo) =>
        SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(stereo, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(stereo, 1)));

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void a_file_with_a_source_on_the_left_is_heard_on_the_left(int order, bool pcm16)
    {
        //Arrange
        string path = WriteFixture(order, new Vector3(-1f, 0f, 0f), pcm16);

        //Act
        using var playback = AmbisonicPlayback.Open(path);
        var output = ReadAll(playback, Rate);

        //Assert
        playback.Order.Should().Be(order);
        playback.WaveFormat.Channels.Should().Be(2);
        IldDb(output).Should().BeGreaterThan(6.0);
    }

    [Fact]
    public void turning_the_head_towards_a_world_fixed_source_brings_it_to_the_front()
    {
        //Arrange: the source is on the world's left; the head turns 90 degrees to the left
        string path = WriteFixture(3, new Vector3(-1f, 0f, 0f), pcm16: false);
        using var turned = AmbisonicPlayback.Open(path);
        turned.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(MathF.PI / 2f, 0f, 0f);
        using var locked = AmbisonicPlayback.Open(path, new AmbisonicPlaybackOptions { Anchor = AmbisonicFieldAnchor.Head });
        locked.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(MathF.PI / 2f, 0f, 0f);

        //Act
        var front = ReadAll(turned, Rate);
        var still = ReadAll(locked, Rate);

        //Assert
        Math.Abs(IldDb(front)).Should().BeLessThan(1.0);
        IldDb(still).Should().BeGreaterThan(6.0);
    }

    [Fact]
    public void a_head_turning_while_it_plays_does_not_click()
    {
        //Arrange: a steady low tone on the left, the head turning round once in two seconds
        int k = 16;
        var tone = SpatialSignals.Sine(300.0, Rate * 2, amplitude: 0.3f);
        var c = new float[k];
        AmbiX.Encode(new Vector3(-1f, 0f, 0f), 3, c);
        var field = new float[tone.Length * k];
        for (int f = 0; f < tone.Length; f++)
        {
            for (int ch = 0; ch < k; ch++)
            {
                field[f * k + ch] = tone[f] * c[ch];
            }
        }
        var playback = new AmbisonicPlayback(new SpatialSignals.ArraySource(field, channels: k));
        var output = new float[Rate * 2 * 2];

        //Act
        for (int f = 0; f < Rate * 2; f += 480)
        {
            playback.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(f / (float)(Rate * 2) * 2f * MathF.PI, 0f, 0f);
            playback.Read(output.AsSpan(f * 2, 480 * 2));
        }

        //Assert: 5 ms RMS windows of each ear move by small steps only
        foreach (var ear in new[] { 0, 1 })
        {
            var signal = SpatialSignals.Channel(output, ear);
            double previous = SpatialSignals.Rms(signal.AsSpan(4800, 240));
            for (int start = 4800 + 240; start + 240 <= signal.Length - 4800; start += 240)
            {
                double rms = SpatialSignals.Rms(signal.AsSpan(start, 240));
                Math.Abs(rms - previous).Should().BeLessThan(0.02);
                previous = rms;
            }
        }
    }

    [Fact]
    public void a_field_decodes_to_speakers_on_the_sources_side()
    {
        //Arrange
        string path = WriteFixture(2, new Vector3(-1f, 0f, -0.3f), pcm16: false);

        //Act
        using var playback = AmbisonicPlayback.Open(path, new AmbisonicPlaybackOptions { Speakers = SpeakerLayout.Surround51 });
        var output = ReadAll(playback, Rate);

        //Assert
        playback.WaveFormat.Channels.Should().Be(6);
        double left = SpatialSignals.Rms(ChannelOf(output, 6, 0)) + SpatialSignals.Rms(ChannelOf(output, 6, 4));
        double right = SpatialSignals.Rms(ChannelOf(output, 6, 1)) + SpatialSignals.Rms(ChannelOf(output, 6, 5));
        SpatialSignals.Db(left / right).Should().BeGreaterThan(6.0);
        ChannelOf(output, 6, 3).Should().OnlyContain(v => v == 0f);
    }

    [Theory]
    [InlineData(1, 120.0)]
    [InlineData(3, 120.0)]
    [InlineData(1, 0.0)]
    [InlineData(2, 0.0)]
    [InlineData(3, 0.0)]
    public void a_decoded_source_is_about_as_loud_as_the_same_source_rendered_directly(int order, double frequency)
    {
        //Arrange: a low tone (frequency > 0) or broadband noise (0) ahead and a little to the right, decoded
        // binaurally and rendered directly. (A single HIGH tone would not do: the virtual speakers' arrivals
        // at an ear interfere with one another at one frequency; across a band they add as energy.)
        var tone = frequency > 0.0 ? SpatialSignals.Sine(frequency, Rate, amplitude: 0.3f) : SpatialSignals.Noise(Rate, 17, 0.3f);
        var direction = new Vector3(0.4f, 0f, -1f);
        var encoder = new AmbisonicEncoder(new SpatialSignals.ArraySource(tone), order) { Direction = direction };
        var playback = new AmbisonicPlayback(encoder);
        var renderer = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, 32));
        var left = new float[tone.Length];
        var right = new float[tone.Length];
        for (int f = 0; f < tone.Length; f += 32)
        {
            renderer.Process(tone.AsSpan(f, 32), new HrtfRenderParameters(direction, 2f), left.AsSpan(f, 32), right.AsSpan(f, 32));
        }

        //Act
        var decoded = ReadAll(playback, Rate);
        double decodedLevel = SpatialSignals.Rms(decoded.AsSpan(Rate / 2));
        double directLevel = Math.Sqrt((Math.Pow(SpatialSignals.Rms(left.AsSpan(Rate / 4)), 2) + Math.Pow(SpatialSignals.Rms(right.AsSpan(Rate / 4)), 2)) / 2.0);

        //Assert: dual-band - amplitude-matched in the bass, energy-matched in the treble. First order spreads
        // a source widely, so the ear away from it loses much of its head shadow and the pair comes out a
        // few dB louder than the sharp direct rendering; from second order on it is within 3 dB.
        double tolerance = order == 1 && frequency == 0.0 ? 5.0 : 3.0;
        SpatialSignals.Db(decodedLevel / directLevel).Should().BeInRange(-tolerance, tolerance);
    }

    [Fact]
    public void a_source_without_four_nine_or_sixteen_channels_is_refused()
    {
        //Act
        Action six = () => _ = new AmbisonicPlayback(new SpatialSignals.ArraySource(new float[60], channels: 6));

        //Assert
        six.Should().Throw<ArgumentException>().WithMessage("*4, 9 or 16 channels*6*");
    }

    [Fact]
    public void the_playback_ends_after_its_source_and_allocates_nothing_while_playing()
    {
        //Arrange
        var field = new float[Rate * 3 * 16];
        var playback = new AmbisonicPlayback(new SpatialSignals.ArraySource(field, channels: 16));
        var block = new float[2 * 512];
        playback.Read(block);
        Action reads = () =>
        {
            for (int i = 0; i < 20; i++)
            {
                playback.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(i * 0.1f, 0f, 0f);
                playback.Read(block);
            }
        };

        //Act
        long allocated = AllocationProbe.LowestBytes(reads);
        int total = 0;
        int read;
        while ((read = playback.Read(block)) > 0)
        {
            total += read;
        }

        //Assert
        allocated.Should().Be(0);
        total.Should().BeGreaterThan(0);
    }

    private static float[] ChannelOf(float[] interleaved, int channels, int channel)
    {
        var result = new float[interleaved.Length / channels];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = interleaved[i * channels + channel];
        }
        return result;
    }
}
