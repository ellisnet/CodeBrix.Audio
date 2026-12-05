using System;
using System.Globalization;
using System.IO;
using System.Linq;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// The one reverb's comb filter against Freeverb's published reference vectors (carried over from the
/// upstream MeltySynth suite; see THIRD-PARTY-NOTICES.txt), through both of its kernels.
/// </summary>
/// <remarks>
/// These were CodeBrix.Audio.Tests' ReverbFreeverbTests filter cases, which tested the comb nested in
/// <c>Synth.Reverb</c>; the comb now lives here, shared by both reverb arrangements.
/// </remarks>
public class ReverbCombFilterTests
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
    public void comb_filter_buffer_size_16_feedback_08_damp_01(int delay, bool block)
    {
        //Arrange
        var expected = Expected("cf_bs16_fb08_da01.csv", delay);
        var cf = new ReverbCombFilter(16, flushDenormals: block) { Feedback = 0.8F, Damp = 0.1F };
        var input = new float[expected.Length];
        input[delay] = 1F;

        //Act
        var actual = Run(cf, input, block);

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
    public void comb_filter_buffer_size_23_feedback_07_damp_03(int delay, bool block)
    {
        //Arrange
        var expected = Expected("cf_bs23_fb07_da03.csv", delay);
        var cf = new ReverbCombFilter(23, flushDenormals: block) { Feedback = 0.7F, Damp = 0.3F };
        var input = new float[expected.Length];
        input[delay] = 1F;

        //Act
        var actual = Run(cf, input, block);

        //Assert
        for (var t = 0; t < expected.Length; t++)
        {
            actual[t].Should().BeApproximately(expected[t], 1.0E-3F);
        }
    }

    [Fact]
    public void a_modulated_comb_clamps_its_delay_and_keeps_its_line()
    {
        //Arrange
        var cf = ReverbCombFilter.Modulated(10f, flushDenormals: false, maximumDelay: 20);
        cf.Feedback = 0.5F;
        cf.Damp = 0F;
        var capacity = cf.Capacity;
        cf.Process(1F);

        //Act
        cf.SetDelay(0f);
        var shortest = cf.Delay;
        cf.SetDelay(500f);
        var longest = cf.Delay;
        cf.SetDelay(10f);
        var heard = new float[12];
        for (var i = 0; i < heard.Length; i++)
        {
            heard[i] = cf.Process(0F);
        }

        //Assert - the impulse written before the changes is still in the line, 10 samples on.
        shortest.Should().Be(ReverbCombFilter.MinimumModulatedDelay);
        longest.Should().Be(20f);
        cf.Capacity.Should().Be(capacity);
        heard[9].Should().Be(1F);
    }

    [Theory]
    [InlineData(16, 0.8F, 0.1F, "cf_bs16_fb08_da01.csv")]
    [InlineData(23, 0.7F, 0.3F, "cf_bs23_fb07_da03.csv")]
    public void a_modulated_comb_at_a_whole_delay_matches_freeverbs_reference(int delay, float feedback, float damp, string file)
    {
        //Arrange - read exactly at a whole number of samples, the fractional tap is the plain line.
        var expected = Expected(file, 0);
        var cf = ReverbCombFilter.Modulated(delay, flushDenormals: false, maximumDelay: 100);
        cf.Feedback = feedback;
        cf.Damp = damp;

        //Act
        var actual = new float[expected.Length];
        for (var t = 0; t < actual.Length; t++)
        {
            actual[t] = cf.Process(t == 0 ? 1F : 0F);
        }

        //Assert
        for (var t = 0; t < expected.Length; t++)
        {
            actual[t].Should().BeApproximately(expected[t], 1.0E-3F);
        }
    }

    [Fact]
    public void the_fractional_tap_interpolates_between_whole_delays()
    {
        //Arrange - a ramp written into the line reads back as the ramp at a fractional delay.
        var line = new float[64];
        for (var i = 0; i < 40; i++)
        {
            line[i] = i;
        }

        //Act - write position 40, so the sample at delay d is 40 - d.
        var whole = ReverbCombFilter.ReadTap(line, 40, 10f);
        var between = ReverbCombFilter.ReadTap(line, 40, 10.25f);

        //Assert
        whole.Should().Be(30f);
        between.Should().BeApproximately(29.75f, 1e-4f);
    }

    internal static float[] Expected(string file, int delay)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "synth", "Freeverb", file);
        var data = File.ReadLines(path).Select(line => float.Parse(line, CultureInfo.InvariantCulture)).ToArray();
        data.Length.Should().Be(500);
        return new float[delay].Concat(data).ToArray();
    }

    private static float[] Run(ReverbCombFilter cf, float[] input, bool block)
    {
        var actual = new float[input.Length];

        if (block)
        {
            cf.Process(input, actual, actual.Length);
        }
        else
        {
            for (var t = 0; t < input.Length; t++)
            {
                actual[t] = cf.Process(input[t]);
            }
        }

        return actual;
    }
}
