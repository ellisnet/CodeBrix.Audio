using System;
using System.IO;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

/// <summary><see cref="ImpulseResponseFile"/>: an impulse response loaded from a WAV file, mono or stereo.</summary>
public class ImpulseResponseFileTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void a_wav_file_loads_as_a_response_with_its_channels_and_rate(int channels)
    {
        //Arrange
        var directory = Path.Combine(Path.GetTempPath(), "codebrix-ir-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ir.wav");
        var synthetic = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(0.5f, 0.4f, 0.2f), 44100, stereo: channels == 2);
        var interleaved = new float[synthetic.Length * channels];
        for (var c = 0; c < channels; c++)
        {
            var samples = synthetic.CopyChannel(c);
            for (var i = 0; i < samples.Length; i++)
            {
                interleaved[i * channels + c] = samples[i] * 0.2f;
            }
        }

        try
        {
            using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(44100, channels)))
            {
                writer.WriteSamples(interleaved, 0, interleaved.Length);
            }

            //Act
            var loaded = ImpulseResponseFile.Load(path);

            //Assert
            loaded.ChannelCount.Should().Be(channels);
            loaded.SampleRate.Should().Be(44100);
            loaded.Length.Should().Be(synthetic.Length);
            loaded.SourcePath.Should().Be(Path.GetFullPath(path));
            loaded.CopyChannel(channels - 1)[1000].Should().BeApproximately(synthetic.CopyChannel(channels - 1)[1000] * 0.2f, 1e-6f);
            AcousticLocation.FromImpulseResponse("from file " + Guid.NewGuid(), loaded).Kind.Should().Be(AcousticLocationKind.Convolution);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void a_missing_file_or_name_fails_clearly()
    {
        //Act + Assert
        FluentActions.Invoking(() => ImpulseResponseFile.Load(" ")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => ImpulseResponseFile.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".wav")))
            .Should().Throw<Exception>();
    }
}
