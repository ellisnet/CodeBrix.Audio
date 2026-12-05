using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// The one reverb's all-pass against Freeverb's published reference vectors, through both kernels.
/// </summary>
/// <remarks>
/// These were CodeBrix.Audio.Tests' ReverbFreeverbTests filter cases, which tested the all-pass nested
/// in <c>Synth.Reverb</c>; the all-pass now lives here, shared by both reverb arrangements.
/// </remarks>
public class ReverbAllPassFilterTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(16, true)]
    [InlineData(23, true)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    [InlineData(23, false)]
    [InlineData(100, false)]
    public void all_pass_filter_buffer_size_16_feedback_05(int delay, bool block)
    {
        //Arrange
        var expected = ReverbCombFilterTests.Expected("apf_bs16_fb05.csv", delay);
        var apf = new ReverbAllPassFilter(16, flushDenormals: block, feedback: 0.5F);
        var actual = new float[expected.Length];
        actual[delay] = 1F;

        //Act
        Run(apf, actual, block);

        //Assert
        for (var t = 0; t < expected.Length; t++)
        {
            actual[t].Should().BeApproximately(expected[t], 1.0E-3F);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(16, true)]
    [InlineData(23, true)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    [InlineData(16, false)]
    [InlineData(50, false)]
    public void all_pass_filter_buffer_size_23_feedback_07(int delay, bool block)
    {
        //Arrange
        var expected = ReverbCombFilterTests.Expected("apf_bs23_fb07.csv", delay);
        var apf = new ReverbAllPassFilter(23, flushDenormals: block, feedback: 0.7F);
        var actual = new float[expected.Length];
        actual[delay] = 1F;

        //Act
        Run(apf, actual, block);

        //Assert
        for (var t = 0; t < expected.Length; t++)
        {
            actual[t].Should().BeApproximately(expected[t], 1.0E-3F);
        }
    }

    private static void Run(ReverbAllPassFilter apf, float[] samples, bool block)
    {
        if (block)
        {
            apf.Process(samples, samples.Length);
            return;
        }

        for (var t = 0; t < samples.Length; t++)
        {
            samples[t] = apf.Process(samples[t]);
        }
    }
}
