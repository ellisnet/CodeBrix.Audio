using System;
using CodeBrix.Audio.Sofa.Internal.Rendering;
using CodeBrix.Audio.Sofa.Tests.Utils;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class HrirResamplerTests
{
    private static float[] SineAt(double frequency, double rate, int frames)
    {
        float[] x = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            x[i] = (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / rate));
        }
        return x;
    }

    // Resamples a sine and fits the output's amplitude and phase in the middle, where the
    // band-limited reconstruction has its full support.
    private static (double GainDb, double PhaseError) Through(HrirResampler resampler, double frequency, double delay = 0.0)
    {
        float[] input = SineAt(frequency, resampler.InRate, 8000);
        float[] output = new float[resampler.OutputLength(input.Length, delay)];
        resampler.Resample(input, delay, output);
        int start = output.Length / 4;
        int length = output.Length / 2;
        double outRate = resampler.OutRate;
        // Fit at the output rate with time measured from the input's time zero.
        double ss = 0, sc = 0, cc = 0, ys = 0, yc = 0;
        for (int i = start; i < start + length; i++)
        {
            double t = (i - resampler.LeadFrames) / outRate;
            double w = 2 * Math.PI * frequency * t;
            double s = Math.Sin(w);
            double c = Math.Cos(w);
            ss += s * s;
            sc += s * c;
            cc += c * c;
            ys += output[i] * s;
            yc += output[i] * c;
        }
        double det = ss * cc - sc * sc;
        double a = (ys * cc - yc * sc) / det;
        double b = (yc * ss - ys * sc) / det;
        double amplitude = Math.Sqrt(a * a + b * b);
        double phase = Math.Atan2(b, a);
        double expectedPhase = -2 * Math.PI * frequency * delay / resampler.InRate;
        return (20 * Math.Log10(amplitude / 0.5), Math.IEEERemainder(phase - expectedPhase, 2 * Math.PI));
    }

    private static double StopbandDb(HrirResampler resampler, double frequency)
    {
        float[] input = SineAt(frequency, resampler.InRate, 8000);
        float[] output = new float[resampler.OutputLength(input.Length, 0)];
        resampler.Resample(input, 0, output);
        int start = output.Length / 4;
        double rms = HrtfSignals.Rms(output.AsSpan(start, output.Length / 2));
        return 20 * Math.Log10(rms / (0.5 / Math.Sqrt(2)));
    }

    [Theory]
    [InlineData(44100, 48000, 1000)]
    [InlineData(44100, 48000, 10000)]
    [InlineData(44100, 48000, 18000)]
    [InlineData(48000, 44100, 18000)]
    [InlineData(96000, 48000, 20000)]
    [InlineData(65536, 48000, 15000)]
    [InlineData(44100.5, 48000, 5000)]
    [InlineData(48000, 96000, 20000)]
    public void The_pass_band_keeps_amplitude_and_timing(double inRate, double outRate, double frequency)
    {
        //Arrange
        HrirResampler resampler = new HrirResampler(inRate, outRate);

        //Act
        (double gainDb, double phaseError) = Through(resampler, frequency);

        //Assert
        gainDb.Should().BeApproximately(0.0, 0.01);
        Math.Abs(phaseError).Should().BeLessThan(1e-3);
    }

    [Theory]
    [InlineData(48000, 44100, 23000)]
    [InlineData(96000, 48000, 26000)]
    [InlineData(96000, 48000, 40000)]
    [InlineData(65536, 48000, 30000)]
    public void The_stop_band_starts_at_the_lower_Nyquist_frequency(double inRate, double outRate, double frequency)
    {
        //Arrange
        HrirResampler resampler = new HrirResampler(inRate, outRate);

        //Act
        double level = StopbandDb(resampler, frequency);

        //Assert
        level.Should().BeLessThan(-80.0);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(3.25)]
    [InlineData(-1.75)]
    public void A_fractional_delay_at_one_rate_shifts_the_signal_band_limited(double delay)
    {
        //Arrange
        HrirResampler resampler = new HrirResampler(48000, 48000);

        //Act
        (double gainDb, double phaseError) = Through(resampler, 3000, delay);

        //Assert
        gainDb.Should().BeApproximately(0.0, 0.005);
        Math.Abs(phaseError).Should().BeLessThan(1e-4);
    }

    [Fact]
    public void The_cutoff_sits_below_the_lower_Nyquist_frequency_by_half_the_transition()
    {
        //Act
        double cutoff = HrirResampler.CutoffFor(48000);
        HrirResampler up = new HrirResampler(44100, 48000);

        //Assert
        cutoff.Should().BeInRange(22300, 22700);
        up.CutoffHz.Should().BeApproximately(HrirResampler.CutoffFor(44100), 1e-9);
        up.LeadFrames.Should().BeGreaterThan(48);
    }

    [Fact]
    public void Rates_must_be_positive()
    {
        //Act
        Action zero = () => new HrirResampler(0, 48000);
        Action infinite = () => new HrirResampler(48000, double.PositiveInfinity);

        //Assert
        zero.Should().Throw<ArgumentOutOfRangeException>();
        infinite.Should().Throw<ArgumentOutOfRangeException>();
    }
}
