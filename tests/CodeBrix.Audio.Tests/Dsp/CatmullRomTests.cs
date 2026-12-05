using CodeBrix.Audio.Dsp.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Dsp;

public class CatmullRomTests
{
    [Fact]
    public void Interpolate_passes_through_the_samples_exactly()
        => CatmullRom.Interpolate(0.3f, -0.7123f, 0.9f, 0.1f, 0f).Should().Be(-0.7123f);

    [Fact]
    public void Interpolate_reproduces_a_straight_line()
        => CatmullRom.Interpolate(1f, 2f, 3f, 4f, 0.25f).Should().BeApproximately(2.25f, 1e-6f);
}
