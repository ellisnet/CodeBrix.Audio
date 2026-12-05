using System;
using CodeBrix.Audio.Engine.Acoustics;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>Signals and measurements shared by the acoustic-location tests.</summary>
internal static class AcousticTestSignals
{
    public const int Rate = 48000;

    /// <summary>The wet impulse response of a location's stages, one array per channel.</summary>
    public static float[][] ImpulseResponse(AcousticLocation location, int frames, int channels = 2, bool earlyReflections = false, int rate = Rate)
    {
        var stages = new ReverbLocationStages(location, rate, channels, earlyReflections);
        return Render(stages, Impulse(frames), channels);
    }

    public static float[][] Render(ReverbLocationStages stages, float[] input, int channels)
    {
        var outputs = new float[channels][];
        for (var ch = 0; ch < channels; ch++)
        {
            outputs[ch] = new float[input.Length];
        }

        stages.Process(input, outputs, 0, input.Length);
        return outputs;
    }

    public static float[] Impulse(int frames)
    {
        var x = new float[frames];
        x[0] = 1f;
        return x;
    }

    public static float[] Noise(int frames, ulong seed, float amplitude = 0.5f)
    {
        var samples = new float[frames];
        var state = seed * 0x9E3779B97F4A7C15UL + 1;
        for (var i = 0; i < frames; i++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            samples[i] = amplitude * ((state >> 40) / (float)(1UL << 24) * 2f - 1f);
        }

        return samples;
    }

    public static double Energy(ReadOnlySpan<float> x)
    {
        double e = 0;
        foreach (var v in x)
        {
            e += (double)v * v;
        }

        return e;
    }

    public static double Rms(ReadOnlySpan<float> x) => Math.Sqrt(Energy(x) / Math.Max(1, x.Length));

    public static double Db(double ratio) => 20.0 * Math.Log10(ratio);

    /// <summary>Pearson correlation of two signals.</summary>
    public static double Correlation(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double sa = 0, sb = 0, sab = 0, saa = 0, sbb = 0;
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
        {
            sa += a[i];
            sb += b[i];
            sab += (double)a[i] * b[i];
            saa += (double)a[i] * a[i];
            sbb += (double)b[i] * b[i];
        }

        var cov = sab - sa * sb / n;
        return cov / Math.Sqrt((saa - sa * sa / n) * (sbb - sb * sb / n));
    }

    /// <summary>The magnitude of one frequency in a signal (a single DFT bin).</summary>
    public static double Magnitude(ReadOnlySpan<float> x, double frequency, int rate = Rate)
    {
        double re = 0, im = 0;
        var w = 2.0 * Math.PI * frequency / rate;
        for (var i = 0; i < x.Length; i++)
        {
            re += x[i] * Math.Cos(w * i);
            im -= x[i] * Math.Sin(w * i);
        }

        return Math.Sqrt(re * re + im * im);
    }

    /// <summary>
    /// The energy of a signal in the third of an octave round a frequency, dB (Welch: 8192-point Hann
    /// frames, half overlapped) - compare two signals' to get a band gain.
    /// </summary>
    public static double ThirdOctaveDb(ReadOnlySpan<float> x, double centreHz, int rate = Rate)
    {
        const int size = 8192;
        var fft = new CodeBrix.Audio.Engine.Dsp.RealFft(size);
        var frame = new float[size];
        var spectrum = new CodeBrix.Audio.Engine.Dsp.FloatComplex[size / 2 + 1];
        var binHz = (double)rate / size;
        var lo = Math.Max(1, (int)Math.Floor(centreHz / Math.Pow(2.0, 1.0 / 6.0) / binHz));
        var hi = Math.Min(size / 2, (int)Math.Ceiling(centreHz * Math.Pow(2.0, 1.0 / 6.0) / binHz));
        double total = 0;
        for (var start = 0; start + size <= x.Length; start += size / 2)
        {
            for (var i = 0; i < size; i++)
            {
                frame[i] = x[start + i] * (float)(0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / size));
            }

            fft.Forward(frame, spectrum);
            for (var k = lo; k <= hi; k++)
            {
                total += (double)spectrum[k].X * spectrum[k].X + (double)spectrum[k].Y * spectrum[k].Y;
            }
        }

        return 10.0 * Math.Log10(Math.Max(total, 1e-30));
    }

    /// <summary>The level of each window of a signal, dB (RMS).</summary>
    public static double[] WindowLevels(ReadOnlySpan<float> x, int window)
    {
        var levels = new double[x.Length / window];
        for (var w = 0; w < levels.Length; w++)
        {
            levels[w] = 10.0 * Math.Log10(Math.Max(Energy(x.Slice(w * window, window)) / window, 1e-30));
        }

        return levels;
    }
}
