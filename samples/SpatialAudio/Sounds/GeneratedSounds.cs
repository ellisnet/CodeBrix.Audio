using System;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio.Sounds;

/// <summary>
/// The sounds the scenes play when the user gives no file: made here, in code, from fixed seeds,
/// so the sample carries no audio and every run makes the same sounds.
/// </summary>
/// <remarks>
/// All of them are recorded at 44.1 kHz on purpose: the sample's output runs at 48 kHz unless told
/// otherwise, so every play also exercises the player's sample-rate compensation.
/// </remarks>
internal static class GeneratedSounds
{
    /// <summary>The rate the generated sounds are recorded at.</summary>
    public const int SampleRate = 44100;

    /// <summary>The fundamental of <see cref="BrightTone"/>: 100 samples per period at 44.1 kHz, so whole periods loop seamlessly.</summary>
    public const double BrightToneFrequency = 441.0;

    /// <summary>
    /// A footstep on a gravelly path: a low heel thump with a falling pitch, and two bursts of
    /// filtered noise (heel, then toe) for the crunch. About a quarter of a second, mono.
    /// </summary>
    public static SampleBuffer Footstep()
    {
        int frames = (int)(SampleRate * 0.26);
        var samples = new float[frames];
        var random = new Random(1201);
        double phase = 0.0;
        double low = 0.0, lowSlow = 0.0;
        double lowCoefficient = 1.0 - Math.Exp(-2.0 * Math.PI * 3200.0 / SampleRate);
        double slowCoefficient = 1.0 - Math.Exp(-2.0 * Math.PI * 180.0 / SampleRate);

        for (int n = 0; n < frames; n++)
        {
            double t = (double)n / SampleRate;

            double frequency = 55.0 + 75.0 * Math.Exp(-t / 0.018);
            phase += 2.0 * Math.PI * frequency / SampleRate;
            double thump = Math.Sin(phase) * Attack(t, 0.002) * Math.Exp(-t / 0.04);

            // Band-limited noise: a low-pass, minus a slower low-pass (so roughly 180 Hz - 3.2 kHz).
            double white = random.NextDouble() * 2.0 - 1.0;
            low += lowCoefficient * (white - low);
            lowSlow += slowCoefficient * (low - lowSlow);
            double band = low - lowSlow;

            double heel = Attack(t, 0.0015) * Math.Exp(-t / 0.045);
            double toeTime = t - 0.055;
            double toe = toeTime < 0.0 ? 0.0 : 0.6 * Attack(toeTime, 0.002) * Math.Exp(-toeTime / 0.05);

            samples[n] = (float)(0.55 * thump + 1.6 * band * (heel + toe));
        }

        FadeOut(samples, 1, (int)(SampleRate * 0.02));
        Normalise(samples, 0.8f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    /// <summary>
    /// A plucked string at A3 (220 Hz), by the Karplus-Strong method: a burst of noise recirculated
    /// through a delay one period long with a gentle averaging filter. About 1.4 seconds, mono.
    /// </summary>
    public static SampleBuffer Pluck()
    {
        const double frequency = 220.0;
        int frames = (int)(SampleRate * 1.4);
        int period = (int)Math.Round(SampleRate / frequency);
        var samples = new float[frames];
        var random = new Random(2203);

        for (int n = 0; n < frames; n++)
        {
            if (n < period)
            {
                samples[n] = (float)(random.NextDouble() * 2.0 - 1.0);
            }
            else
            {
                float older = n - period - 1 >= 0 ? samples[n - period - 1] : 0f;
                samples[n] = 0.4985f * (samples[n - period] + older);
            }
        }

        // Soften the very first period (pure noise) so the attack is a pluck rather than a hiss.
        for (int n = 0; n < period; n++)
        {
            samples[n] *= (float)n / period;
        }

        FadeOut(samples, 1, (int)(SampleRate * 0.08));
        Normalise(samples, 0.8f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    /// <summary>
    /// A bright, buzzy tone: a band-limited sawtooth at 441 Hz with every harmonic up to 20 kHz, one
    /// second long and made of whole periods, so the whole buffer loops without a seam. The bright
    /// top end is what makes the difference between interpolation modes audible when it is
    /// transposed up.
    /// </summary>
    public static SampleBuffer BrightTone()
    {
        int frames = SampleRate; // 441 whole periods
        int harmonics = (int)(20000.0 / BrightToneFrequency);
        var samples = new float[frames];

        for (int n = 0; n < frames; n++)
        {
            double sum = 0.0;
            double phase = 2.0 * Math.PI * BrightToneFrequency * n / SampleRate;
            for (int k = 1; k <= harmonics; k++)
            {
                sum += Math.Sin(k * phase) / k;
            }
            samples[n] = (float)sum;
        }

        Normalise(samples, 0.5f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    /// <summary>
    /// Bird-like chirps: three quick rising whistles (2.4 to 4.2 kHz) and a pause, two seconds that
    /// loop. High, short and repeated - the easiest kind of sound to place by ear. Mono.
    /// </summary>
    public static SampleBuffer Chirps()
    {
        int frames = SampleRate * 2;
        var samples = new float[frames];
        double[] starts = [0.05, 0.22, 0.39];
        foreach (double start in starts)
        {
            int first = (int)(start * SampleRate);
            int length = (int)(0.09 * SampleRate);
            double phase = 0.0;
            for (int n = 0; n < length; n++)
            {
                double t = (double)n / length;
                double frequency = 2400.0 + 1800.0 * t * t;
                phase += 2.0 * Math.PI * frequency / SampleRate;
                double envelope = Math.Sin(Math.PI * t);
                samples[first + n] += (float)(envelope * envelope * (Math.Sin(phase) + 0.25 * Math.Sin(2.0 * phase)));
            }
        }

        Normalise(samples, 0.7f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    /// <summary>
    /// A rattle: short bursts of broadband noise, four a second, alternately brighter and darker,
    /// one second that loops. Broadband clicks carry every cue a head gives, so this is the sound
    /// for hearing direction, distance and dulling. Mono.
    /// </summary>
    public static SampleBuffer Rattle()
    {
        int frames = SampleRate;
        var samples = new float[frames];
        var random = new Random(3307);
        for (int burst = 0; burst < 4; burst++)
        {
            int first = burst * frames / 4;
            int length = (int)(0.045 * SampleRate);
            double smooth = 0.0;
            double coefficient = burst % 2 == 0 ? 1.0 : 0.35;
            for (int n = 0; n < length; n++)
            {
                double t = (double)n / SampleRate;
                double white = random.NextDouble() * 2.0 - 1.0;
                smooth += coefficient * (white - smooth);
                samples[first + n] = (float)(smooth * Attack(t, 0.001) * Math.Exp(-t / 0.012));
            }
        }

        Normalise(samples, 0.8f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    /// <summary>
    /// An engine: a 90 Hz buzz rich in harmonics, its firing pulsing fifteen times a second, with a
    /// rough breath of noise - one second (whole periods of both) that loops without a seam. Steady
    /// and harmonic, so a Doppler shift is heard plainly. Mono.
    /// </summary>
    public static SampleBuffer Engine()
    {
        const double frequency = 90.0; // 490 samples per period at 44.1 kHz
        int frames = SampleRate;
        var samples = new float[frames];
        var random = new Random(4409);
        double low = 0.0;
        double lowCoefficient = 1.0 - Math.Exp(-2.0 * Math.PI * 1500.0 / SampleRate);
        for (int n = 0; n < frames; n++)
        {
            double phase = 2.0 * Math.PI * frequency * n / SampleRate;
            double buzz = 0.0;
            for (int k = 1; k <= 40; k++)
            {
                buzz += Math.Sin(k * phase) / Math.Pow(k, 1.2);
            }
            double pulse = 0.75 + 0.25 * Math.Sin(2.0 * Math.PI * 15.0 * n / SampleRate);
            low += lowCoefficient * ((random.NextDouble() * 2.0 - 1.0) - low);
            samples[n] = (float)(buzz * pulse + 1.5 * low * pulse);
        }

        Normalise(samples, 0.6f);
        return SampleBuffer.FromSamples(samples, SampleRate);
    }

    private static double Attack(double t, double seconds) => t >= seconds ? 1.0 : t / seconds;

    private static void FadeOut(float[] samples, int channels, int frames)
    {
        int total = samples.Length / channels;
        frames = Math.Min(frames, total);
        for (int i = 0; i < frames; i++)
        {
            float gain = (float)i / frames;
            int frame = total - 1 - i;
            for (int c = 0; c < channels; c++)
            {
                samples[frame * channels + c] *= gain;
            }
        }
    }

    /// <summary>One <see cref="Footstep"/> followed by silence, so a looping play walks at a pace.</summary>
    /// <param name="seconds">The time from one step to the next, at least 0.3 s.</param>
    /// <returns>The step and its silence.</returns>
    public static SampleBuffer FootstepEvery(double seconds)
    {
        var step = Footstep().Samples.Span;
        var output = new float[(int)(SampleRate * Math.Max(0.3, seconds))];
        step.Slice(0, Math.Min(step.Length, output.Length)).CopyTo(output);
        return SampleBuffer.FromSamples(output, SampleRate);
    }

    /// <summary>
    /// The dry phrase the acoustic-location scenes play: a plucked string rising A3, E4, A4 (the A3
    /// pluck replayed faster), two footsteps and a burst of chirps - short, percussive sounds with gaps
    /// between them, so a room's reflections and tail are easy to hear. Followed by silence up to
    /// <paramref name="seconds"/>, so a looping play leaves room for the tail. Mono.
    /// </summary>
    /// <param name="seconds">The whole length, at least 2.6 seconds.</param>
    /// <returns>The phrase.</returns>
    public static SampleBuffer Phrase(double seconds = 2.6)
    {
        int frames = (int)(SampleRate * Math.Max(2.6, seconds));
        var output = new float[frames];
        var pluck = Pluck().Samples.Span.ToArray();
        var step = Footstep().Samples.Span.ToArray();
        var chirps = Chirps().Samples.Span.ToArray();

        Place(output, Resampled(pluck, 1.0, 0.6), 0.0);
        Place(output, Resampled(pluck, 1.4983, 0.6), 0.35);
        Place(output, Resampled(pluck, 2.0, 0.6), 0.7);
        Place(output, step, 1.25);
        Place(output, step, 1.6);
        Place(output, Resampled(chirps, 1.0, 0.45), 1.95);
        FadeOut(output, 1, (int)(SampleRate * 0.01));
        Normalise(output, 0.8f);
        return SampleBuffer.FromSamples(output, SampleRate);
    }

    // The first `seconds` of a sound played `ratio` times faster (linear interpolation).
    private static float[] Resampled(float[] source, double ratio, double seconds)
    {
        int frames = Math.Min((int)(SampleRate * seconds), (int)((source.Length - 1) / ratio));
        var result = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            double position = i * ratio;
            int index = (int)position;
            double fraction = position - index;
            result[i] = (float)(source[index] + (source[index + 1] - source[index]) * fraction);
        }

        FadeOut(result, 1, Math.Min(frames, (int)(SampleRate * 0.03)));
        return result;
    }

    private static void Place(float[] output, float[] sound, double atSeconds)
    {
        int start = (int)(atSeconds * SampleRate);
        for (int i = 0; i < sound.Length && start + i < output.Length; i++)
        {
            output[start + i] += sound[i];
        }
    }

    private static void Normalise(float[] samples, float peak)
    {
        float max = 0f;
        foreach (var value in samples)
        {
            max = Math.Max(max, Math.Abs(value));
        }
        if (max <= 0f)
        {
            return;
        }

        float scale = peak / max;
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] *= scale;
        }
    }
}
