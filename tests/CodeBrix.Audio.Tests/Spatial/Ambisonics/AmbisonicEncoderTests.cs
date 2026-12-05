using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Ambisonics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Ambisonics;

public class AmbisonicEncoderTests
{
    private const int Rate = SpatialSignals.Rate;

    private static float[] ReadAll(AmbisonicEncoder encoder, int frames, int block)
    {
        int k = encoder.WaveFormat.Channels;
        var output = new float[frames * k];
        int done = 0;
        while (done < frames)
        {
            int count = Math.Min(block, frames - done);
            int read = encoder.Read(output.AsSpan(done * k, count * k));
            if (read == 0)
            {
                break;
            }
            done += read / k;
        }
        return output;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void a_still_source_is_the_signal_times_its_coefficients(int order)
    {
        //Arrange
        var signal = SpatialSignals.Noise(4800, 3);
        var direction = new Vector3(0.4f, 0.3f, -1f);
        var encoder = new AmbisonicEncoder(new SpatialSignals.ArraySource(signal), order) { Direction = direction };
        int k = AmbiX.ChannelCount(order);
        var c = new float[k];
        AmbiX.Encode(direction, order, c);

        //Act
        var output = ReadAll(encoder, 4800, 333);

        //Assert
        encoder.WaveFormat.Channels.Should().Be(k);
        for (int f = 0; f < 4800; f++)
        {
            for (int ch = 0; ch < k; ch++)
            {
                output[f * k + ch].Should().Be(signal[f] * c[ch]);
            }
        }
    }

    [Fact]
    public void a_moving_source_glides_and_does_not_depend_on_how_it_is_read()
    {
        //Arrange
        AmbisonicEncoder Make() => new AmbisonicEncoder(new SpatialSignals.ArraySource(SpatialSignals.Sine(500.0, Rate)), 3);
        float[] Run(int block)
        {
            var encoder = Make();
            var output = new float[Rate * 16];
            for (int f = 0; f < Rate; f += 960)
            {
                encoder.Direction = new Vector3(MathF.Sin(f * 0.0003f), 0f, -MathF.Cos(f * 0.0003f));
                int done = 0;
                while (done < 960)
                {
                    int count = Math.Min(block, 960 - done);
                    encoder.Read(output.AsSpan((f + done) * 16, count * 16));
                    done += count;
                }
            }
            return output;
        }

        //Act
        var a = Run(960);
        var b = Run(96);

        //Assert
        b.Should().Equal(a);
        double largest = 0.0;
        for (int f = 1; f < Rate; f++)
        {
            largest = Math.Max(largest, Math.Abs(a[f * 16 + 1] - a[(f - 1) * 16 + 1]));
        }
        largest.Should().BeLessThan(0.05); // a 500 Hz tone at 0.5 moves at most 0.033 per sample
    }

    [Fact]
    public void the_encoder_ends_when_its_source_ends()
    {
        //Arrange
        var encoder = new AmbisonicEncoder(new SpatialSignals.ArraySource(new float[100]), 1);
        var buffer = new float[4 * 1000];

        //Act
        int first = encoder.Read(buffer);
        int second = encoder.Read(buffer);

        //Assert
        first.Should().Be(400);
        second.Should().Be(0);
    }
}
