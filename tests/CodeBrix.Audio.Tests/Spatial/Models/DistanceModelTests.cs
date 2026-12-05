using System;
using CodeBrix.Audio.Spatial.Models;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Models;

public class DistanceModelTests
{
    [Theory]
    [InlineData(0.1f, 2f)]
    [InlineData(0.5f, 2f)]
    [InlineData(1f, 1f)]
    [InlineData(4f, 0.25f)]
    [InlineData(12f, 1f / 12f)]
    [InlineData(48f, 1f / 24f)]
    [InlineData(75f, 0.5f * (1f / 12f) * 0.4f)]
    [InlineData(80f, 0f)]
    [InlineData(200f, 0f)]
    public void KneeDistanceModel_default_follows_the_two_part_law_and_fades_out(float distance, float expected)
    {
        //Arrange
        var model = (KneeDistanceModel)DistanceModel.Default;
        float kneeExpected = distance == 75f ? 1f / 12f * MathF.Sqrt(12f / 75f) * 0.5f : expected;

        //Act
        float gain = model.GetGain(distance);

        //Assert
        gain.Should().BeApproximately(kneeExpected, 1e-6f);
    }

    [Fact]
    public void KneeDistanceModel_falls_3_dB_per_doubling_beyond_the_knee()
    {
        //Arrange
        var model = new KneeDistanceModel(kneeDistance: 10f, maximumDistance: 1000f, fadeDistance: 0f);

        //Act
        double drop = 20.0 * Math.Log10(model.GetGain(40f) / model.GetGain(20f));

        //Assert
        drop.Should().BeApproximately(-3.0103, 1e-3);
    }

    [Theory]
    [InlineData(0.5f, 1f)]
    [InlineData(2f, 1f)]
    [InlineData(4f, 0.5f)]
    [InlineData(10f, 0.2f)]
    [InlineData(100f, 2f / 20f)]
    public void InverseDistanceModel_follows_min_over_min_plus_rolloff_distance(float distance, float expected)
    {
        //Arrange
        var model = new InverseDistanceModel(minimumDistance: 2f, rolloff: 1f, maximumDistance: 20f);

        //Act
        float gain = model.GetGain(distance);

        //Assert
        gain.Should().BeApproximately(expected, 1e-6f);
    }

    [Fact]
    public void InverseDistanceModel_rolloff_scales_the_slope()
    {
        //Arrange
        var model = new InverseDistanceModel(1f, rolloff: 2f);

        //Act
        float gain = model.GetGain(3f);

        //Assert
        gain.Should().BeApproximately(1f / 5f, 1e-6f);
    }

    [Fact]
    public void FromFunction_calls_the_function()
    {
        //Arrange
        var model = DistanceModel.FromFunction(d => 1f / (1f + d * d));

        //Act
        float gain = model.GetGain(3f);

        //Assert
        gain.Should().BeApproximately(0.1f, 1e-7f);
        DistanceModel.None.GetGain(1000f).Should().Be(1f);
    }

    [Fact]
    public void KneeDistanceModel_rejects_a_maximum_before_the_knee()
    {
        //Act
        Action act = () => _ = new KneeDistanceModel(kneeDistance: 20f, maximumDistance: 10f);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
