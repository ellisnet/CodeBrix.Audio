using System.IO;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using SilverAssertions.Collections;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using SilverAssertions.Specialized;
using Xunit;

namespace CodeBrix.Audio.Tests;

/// <summary>
/// Tests for <see cref="WaveFileWriter"/>.
/// </summary>
public class WaveFileWriterTests
{
    [Fact]
    public void WriteSamples_produces_a_readable_riff_wav_file()
    {
        //Arrange
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".wav");

        //Act
        TestAudio.WriteSineWaveFile(path, seconds: 0.1);

        //Assert
        File.Exists(path).Should().BeTrue();
        using (var fs = File.OpenRead(path))
        {
            var header = new byte[4];
            fs.ReadExactly(header);
            System.Text.Encoding.ASCII.GetString(header).Should().Be("RIFF");
        }
        File.Delete(path);
    }

    [Fact]
    public void WriteSamples_records_the_expected_number_of_sample_frames()
    {
        //Arrange
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".wav");
        float[] written = TestAudio.WriteSineWaveFile(path, seconds: 0.2);

        //Act
        using var reader = new WaveFileReader(path);
        long frames = reader.SampleCount;

        //Assert
        frames.Should().Be(written.Length);
        reader.Dispose();
        File.Delete(path);
    }

    [Fact]
    public void Writer_reports_the_format_it_was_constructed_with()
    {
        //Arrange
        using var ms = new MemoryStream();
        var format = new WaveFormat(22050, 16, 1);

        //Act
        using var writer = new WaveFileWriter(ms, format);

        //Assert
        writer.WaveFormat.SampleRate.Should().Be(22050);
        writer.WaveFormat.Channels.Should().Be(1);
    }

    [Theory]
    [InlineData(32, true)]
    [InlineData(32, false)]
    public void a_32_bit_extensible_file_keeps_its_samples(int bits, bool ieeeFloat)
    {
        //Arrange: six channels, as a 5.1 render is written (WAVE_FORMAT_EXTENSIBLE with a channel mask)
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".wav");
        var format = new WaveFormatExtensible(48000, bits, 6, 0x3F);
        var samples = new float[6 * 100];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (i % 13 - 6) / 8f;
        }
        if (!ieeeFloat)
        {
            // An integer sub-format: the same header with the PCM sub-format GUID.
            format = new WaveFormatExtensible(48000, bits, 6, 0x3F);
            typeof(WaveFormatExtensible).GetField("subFormat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(format, CodeBrix.Audio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_PCM);
        }

        //Act
        using (var writer = new WaveFileWriter(path, format))
        {
            writer.WriteSamples(samples, 0, samples.Length);
        }
        var read = new float[samples.Length];
        int count;
        using (var reader = new AudioFileReader(path))
        {
            count = ((ISampleProvider)reader).Read(read);
        }
        File.Delete(path);

        //Assert
        count.Should().Be(samples.Length);
        for (int i = 0; i < samples.Length; i++)
        {
            read[i].Should().BeApproximately(samples[i], ieeeFloat ? 0f : 1e-6f);
        }
    }
}
