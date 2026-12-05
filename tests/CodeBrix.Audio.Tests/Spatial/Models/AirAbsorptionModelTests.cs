using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Models;

public class AirAbsorptionModelTests
{
    [Fact]
    public void CoefficientAirAbsorption_loses_its_coefficient_in_dB_per_metre_in_each_band()
    {
        //Arrange
        var model = new CoefficientAirAbsorption(0.01f, 0.05f, 0.2f);

        //Act
        var gains = model.GetGains(30f);

        //Assert
        (20.0 * Math.Log10(gains.Low)).Should().BeApproximately(-0.3, 1e-4);
        (20.0 * Math.Log10(gains.Mid)).Should().BeApproximately(-1.5, 1e-4);
        (20.0 * Math.Log10(gains.High)).Should().BeApproximately(-6.0, 1e-4);
    }

    [Fact]
    public void Default_dulls_the_high_band_most_and_is_transparent_at_zero_distance()
    {
        //Arrange
        var model = AirAbsorptionModel.Default;

        //Act
        var near = model.GetGains(0f);
        var far = model.GetGains(80f);

        //Assert
        near.Should().Be(ThreeBandGains.One);
        far.High.Should().BeLessThan(far.Mid);
        far.Mid.Should().BeLessThan(far.Low);
        (20.0 * Math.Log10(far.High)).Should().BeApproximately(-8.0, 1e-3);
    }

    [Fact]
    public void None_and_FromFunction_do_what_they_say()
    {
        //Arrange
        var custom = AirAbsorptionModel.FromFunction(d => new ThreeBandGains(1f, 0.5f, d > 10f ? 0f : 1f));

        //Act
        var none = AirAbsorptionModel.None.GetGains(1000f);
        var near = custom.GetGains(5f);
        var far = custom.GetGains(20f);

        //Assert
        none.Should().Be(ThreeBandGains.One);
        near.Should().Be(new ThreeBandGains(1f, 0.5f, 1f));
        far.High.Should().Be(0f);
    }
}
