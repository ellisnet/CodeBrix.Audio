using System;
using CodeBrix.Audio.Spatial.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Internal;

public class ThreeBandFilterTests
{
    [Fact]
    public void equal_gains_scale_the_signal_because_the_bands_sum_to_the_input()
    {
        //Arrange
        var filter = new ThreeBandFilter();
        filter.Configure(500f, 4000f, 48000);
        var noise = SpatialSignals.Noise(2000, 4);

        //Act & Assert
        foreach (var x in noise)
        {
            filter.Process(x, 0.6f, 0.6f, 0.6f).Should().BeApproximately(0.6f * x, 1e-6f);
        }
    }

    [Theory]
    [InlineData(100.0, 1f, 0f, 0f, -0.5, 0.0)]
    [InlineData(10000.0, 1f, 0f, 0f, -40.0, -24.0)]
    [InlineData(10000.0, 0f, 0f, 1f, -3.5, 0.1)]
    [InlineData(1500.0, 0f, 1f, 0f, -6.0, -1.0)]
    public void each_band_keeps_its_own_frequencies(double frequency, float low, float mid, float high, double minDb, double maxDb)
    {
        //Arrange
        var filter = new ThreeBandFilter();
        filter.Configure(500f, 4000f, 48000);
        var tone = SpatialSignals.Sine(frequency, 24000);
        var output = new float[tone.Length];

        //Act
        for (int i = 0; i < tone.Length; i++)
        {
            output[i] = filter.Process(tone[i], low, mid, high);
        }
        double db = SpatialSignals.Db(SpatialSignals.Rms(output.AsSpan(4800)) / SpatialSignals.Rms(tone.AsSpan(4800)));

        //Assert
        db.Should().BeInRange(minDb, maxDb);
    }
}
