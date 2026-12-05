using System;
using CodeBrix.Audio.Dsp;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Dsp;

/// <summary>
/// The single-precision FFT is as accurate as single precision allows at EVERY size, judged against a
/// double-precision reference transform written here.
/// </summary>
/// <remarks>
/// <para>
/// Regression fence for a defect found 2026-12-04. The NAudio-derived transform built its twiddle
/// factors by a recurrence carried in single precision: the half-angle step <c>sqrt((1 - c1) / 2)</c>
/// cancels to nothing once <c>c1</c> rounds to 1.0f, and the per-stage rotation accumulated error over
/// thousands of steps. Measured before the fix (complex transform of real input, against this file's
/// reference): the largest false spectral peak of a bin-centred sine was -110 dB at 256 points, -77 dB
/// at 1024, -70 dB at 4096, -42 dB at 8192 and 16384, -19 dB at 32768 and 0 dB at 65536; random input
/// had a largest error, relative to the largest bin, of 4.4e-6 at 256 points, 2.2e-4 at 1024, 1.5e-2 at
/// 8192, 0.17 at 32768 and 1.1 at 65536. <see cref="FftProcessor"/> (an N/2-point complex transform
/// inside) was one size behind. The recurrence now runs in double precision - square roots, multiplies
/// and adds only, all exactly specified by IEEE 754, so the transform is still the same bits on every
/// platform - and every size measures at about 1.3e-7 relative error, with false peaks near -150 dB.
/// </para>
/// </remarks>
public class FastFourierTransformAccuracyTests
{
    // Single precision carries 24 bits (6e-8); a transform of n points adds a few ulps per stage.
    private const double RelativeErrorLimit = 1e-6;
    private const double SpuriousPeakLimitDecibels = -120.0;

    [Fact]
    public void the_complex_transform_matches_a_double_precision_reference_at_every_size()
    {
        for (var m = 1; m <= 16; m++)
        {
            //Arrange
            var n = 1 << m;
            var random = new Random(m);
            var data = new Complex[n];
            var re = new double[n];
            var im = new double[n];
            for (var i = 0; i < n; i++)
            {
                data[i].X = (float)(random.NextDouble() * 2.0 - 1.0);
                data[i].Y = (float)(random.NextDouble() * 2.0 - 1.0);
                re[i] = data[i].X;
                im[i] = data[i].Y;
            }

            //Act
            FastFourierTransform.FFT(true, m, data);
            ReferenceTransform(re, im);

            //Assert - the forward transform is scaled by 1/n.
            var largestError = 0.0;
            var largestBin = 0.0;
            for (var k = 0; k < n; k++)
            {
                var r = re[k] / n;
                var j = im[k] / n;
                largestBin = Math.Max(largestBin, Math.Sqrt(r * r + j * j));
                largestError = Math.Max(largestError, Math.Sqrt(Math.Pow(data[k].X - r, 2) + Math.Pow(data[k].Y - j, 2)));
            }

            (largestError / largestBin).Should().BeLessThan(RelativeErrorLimit, "the {0}-point transform of noise", n);
        }
    }

    [Fact]
    public void the_inverse_transform_returns_the_input_at_every_size()
    {
        for (var m = 1; m <= 16; m++)
        {
            //Arrange
            var n = 1 << m;
            var random = new Random(100 + m);
            var data = new Complex[n];
            var original = new Complex[n];
            for (var i = 0; i < n; i++)
            {
                data[i].X = (float)(random.NextDouble() * 2.0 - 1.0);
                data[i].Y = (float)(random.NextDouble() * 2.0 - 1.0);
                original[i] = data[i];
            }

            //Act
            FastFourierTransform.FFT(true, m, data);
            FastFourierTransform.FFT(false, m, data);

            //Assert
            var largestError = 0.0;
            for (var i = 0; i < n; i++)
            {
                largestError = Math.Max(largestError, Math.Abs(data[i].X - original[i].X));
                largestError = Math.Max(largestError, Math.Abs(data[i].Y - original[i].Y));
            }

            largestError.Should().BeLessThan(RelativeErrorLimit * 4, "the {0}-point round trip", n);
        }
    }

    [Fact]
    public void a_bin_centred_sine_shows_no_false_peaks_at_any_size()
    {
        for (var m = 3; m <= 16; m++)
        {
            //Arrange
            var n = 1 << m;
            var bin = n / 8 + 1;
            var complex = new Complex[n];
            var samples = new float[n];
            for (var i = 0; i < n; i++)
            {
                samples[i] = (float)Math.Sin(2.0 * Math.PI * bin * i / n);
                complex[i].X = samples[i];
            }

            var processor = new FftProcessor(n);
            var halfSpectrum = new Complex[processor.SpectrumLength];

            //Act
            FastFourierTransform.FFT(true, m, complex);
            processor.RealForward(samples, halfSpectrum);

            //Assert
            SpuriousPeakDecibels(complex, bin, n - bin).Should().BeLessThan(SpuriousPeakLimitDecibels, "the {0}-point complex transform", n);
            SpuriousPeakDecibels(halfSpectrum, bin, bin).Should().BeLessThan(SpuriousPeakLimitDecibels, "the {0}-point real transform", n);
        }
    }

    // The largest bin that is not the tone's, relative to the tone's, in dB.
    private static double SpuriousPeakDecibels(Complex[] spectrum, int bin, int mirror)
    {
        var tone = 0.0;
        var spur = 0.0;

        for (var k = 0; k < spectrum.Length; k++)
        {
            var magnitude = Math.Sqrt((double)spectrum[k].X * spectrum[k].X + (double)spectrum[k].Y * spectrum[k].Y);
            if (k == bin || k == mirror)
            {
                tone = Math.Max(tone, magnitude);
            }
            else
            {
                spur = Math.Max(spur, magnitude);
            }
        }

        return 20.0 * Math.Log10(Math.Max(spur, 1e-300) / tone);
    }

    // An unscaled forward radix-2 transform in double precision, every twiddle computed directly.
    private static void ReferenceTransform(double[] re, double[] im)
    {
        var n = re.Length;

        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var half = length / 2;
            for (var start = 0; start < n; start += length)
            {
                for (var k = 0; k < half; k++)
                {
                    var angle = -2.0 * Math.PI * k / length;
                    var wr = Math.Cos(angle);
                    var wi = Math.Sin(angle);
                    var a = start + k;
                    var b = a + half;
                    var xr = re[b] * wr - im[b] * wi;
                    var xi = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
            }
        }
    }
}
