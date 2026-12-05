using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>Signals, sources and measurements shared by the spatial sound tests.</summary>
internal static class SpatialSignals
{
    public const int Rate = 48000;

    public static float[] Sine(double frequency, int frames, int rate = Rate, float amplitude = 0.5f)
    {
        var samples = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            samples[i] = (float)(amplitude * Math.Sin(2.0 * Math.PI * frequency * i / rate));
        }
        return samples;
    }

    public static float[] Noise(int frames, ulong seed, float amplitude = 0.5f)
    {
        var samples = new float[frames];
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

    /// <summary>Renders a scene, reading it in blocks of the given number of frames.</summary>
    public static float[] Render(SpatialScene scene, int frames, int blockFrames = 512)
    {
        var output = new float[frames * 2];
        int done = 0;
        while (done < frames)
        {
            int count = Math.Min(blockFrames, frames - done);
            scene.Read(output.AsSpan(done * 2, count * 2));
            done += count;
        }
        return output;
    }

    public static float[] Channel(float[] interleaved, int channel)
    {
        var result = new float[interleaved.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = interleaved[2 * i + channel];
        }
        return result;
    }

    public static double Rms(ReadOnlySpan<float> samples)
    {
        double sum = 0.0;
        foreach (var s in samples)
        {
            sum += (double)s * s;
        }
        return samples.Length == 0 ? 0.0 : Math.Sqrt(sum / samples.Length);
    }

    public static double Db(double ratio) => 20.0 * Math.Log10(ratio);

    /// <summary>The frequency of a (nearly) sinusoidal signal from its interpolated rising zero crossings.</summary>
    public static double ZeroCrossingFrequency(ReadOnlySpan<float> samples, int rate = Rate)
    {
        double first = -1.0;
        double last = -1.0;
        int crossings = 0;
        for (int i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] < 0f && samples[i] >= 0f)
            {
                double t = (i - 1) + samples[i - 1] / (double)(samples[i - 1] - samples[i]);
                if (first < 0.0)
                {
                    first = t;
                }
                else
                {
                    crossings++;
                }
                last = t;
            }
        }
        return crossings / ((last - first) / rate);
    }

    /// <summary>The magnitude of one frequency in a block (a single DFT bin, Hann-windowed).</summary>
    public static double Magnitude(ReadOnlySpan<float> samples, double frequency, int rate = Rate)
    {
        double re = 0.0;
        double im = 0.0;
        int n = samples.Length;
        for (int i = 0; i < n; i++)
        {
            double w = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (n - 1));
            double phase = 2.0 * Math.PI * frequency * i / rate;
            re += samples[i] * w * Math.Cos(phase);
            im -= samples[i] * w * Math.Sin(phase);
        }
        return Math.Sqrt(re * re + im * im);
    }

    /// <summary>A mono source that plays a fixed signal once (or loops it) and counts its reads.</summary>
    public sealed class ArraySource : ISampleProvider
    {
        private readonly float[] samples;
        private readonly bool loop;
        private int position;

        public ArraySource(float[] samples, bool loop = false, int rate = Rate, int channels = 1)
        {
            this.samples = samples;
            this.loop = loop;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Reads { get; private set; }

        public int Read(Span<float> buffer)
        {
            Reads++;
            int written = 0;
            while (written < buffer.Length)
            {
                if (position >= samples.Length)
                {
                    if (!loop)
                    {
                        break;
                    }
                    position = 0;
                }
                int count = Math.Min(buffer.Length - written, samples.Length - position);
                samples.AsSpan(position, count).CopyTo(buffer.Slice(written));
                written += count;
                position += count;
            }
            return written;
        }
    }
}
