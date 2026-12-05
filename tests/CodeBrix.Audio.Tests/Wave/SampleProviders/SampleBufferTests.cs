using System;
using System.IO;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

public class SampleBufferTests
{
    [Fact]
    public void FromSamples_copies_so_the_buffer_never_changes()
    {
        //Arrange
        var source = new float[] { 0.1f, 0.2f, 0.3f, 0.4f };

        //Act
        var buffer = SampleBuffer.FromSamples(source, 22050, 2);
        source[0] = 9f;

        //Assert
        buffer.Samples.ToArray().Should().Equal(0.1f, 0.2f, 0.3f, 0.4f);
        buffer.SampleRate.Should().Be(22050);
        buffer.Channels.Should().Be(2);
        buffer.FrameCount.Should().Be(2);
        buffer.WaveFormat.Encoding.Should().Be(WaveFormatEncoding.IeeeFloat);
        buffer.WaveFormat.SampleRate.Should().Be(22050);
        buffer.WaveFormat.Channels.Should().Be(2);
    }

    [Fact]
    public void FromSamples_takes_rate_and_channels_from_a_format()
    {
        //Act
        var buffer = SampleBuffer.FromSamples(new float[300], new WaveFormat(48000, 16, 3));

        //Assert
        buffer.SampleRate.Should().Be(48000);
        buffer.Channels.Should().Be(3);
        buffer.FrameCount.Should().Be(100);
        buffer.Duration.Should().Be(TimeSpan.FromSeconds(100.0 / 48000));
    }

    [Fact]
    public void FromSamples_rejects_a_partial_frame()
    {
        //Act
        Action act = () => SampleBuffer.FromSamples(new float[5], 44100, 2);

        //Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FromSamples_rejects_an_empty_recording()
    {
        //Act
        Action act = () => SampleBuffer.FromSamples(ReadOnlySpan<float>.Empty, 44100, 1);

        //Assert
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(44100, 0)]
    public void FromSamples_rejects_a_rate_or_channel_count_that_is_not_positive(int sampleRate, int channels)
    {
        //Act
        Action act = () => SampleBuffer.FromSamples(new float[4], sampleRate, channels);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void FromFile_loads_a_wav_exactly_as_its_reader_decodes_it()
    {
        //Arrange
        var path = TestAssets.Path("flac-tone-stereo-16bit-44100-midside.wav");
        float[] expected;
        using (var reader = new WaveFileReader(path))
        {
            expected = SamplePlaybackSignals.ReadAll(reader.ToSampleProvider(), 4096);
        }

        //Act
        var buffer = SampleBuffer.FromFile(path);

        //Assert
        buffer.SampleRate.Should().Be(44100);
        buffer.Channels.Should().Be(2);
        buffer.Samples.ToArray().Should().Equal(expected);
    }

    [Fact]
    public void FromFile_loads_a_flac_identical_to_the_wav_it_was_encoded_from()
    {
        //Arrange
        var wav = SampleBuffer.FromFile(TestAssets.Path("flac-tone-mono-16bit-22050.wav"));

        //Act
        var flac = SampleBuffer.FromFile(TestAssets.Path("flac-tone-mono-16bit-22050.flac"));

        //Assert
        flac.SampleRate.Should().Be(22050);
        flac.Channels.Should().Be(1);
        flac.Samples.ToArray().Should().Equal(wav.Samples.ToArray());
    }

    [Fact]
    public void FromStream_chooses_the_reader_by_extension_and_leaves_the_stream_open()
    {
        //Arrange
        var bytes = File.ReadAllBytes(TestAssets.Path(TestAssets.VorbisToneMono));
        using var stream = new MemoryStream(bytes);

        //Act
        var buffer = SampleBuffer.FromStream(stream, ".ogg");

        //Assert
        buffer.SampleRate.Should().Be(22050);
        buffer.Channels.Should().Be(1);
        buffer.Duration.TotalSeconds.Should().BeApproximately(0.25, 0.02);
        stream.CanRead.Should().BeTrue();
    }

    [Fact]
    public void FromFile_rejects_an_unregistered_extension()
    {
        //Act
        Action act = () => SampleBuffer.FromFile("sound.unknown-format");

        //Assert
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void FromSampleProvider_reads_a_provider_to_its_end()
    {
        //Arrange
        var source = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(1000, 3), 32000, 2);
        var provider = new SamplePlayback(source, 32000);

        //Act
        var copy = SampleBuffer.FromSampleProvider(provider);

        //Assert
        copy.SampleRate.Should().Be(32000);
        copy.Channels.Should().Be(2);
        copy.Samples.ToArray().Should().Equal(source.Samples.ToArray());
    }
}
