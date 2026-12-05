using System;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

public class PitchRatioTests
{
    [Theory]
    [InlineData(12.0, 0.0, 2.0)]
    [InlineData(-12.0, 0.0, 0.5)]
    [InlineData(24.0, 0.0, 4.0)]
    [InlineData(0.0, 1200.0, 2.0)]
    [InlineData(11.0, 100.0, 2.0)]
    [InlineData(7.0, 0.0, 1.4983070768766815)]
    [InlineData(1.0, 0.0, 1.0594630943592953)]
    [InlineData(0.0, 50.0, 1.029302236643492)]
    [InlineData(-2.0, 15.0, 0.8986513043444838)]
    public void FromSemitones_follows_equal_temperament(double semitones, double cents, double expected)
        => PitchRatio.FromSemitones(semitones, cents).Should().BeApproximately(expected, 1e-12);

    [Fact]
    public void FromSemitones_is_exactly_one_for_no_transposition()
        => PitchRatio.FromSemitones(0.0).Should().Be(1.0);

    [Fact]
    public void FromCents_is_exactly_one_for_zero()
        => PitchRatio.FromCents(0.0).Should().Be(1.0);

    [Theory]
    [InlineData(-1900.0)]
    [InlineData(-37.5)]
    [InlineData(3.0)]
    [InlineData(702.0)]
    [InlineData(2400.0)]
    public void ToCents_inverts_FromCents(double cents)
        => PitchRatio.ToCents(PitchRatio.FromCents(cents)).Should().BeApproximately(cents, 1e-9);

    [Fact]
    public void ToSemitones_of_an_octave_is_twelve()
        => PitchRatio.ToSemitones(2.0).Should().BeApproximately(12.0, 1e-12);

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ToCents_rejects_a_ratio_that_is_not_positive(double ratio)
    {
        //Act
        Action act = () => PitchRatio.ToCents(ratio);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
