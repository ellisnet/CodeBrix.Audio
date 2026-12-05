using System;
using System.Collections.Generic;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

/// <summary>
/// Signals and measurements shared by the variable-rate player tests: ramps, sines and noise to
/// play, whole-output rendering in chosen block sizes, windowed RMS and a spectrum probe.
/// </summary>
internal static class SamplePlaybackSignals
{
    /// <summary>A mono ramp whose sample i is exactly i (every value is exactly representable).</summary>
    public static float[] Ramp(int frames)
    {
        var samples = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            samples[i] = i;
        }
        return samples;
    }

    /// <summary>A sine of the given frequency and amplitude, the same on every channel.</summary>
    public static float[] Sine(double frequency, int sampleRate, int frames, float amplitude = 0.5f, int channels = 1)
    {
        var samples = new float[frames * channels];
        for (int i = 0; i < frames; i++)
        {
            float value = (float)(amplitude * Math.Sin(2.0 * Math.PI * frequency * i / sampleRate));
            for (int c = 0; c < channels; c++)
            {
                samples[i * channels + c] = value;
            }
        }
        return samples;
    }

    /// <summary>Seeded white noise in [-0.5, 0.5).</summary>
    public static float[] Noise(int samples, int seed)
    {
        var random = new Random(seed);
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            data[i] = (float)(random.NextDouble() - 0.5);
        }
        return data;
    }

    /// <summary>Reads a provider until it ends (or until a sample limit), in blocks of a chosen size.</summary>
    public static float[] ReadAll(ISampleProvider provider, int blockSamples, int maxSamples = int.MaxValue)
    {
        var output = new List<float>();
        var block = new float[blockSamples];
        while (output.Count < maxSamples)
        {
            int wanted = Math.Min(blockSamples, maxSamples - output.Count);
            int read = provider.Read(block.AsSpan(0, wanted));
            if (read <= 0)
            {
                break;
            }
            for (int i = 0; i < read; i++)
            {
                output.Add(block[i]);
            }
        }
        return output.ToArray();
    }

    /// <summary>Reads exactly a number of samples from an endless provider in blocks of a chosen size.</summary>
    public static float[] ReadExactly(ISampleProvider provider, int totalSamples, int blockSamples)
    {
        var output = new float[totalSamples];
        int done = 0;
        while (done < totalSamples)
        {
            int wanted = Math.Min(blockSamples, totalSamples - done);
            int read = provider.Read(output.AsSpan(done, wanted));
            if (read <= 0)
            {
                break;
            }
            done += read;
        }
        return output;
    }

    /// <summary>One channel of an interleaved signal.</summary>
    public static float[] Channel(float[] interleaved, int channels, int channel)
    {
        var mono = new float[interleaved.Length / channels];
        for (int i = 0; i < mono.Length; i++)
        {
            mono[i] = interleaved[i * channels + channel];
        }
        return mono;
    }

    /// <summary>The RMS of each consecutive window of a mono signal.</summary>
    public static double[] WindowedRms(ReadOnlySpan<float> signal, int window)
    {
        var result = new double[signal.Length / window];
        for (int w = 0; w < result.Length; w++)
        {
            double sum = 0.0;
            for (int i = 0; i < window; i++)
            {
                double value = signal[w * window + i];
                sum += value * value;
            }
            result[w] = Math.Sqrt(sum / window);
        }
        return result;
    }

    /// <summary>The second difference x[n] - 2x[n-1] + x[n-2]: small for a smooth signal, large at a click.</summary>
    public static float[] SecondDifference(ReadOnlySpan<float> signal)
    {
        var result = new float[signal.Length];
        for (int i = 2; i < signal.Length; i++)
        {
            result[i] = signal[i] - 2f * signal[i - 1] + signal[i - 2];
        }
        return result;
    }

    /// <summary>
    /// Measures a mono signal's spectrum over <paramref name="fftSize"/> samples from
    /// <paramref name="start"/> with a Blackman-Harris window: the strongest bin's frequency and
    /// magnitude, and the strongest level anywhere more than <paramref name="guardBins"/> bins away
    /// from it, relative to the strongest, in dB.
    /// </summary>
    /// <remarks>
    /// Measured in double precision with exactly computed twiddle factors, NOT with the library's
    /// FftProcessor: that one is single precision with a recurrence for its twiddles (as it came
    /// from upstream), and at these sizes its own error floor sits near -40 dB - far above what an
    /// interpolator has to be judged against.
    /// </remarks>
    public static (double PeakFrequency, double PeakMagnitude, double SpuriousDb) Spectrum(
        float[] signal, int start, int fftSize, int sampleRate, int guardBins = 12)
    {
        var magnitudes = Magnitudes(signal, start, fftSize);
        int peak = 1;
        for (int k = 1; k < magnitudes.Length; k++)
        {
            if (magnitudes[k] > magnitudes[peak])
            {
                peak = k;
            }
        }

        double spurious = 1e-30;
        for (int k = 1; k < magnitudes.Length; k++)
        {
            if (Math.Abs(k - peak) > guardBins)
            {
                spurious = Math.Max(spurious, magnitudes[k]);
            }
        }

        return ((double)peak * sampleRate / fftSize, magnitudes[peak], 20.0 * Math.Log10(spurious / magnitudes[peak]));
    }

    /// <summary>The level of the strongest bin, in dB relative to a reference magnitude.</summary>
    public static double StrongestBinDb(float[] signal, int start, int fftSize, double referenceMagnitude)
    {
        var magnitudes = Magnitudes(signal, start, fftSize);
        double strongest = 1e-30;
        for (int k = 1; k < magnitudes.Length; k++)
        {
            strongest = Math.Max(strongest, magnitudes[k]);
        }
        return 20.0 * Math.Log10(strongest / referenceMagnitude);
    }

    // Blackman-Harris-windowed magnitude spectrum, bins 0 to N/2, by an iterative radix-2 FFT in
    // double precision.
    private static double[] Magnitudes(float[] signal, int start, int n)
    {
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < n; i++)
        {
            double phase = 2.0 * Math.PI * i / (n - 1);
            double window = 0.35875 - 0.48829 * Math.Cos(phase) + 0.14128 * Math.Cos(2 * phase) - 0.01168 * Math.Cos(3 * phase);
            re[i] = signal[start + i] * window;
        }

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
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

        for (int length = 2; length <= n; length <<= 1)
        {
            int half = length / 2;
            for (int k = 0; k < half; k++)
            {
                double angle = -2.0 * Math.PI * k / length;
                double wr = Math.Cos(angle), wi = Math.Sin(angle);
                for (int i = k; i < n; i += length)
                {
                    int j = i + half;
                    double tr = re[j] * wr - im[j] * wi;
                    double ti = re[j] * wi + im[j] * wr;
                    re[j] = re[i] - tr;
                    im[j] = im[i] - ti;
                    re[i] += tr;
                    im[i] += ti;
                }
            }
        }

        var magnitudes = new double[n / 2 + 1];
        for (int k = 0; k <= n / 2; k++)
        {
            magnitudes[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]) / n;
        }
        return magnitudes;
    }
}
