using System;
using System.Linq;
using CodeBrix.Audio.Dsp.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Dsp;

public class WindowedSincKernelTests
{
    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.25, 1.0)]
    [InlineData(0.5, 1.0)]
    [InlineData(0.9, 2.0)]
    [InlineData(0.3, 4.0)]
    [InlineData(0.7, 16.0)]
    public void ComputeWeights_sum_to_one(double fraction, double step)
    {
        //Arrange
        var weights = new float[WindowedSincKernel.MaxTaps];

        //Act
        int count = WindowedSincKernel.Shared.ComputeWeights(fraction, WindowedSincKernel.CutoffFor(step), weights, out _);

        //Assert
        count.Should().BeLessThanOrEqualTo(WindowedSincKernel.MaxTaps);
        weights.Take(count).Sum().Should().BeApproximately(1f, 1e-5f);
    }

    [Fact]
    public void ComputeWeights_is_symmetric_half_way_between_samples()
    {
        //Arrange
        var weights = new float[WindowedSincKernel.MaxTaps];

        //Act
        int count = WindowedSincKernel.Shared.ComputeWeights(0.5, WindowedSincKernel.CutoffFor(1.0), weights, out int firstOffset);

        //Assert
        // Taps run from firstOffset to firstOffset + count - 1 around k + 0.5, so tap i mirrors
        // tap count - 1 - i.
        (firstOffset + count - 1 + firstOffset).Should().Be(1);
        for (int i = 0; i < count / 2; i++)
        {
            weights[i].Should().BeApproximately(weights[count - 1 - i], 1e-6f);
        }
    }

    [Fact]
    public void ComputeWeights_widens_the_kernel_as_the_step_rises_up_to_the_limit()
    {
        //Arrange
        var weights = new float[WindowedSincKernel.MaxTaps];

        //Act
        int atOne = WindowedSincKernel.Shared.ComputeWeights(0.0, WindowedSincKernel.CutoffFor(1.0), weights, out _);
        int atTwo = WindowedSincKernel.Shared.ComputeWeights(0.0, WindowedSincKernel.CutoffFor(2.0), weights, out _);
        int atLimit = WindowedSincKernel.Shared.ComputeWeights(0.0, WindowedSincKernel.CutoffFor(WindowedSincKernel.MaxStretch), weights, out _);
        int beyond = WindowedSincKernel.Shared.ComputeWeights(0.0, WindowedSincKernel.CutoffFor(100.0), weights, out _);

        //Assert
        atTwo.Should().BeGreaterThan(atOne);
        atLimit.Should().BeGreaterThan(atTwo);
        beyond.Should().Be(atLimit);
    }
}
