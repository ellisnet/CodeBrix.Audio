using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Models;

public class DirectivityModelTests
{
    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(30f, 1f)]
    [InlineData(60f, 0.625f)]
    [InlineData(90f, 0.25f)]
    [InlineData(180f, 0.25f)]
    public void ConeDirectivity_is_full_inside_the_inner_cone_and_outer_gain_outside(float angleDegrees, float expected)
    {
        //Arrange (inner 60 = 30 each side, outer 180 = 90 each side)
        var cone = new ConeDirectivity(60f, 180f, 0.25f);

        //Act
        var gains = cone.GetGains(MathF.Cos(angleDegrees * MathF.PI / 180f));

        //Assert
        gains.Low.Should().BeApproximately(expected, 1e-5f);
        gains.High.Should().BeApproximately(expected, 1e-5f);
    }

    [Fact]
    public void ConeDirectivity_outer_dulling_takes_the_high_band_most()
    {
        //Arrange
        var cone = new ConeDirectivity(90f, 180f, 0.5f, outerDulling: 0.8f);

        //Act
        var behind = cone.GetGains(-1f);

        //Assert
        behind.Low.Should().BeApproximately(0.5f, 1e-6f);
        behind.Mid.Should().BeApproximately(0.5f * 0.6f, 1e-6f);
        behind.High.Should().BeApproximately(0.5f * 0.2f, 1e-6f);
    }

    [Theory]
    [InlineData(0f, 1f, 1f, 1f)]
    [InlineData(0.5f, 1f, 0.5f, 0f)]
    [InlineData(1f, 1f, 0f, 1f)]
    public void PolarDirectivity_weight_runs_from_omni_through_cardioid_to_dipole(float weight, float front, float side, float back)
    {
        //Arrange
        var pattern = new PolarDirectivity(weight);

        //Act & Assert
        pattern.GetGains(1f).Low.Should().BeApproximately(front, 1e-6f);
        pattern.GetGains(0f).Low.Should().BeApproximately(side, 1e-6f);
        pattern.GetGains(-1f).Low.Should().BeApproximately(back, 1e-6f);
    }

    [Fact]
    public void PolarDirectivity_power_sharpens_the_pattern()
    {
        //Arrange
        var pattern = new PolarDirectivity(0.5f, power: 2f);

        //Act
        var side = pattern.GetGains(0f);

        //Assert
        side.Mid.Should().BeApproximately(0.25f, 1e-6f);
    }

    [Fact]
    public void Omnidirectional_and_FromFunction_do_what_they_say()
    {
        //Arrange
        var custom = DirectivityModel.FromFunction(c => ThreeBandGains.Uniform(c > 0f ? 1f : 0.1f));

        //Act & Assert
        DirectivityModel.Omnidirectional.GetGains(-1f).Should().Be(ThreeBandGains.One);
        custom.GetGains(-0.5f).Should().Be(ThreeBandGains.Uniform(0.1f));
    }
}
