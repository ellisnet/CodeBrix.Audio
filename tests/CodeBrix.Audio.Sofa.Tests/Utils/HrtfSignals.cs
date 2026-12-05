using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Sofa.Tests.Utils;

/// <summary>Signals, rendering loops and measurements shared by the measured-HRTF tests.</summary>
internal static class HrtfSignals
{
    internal const int Rate = 48000;

    internal static float[] Impulse(int length, int at = 0)
    {
        float[] x = new float[length];
        x[at] = 1f;
        return x;
    }

    internal static float[] Sine(double frequency, int frames, int rate = Rate, float amplitude = 0.5f)
    {
        float[] samples = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            samples[i] = (float)(amplitude * Math.Sin(2.0 * Math.PI * frequency * i / rate));
        }
        return samples;
    }

    internal static float[] Noise(int frames, ulong seed, float amplitude = 0.5f)
    {
        float[] samples = new float[frames];
        ulong state = seed * 0x9E3779B97F4A7C15UL + 1;
        for (int i = 0; i < frames; i++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            samples[i] = amplitude * ((state >> 40) / (float)(1UL << 24) * 2f - 1f);
        }
        return samples;
    }

    /// <summary>Pink noise (white noise through a three-pole filter whose slope is -3 dB per octave from about 30 Hz to 15 kHz).</summary>
    internal static float[] PinkNoise(int frames, ulong seed, float amplitude = 0.25f)
    {
        float[] white = Noise(frames, seed, 1f);
        float[] pink = new float[frames];
        double b0 = 0, b1 = 0, b2 = 0;
        for (int i = 0; i < frames; i++)
        {
            double w = white[i];
            b0 = 0.99765 * b0 + w * 0.0990460;
            b1 = 0.96300 * b1 + w * 0.2965164;
            b2 = 0.57000 * b2 + w * 1.0526913;
            pink[i] = (float)(amplitude * 0.25 * (b0 + b1 + b2 + w * 0.1848));
        }
        return pink;
    }

    /// <summary>
    /// One channel of an interleaved stereo signal at 48 kHz through a loudness meter's
    /// K-weighting (high shelf, then high-pass), as the normalisation weights loudness.
    /// </summary>
    internal static float[] KWeighted(float[] interleaved, int channel)
    {
        double[] b1 = { 1.53512485958697, -2.69169618940638, 1.19839281085285 };
        double[] a1 = { 1.0, -1.69065929318241, 0.73248077421585 };
        double[] b2 = { 1.0, -2.0, 1.0 };
        double[] a2 = { 1.0, -1.99004745483398, 0.99007225036621 };
        int frames = interleaved.Length / 2;
        float[] y = new float[frames];
        double x1 = 0, x2 = 0, y1 = 0, y2 = 0, u1 = 0, u2 = 0, z1 = 0, z2 = 0;
        for (int i = 0; i < frames; i++)
        {
            double x = interleaved[2 * i + channel];
            double u = b1[0] * x + b1[1] * x1 + b1[2] * x2 - a1[1] * y1 - a1[2] * y2;
            x2 = x1;
            x1 = x;
            y2 = y1;
            y1 = u;
            double z = b2[0] * u + b2[1] * u1 + b2[2] * u2 - a2[1] * z1 - a2[2] * z2;
            u2 = u1;
            u1 = u;
            z2 = z1;
            z1 = z;
            y[i] = (float)z;
        }
        return y;
    }

    /// <summary>Renders the whole input in calls of <paramref name="block"/> frames; <paramref name="target"/> gives each call's target from its first frame index.</summary>
    internal static (float[] Left, float[] Right) Render(HrtfRenderer renderer, float[] input, Func<int, HrtfRenderParameters> target, int block = 32)
    {
        float[] left = new float[input.Length];
        float[] right = new float[input.Length];
        for (int done = 0; done < input.Length; done += block)
        {
            int count = Math.Min(block, input.Length - done);
            renderer.Process(new ReadOnlySpan<float>(input, done, count), target(done), new Span<float>(left, done, count), new Span<float>(right, done, count));
        }
        return (left, right);
    }

    /// <summary>Renders with one fixed target.</summary>
    internal static (float[] Left, float[] Right) Render(HrtfRenderer renderer, float[] input, HrtfRenderParameters target, int block = 32) =>
        Render(renderer, input, _ => target, block);

    /// <summary>Parameters for a direction given in SOFA spherical angles (azimuth counter-clockwise, degrees).</summary>
    internal static HrtfRenderParameters Sofa(double azimuth, double elevation, float distance = 1.5f) =>
        new HrtfRenderParameters(SofaCoordinates.ToWorld(new SofaSphericalCoordinate(azimuth, elevation, 1.0)), distance);

    /// <summary>The full linear convolution of x with h, truncated to x's length.</summary>
    internal static double[] Convolve(ReadOnlySpan<float> x, ReadOnlySpan<double> h)
    {
        double[] y = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            double sum = 0.0;
            for (int k = 0; k < h.Length && k <= i; k++)
            {
                sum += h[k] * x[i - k];
            }
            y[i] = sum;
        }
        return y;
    }

    /// <summary>Amplitude and phase of a sine of known frequency (least squares over the span).</summary>
    internal static (double Amplitude, double Phase) Fit(ReadOnlySpan<float> samples, double frequency, int start, int rate = Rate)
    {
        double ss = 0, sc = 0, cc = 0, ys = 0, yc = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double w = 2.0 * Math.PI * frequency * (i + start) / rate;
            double s = Math.Sin(w);
            double c = Math.Cos(w);
            ss += s * s;
            sc += s * c;
            cc += c * c;
            ys += samples[i] * s;
            yc += samples[i] * c;
        }
        double det = ss * cc - sc * sc;
        double a = (ys * cc - yc * sc) / det;
        double b = (yc * ss - ys * sc) / det;
        return (Math.Sqrt(a * a + b * b), Math.Atan2(b, a));
    }

    /// <summary>|H(f)| of a response at a rate (a direct DTFT).</summary>
    internal static double Magnitude(ReadOnlySpan<float> h, double frequency, double rate)
    {
        double re = 0.0;
        double im = 0.0;
        for (int n = 0; n < h.Length; n++)
        {
            double w = 2.0 * Math.PI * frequency * n / rate;
            re += h[n] * Math.Cos(w);
            im -= h[n] * Math.Sin(w);
        }
        return Math.Sqrt(re * re + im * im);
    }

    internal static double Rms(ReadOnlySpan<float> samples)
    {
        double sum = 0.0;
        foreach (float s in samples)
        {
            sum += (double)s * s;
        }
        return samples.Length == 0 ? 0.0 : Math.Sqrt(sum / samples.Length);
    }

    internal static double Peak(ReadOnlySpan<float> samples)
    {
        double peak = 0.0;
        foreach (float s in samples)
        {
            peak = Math.Max(peak, Math.Abs(s));
        }
        return peak;
    }

    /// <summary>The largest second difference |y[i] - 2y[i-1] + y[i-2]| from <paramref name="from"/> on: a click shows as a spike.</summary>
    internal static double MaxSecondDifference(ReadOnlySpan<float> y, int from)
    {
        double worst = 0.0;
        for (int i = Math.Max(2, from); i < y.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(y[i] - 2.0 * y[i - 1] + y[i - 2]));
        }
        return worst;
    }

    internal static int PeakIndex(ReadOnlySpan<float> y)
    {
        int at = 0;
        for (int i = 1; i < y.Length; i++)
        {
            if (Math.Abs(y[i]) > Math.Abs(y[at]))
            {
                at = i;
            }
        }
        return at;
    }

    internal static Vector3 World(double azimuth, double elevation) =>
        SofaCoordinates.ToWorld(new SofaSphericalCoordinate(azimuth, elevation, 1.0));

    /// <summary>A mono source that plays a fixed signal (looping or once).</summary>
    internal sealed class ArraySource : ISampleProvider
    {
        private readonly float[] _samples;
        private readonly bool _loop;
        private int _position;

        internal ArraySource(float[] samples, bool loop = true, int rate = Rate)
        {
            _samples = samples;
            _loop = loop;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 1);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(Span<float> buffer)
        {
            int written = 0;
            while (written < buffer.Length)
            {
                if (_position >= _samples.Length)
                {
                    if (!_loop)
                    {
                        break;
                    }
                    _position = 0;
                }
                int count = Math.Min(buffer.Length - written, _samples.Length - _position);
                _samples.AsSpan(_position, count).CopyTo(buffer.Slice(written));
                written += count;
                _position += count;
            }
            return written;
        }
    }
}
