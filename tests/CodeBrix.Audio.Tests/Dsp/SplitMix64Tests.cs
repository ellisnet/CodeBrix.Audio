using System;
using CodeBrix.Audio.Dsp.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Dsp;

public class SplitMix64Tests
{
    // Pinned so that the sequence can never change by accident: renders, tests and the game sample
    // this generator came from all depend on a seed meaning the same numbers for ever.
    [Theory]
    [InlineData(0UL, 0x6e789e6aa1b965f4UL, 0x06c45d188009454fUL, 0xf88bb8a8724c81ecUL)]
    [InlineData(12345UL, 0xb36d477d05033a51UL, 0x10f8953b6955c1b2UL, 0x4711f5c993488b70UL)]
    public void NextUInt64_produces_the_pinned_sequence(ulong seed, ulong first, ulong second, ulong third)
    {
        //Arrange
        var generator = new SplitMix64(seed);

        //Act
        var values = new[] { generator.NextUInt64(), generator.NextUInt64(), generator.NextUInt64() };

        //Assert
        values.Should().Equal(first, second, third);
    }

    [Fact]
    public void NextDouble_stays_in_the_unit_interval()
    {
        //Arrange
        var generator = new SplitMix64(99);
        double lowest = 1.0, highest = 0.0;

        //Act
        for (int i = 0; i < 100000; i++)
        {
            double value = generator.NextDouble();
            lowest = Math.Min(lowest, value);
            highest = Math.Max(highest, value);
        }

        //Assert
        lowest.Should().BeGreaterThanOrEqualTo(0.0);
        lowest.Should().BeLessThan(0.001);
        highest.Should().BeLessThan(1.0);
        highest.Should().BeGreaterThan(0.999);
    }

    [Fact]
    public void NextInt32_covers_both_ends_of_an_inclusive_range()
    {
        //Arrange
        var generator = new SplitMix64(7);
        var seen = new bool[5];

        //Act
        for (int i = 0; i < 1000; i++)
        {
            int value = generator.NextInt32(-2, 2);
            value.Should().BeInRange(-2, 2);
            seen[value + 2] = true;
        }

        //Assert
        seen.Should().OnlyContain(hit => hit);
    }

    [Fact]
    public void NextSingle_and_NextBipolar_stay_in_range()
    {
        //Arrange
        var generator = new SplitMix64(1);

        //Act
        for (int i = 0; i < 10000; i++)
        {
            float unit = generator.NextSingle();
            float bipolar = generator.NextBipolar();

            //Assert
            unit.Should().BeInRange(0f, 0.99999994f);
            bipolar.Should().BeInRange(-1f, 0.99999988f);
        }
    }

    [Fact]
    public void a_copied_generator_continues_the_same_sequence_independently()
    {
        //Arrange
        var original = new SplitMix64(42);
        original.NextUInt64();
        var copy = original;

        //Act
        ulong fromOriginal = original.NextUInt64();
        ulong fromCopy = copy.NextUInt64();

        //Assert
        fromCopy.Should().Be(fromOriginal);
    }
}
