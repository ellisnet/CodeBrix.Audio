using System;
using CodeBrix.Audio.Sofa.Internal.Rendering;
using CodeBrix.Audio.Sofa.Tests.Utils;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class RealFftTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(32)]
    [InlineData(256)]
    [InlineData(4096)]
    public void Forward_matches_a_direct_DFT(int n)
    {
        //Arrange
        RealFft fft = new RealFft(n);
        float[] x = HrtfSignals.Noise(n, (ulong)n);
        float[] re = new float[n / 2 + 1];
        float[] im = new float[n / 2 + 1];

        //Act
        fft.Forward(x, re, im);

        //Assert
        double worst = 0;
        double scale = Math.Sqrt(n);
        for (int k = 0; k <= n / 2; k++)
        {
            double r = 0;
            double i = 0;
            for (int t = 0; t < n; t++)
            {
                double w = 2 * Math.PI * k * t / n;
                r += x[t] * Math.Cos(w);
                i -= x[t] * Math.Sin(w);
            }
            worst = Math.Max(worst, Math.Max(Math.Abs(re[k] - r), Math.Abs(im[k] - i)) / scale);
        }
        worst.Should().BeLessThan(1e-5);
        fft.Size.Should().Be(n);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(256)]
    [InlineData(2048)]
    public void Inverse_undoes_Forward(int n)
    {
        //Arrange
        RealFft fft = new RealFft(n);
        float[] x = HrtfSignals.Noise(n, 77);
        float[] re = new float[n / 2 + 1];
        float[] im = new float[n / 2 + 1];
        float[] back = new float[n];

        //Act
        fft.Forward(x, re, im);
        fft.Inverse(re, im, back);

        //Assert
        for (int t = 0; t < n; t++)
        {
            back[t].Should().BeApproximately(x[t], 2e-6f);
        }
    }

    [Fact]
    public void The_product_of_two_spectra_is_the_circular_convolution()
    {
        //Arrange
        const int n = 64;
        RealFft fft = new RealFft(n);
        float[] x = HrtfSignals.Noise(n, 5);
        float[] h = HrtfSignals.Noise(n, 6);
        float[] xr = new float[n / 2 + 1], xi = new float[n / 2 + 1], hr = new float[n / 2 + 1], hi = new float[n / 2 + 1];
        float[] pr = new float[n / 2 + 1], pi = new float[n / 2 + 1];
        float[] y = new float[n];

        //Act
        fft.Forward(x, xr, xi);
        fft.Forward(h, hr, hi);
        for (int k = 0; k <= n / 2; k++)
        {
            pr[k] = xr[k] * hr[k] - xi[k] * hi[k];
            pi[k] = xr[k] * hi[k] + xi[k] * hr[k];
        }
        fft.Inverse(pr, pi, y);

        //Assert
        for (int t = 0; t < n; t++)
        {
            double expected = 0;
            for (int k = 0; k < n; k++)
            {
                expected += h[k] * x[(t - k + n) % n];
            }
            ((double)y[t]).Should().BeApproximately(expected, 1e-5);
        }
    }

    [Fact]
    public void The_size_must_be_a_power_of_two()
    {
        //Act
        Action odd = () => new RealFft(48);
        Action tiny = () => new RealFft(2);

        //Assert
        odd.Should().Throw<ArgumentOutOfRangeException>();
        tiny.Should().Throw<ArgumentOutOfRangeException>();
    }
}
