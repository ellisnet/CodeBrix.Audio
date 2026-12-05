using System;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio.Sounds;

/// <summary>
/// Test material for the heard-from-inside locations, made in code like <see cref="GeneratedSounds"/>:
/// sounds with plenty of BOTH lows and highs, so a barrier's cut is plain - speech-like syllables
/// (a buzzy voice through vowel resonances, hissy consonants), a drum pattern (kick, snare, hi-hat),
/// and a two-second sampler of all of them for the dry-then-inside comparison.
/// </summary>
/// <remarks>
/// The "speech" is not speech: a pulse train at a speaking pitch through three resonances per vowel (round
/// figures chosen here), with noise bursts for s, sh, t and k. It carries the spectrum and rhythm of a
/// voice, which is what a wall or a blanket acts on. Every sound is mono at 44.1 kHz.
/// </remarks>
internal static class HeardInsideSounds
{
    private const int Rate = GeneratedSounds.SampleRate;

    // Vowel resonances, Hz (round figures chosen here, roughly an adult voice).
    private static readonly double[][] Vowels =
    [
        [750, 1200, 2600], // a
        [500, 1900, 2600], // e
        [300, 2300, 3000], // i
        [550, 900, 2500],  // o
        [320, 800, 2300],  // u
    ];

    /// <summary>
    /// Speech-like syllables, about 2.6 seconds: "sa-ti-ko, shu-me-ta-ki" at a speaking pitch that
    /// rises and falls, with a pause between the two phrases.
    /// </summary>
    /// <returns>The sound.</returns>
    public static SampleBuffer Speech()
    {
        var output = new float[(int)(Rate * 2.6)];
        var random = new Random(5501);
        // (start s, consonant, vowel, length s, pitch Hz)
        (double At, char Consonant, int Vowel, double Length, double Pitch)[] syllables =
        [
            (0.05, 's', 0, 0.20, 130), (0.33, 't', 2, 0.16, 145), (0.56, 'k', 3, 0.26, 120),
            (1.25, 'h', 4, 0.18, 140), (1.50, 'm', 1, 0.16, 150), (1.72, 't', 0, 0.18, 135), (1.96, 'k', 2, 0.24, 115),
        ];
        foreach (var s in syllables)
        {
            Syllable(output, random, s.At, s.Consonant, Vowels[s.Vowel], s.Length, s.Pitch);
        }

        Normalise(output, 0.8f);
        return SampleBuffer.FromSamples(output, Rate);
    }

    /// <summary>
    /// A drum pattern, about 2.6 seconds: kick, hi-hat and snare on a steady beat (two bars at 92 beats
    /// a minute, hi-hats on the eighths) - lows from the kick, highs from the hats, both from the snare.
    /// </summary>
    /// <returns>The sound.</returns>
    public static SampleBuffer Drums()
    {
        var output = new float[(int)(Rate * 2.6)];
        var random = new Random(6607);
        const double eighth = 60.0 / 92.0 / 2.0;
        for (int i = 0; i < 8; i++)
        {
            double at = 0.02 + i * eighth;
            Hat(output, random, at, i % 2 == 0 ? 0.35 : 0.22);
            if (i % 4 == 0)
            {
                Kick(output, at, 1.0);
            }

            if (i % 4 == 2)
            {
                Snare(output, random, at, 0.8);
            }
        }

        Kick(output, 0.02 + 7.5 * eighth, 0.7);
        Normalise(output, 0.8f);
        return SampleBuffer.FromSamples(output, Rate);
    }

    /// <summary>
    /// A two-second SAMPLER of everything: a kick and hat, a snare, two syllables, a rising pluck and a
    /// burst of chirps - the phrase each heard-from-inside render plays dry first and then inside.
    /// </summary>
    /// <returns>The sound.</returns>
    public static SampleBuffer Sampler()
    {
        var output = new float[Rate * 2];
        var random = new Random(7703);
        Kick(output, 0.02, 1.0);
        Hat(output, random, 0.02, 0.35);
        Hat(output, random, 0.18, 0.25);
        Snare(output, random, 0.34, 0.8);
        Syllable(output, random, 0.55, 'h', Vowels[0], 0.2, 135);
        Syllable(output, random, 0.82, 't', Vowels[2], 0.2, 150);
        var pluck = GeneratedSounds.Pluck().Samples.Span.ToArray();
        Add(output, pluck, 1.15, 0.45, 1.0, 0.5f);
        Add(output, pluck, 1.32, 0.45, 2.0, 0.5f);
        var chirps = GeneratedSounds.Chirps().Samples.Span.ToArray();
        Add(output, chirps, 1.5, 0.45, 1.0, 0.45f);
        FadeOut(output, (int)(Rate * 0.01));
        Normalise(output, 0.8f);
        return SampleBuffer.FromSamples(output, Rate);
    }

    /// <summary>
    /// Everything in turn, about 11 seconds: the <see cref="Sampler"/>, then the broadband phrase of the
    /// other location scenes, the speech-like syllables and the drum pattern, with short pauses.
    /// </summary>
    /// <returns>The sound.</returns>
    public static SampleBuffer Material()
    {
        var parts = new[]
        {
            Sampler().Samples.Span.ToArray(),
            GeneratedSounds.Phrase().Samples.Span.ToArray(),
            Speech().Samples.Span.ToArray(),
            Drums().Samples.Span.ToArray(),
        };
        int gap = (int)(Rate * 0.4);
        int total = 0;
        foreach (var part in parts)
        {
            total += part.Length + gap;
        }

        var output = new float[total];
        int at = 0;
        foreach (var part in parts)
        {
            part.CopyTo(output, at);
            at += part.Length + gap;
        }

        return SampleBuffer.FromSamples(output, Rate);
    }

    private static void Syllable(float[] output, Random random, double at, char consonant, double[] formants, double length, double pitch)
    {
        int start = (int)(at * Rate);
        double vowelAt = 0.0;

        // The consonant: hiss (s high, sh/h lower), a plosive burst (t bright, k darker), or a hum (m).
        if (consonant is 's' or 'h')
        {
            double centre = consonant == 's' ? 6500.0 : 3500.0;
            int frames = (int)(Rate * 0.09);
            Noise(output, random, start, frames, centre, 0.6, 0.35);
            vowelAt = 0.085;
        }
        else if (consonant is 't' or 'k')
        {
            double centre = consonant == 't' ? 4500.0 : 1800.0;
            Noise(output, random, start, (int)(Rate * 0.025), centre, 1.0, 0.55);
            vowelAt = 0.03;
        }
        else if (consonant == 'm')
        {
            Voice(output, start, (int)(Rate * 0.06), pitch, [250.0, 1000.0, 2200.0], 0.35);
            vowelAt = 0.06;
        }

        Voice(output, start + (int)(vowelAt * Rate), (int)(length * Rate), pitch, formants, 0.6);
    }

    // A voiced sound: a band-limited pulse train (harmonics to 5 kHz, falling 1/k) with a gently falling
    // pitch, through three two-pole resonances at the formants.
    private static void Voice(float[] output, int start, int frames, double pitch, double[] formants, double level)
    {
        var resonators = new double[formants.Length * 4]; // (y1, y2, b1, b2) per formant
        for (int f = 0; f < formants.Length; f++)
        {
            double r = Math.Exp(-Math.PI * (60.0 + 0.06 * formants[f]) / Rate);
            resonators[4 * f + 2] = 2.0 * r * Math.Cos(2.0 * Math.PI * formants[f] / Rate);
            resonators[4 * f + 3] = -r * r;
        }

        double phase = 0.0;
        for (int n = 0; n < frames && start + n < output.Length; n++)
        {
            double t = (double)n / frames;
            double f0 = pitch * (1.04 - 0.08 * t);
            phase += 2.0 * Math.PI * f0 / Rate;
            double source = 0.0;
            int harmonics = (int)(5000.0 / f0);
            for (int k = 1; k <= harmonics; k++)
            {
                source += Math.Sin(k * phase) / k;
            }

            double y = 0.0;
            for (int f = 0; f < formants.Length; f++)
            {
                double value = source + resonators[4 * f + 2] * resonators[4 * f] + resonators[4 * f + 3] * resonators[4 * f + 1];
                resonators[4 * f + 1] = resonators[4 * f];
                resonators[4 * f] = value;
                y += value * (f == 0 ? 1.0 : 0.6);
            }

            double envelope = Math.Min(1.0, t / 0.08) * Math.Min(1.0, (1.0 - t) / 0.15);
            output[start + n] += (float)(level * 0.01 * y * envelope);
        }
    }

    // Noise through a two-pole band-pass at a centre frequency, with an attack-decay envelope.
    private static void Noise(float[] output, Random random, int start, int frames, double centre, double decayShare, double level)
    {
        double r = Math.Exp(-Math.PI * centre * 0.5 / Rate);
        double b1 = 2.0 * r * Math.Cos(2.0 * Math.PI * centre / Rate);
        double b2 = -r * r;
        double y1 = 0.0, y2 = 0.0;
        for (int n = 0; n < frames && start + n < output.Length; n++)
        {
            double t = (double)n / frames;
            double white = random.NextDouble() * 2.0 - 1.0;
            double y = white + b1 * y1 + b2 * y2;
            y2 = y1;
            y1 = y;
            double envelope = Math.Min(1.0, t / 0.1) * Math.Exp(-t / Math.Max(0.05, decayShare * 0.4));
            output[start + n] += (float)(level * 0.15 * y * envelope);
        }
    }

    private static void Kick(float[] output, double at, double level)
    {
        int start = (int)(at * Rate);
        int frames = (int)(Rate * 0.35);
        double phase = 0.0;
        for (int n = 0; n < frames && start + n < output.Length; n++)
        {
            double t = (double)n / Rate;
            double frequency = 48.0 + 90.0 * Math.Exp(-t / 0.03);
            phase += 2.0 * Math.PI * frequency / Rate;
            double click = t < 0.004 ? (1.0 - t / 0.004) * 0.3 : 0.0;
            output[start + n] += (float)(level * (Math.Sin(phase) * Math.Exp(-t / 0.12) * Math.Min(1.0, t / 0.002) + click));
        }
    }

    private static void Snare(float[] output, Random random, double at, double level)
    {
        int start = (int)(at * Rate);
        int frames = (int)(Rate * 0.25);
        double phase = 0.0;
        double previous = 0.0;
        for (int n = 0; n < frames && start + n < output.Length; n++)
        {
            double t = (double)n / Rate;
            phase += 2.0 * Math.PI * 190.0 / Rate;
            double white = random.NextDouble() * 2.0 - 1.0;
            double bright = white - 0.7 * previous; // tilted towards the highs
            previous = white;
            double body = Math.Sin(phase) * Math.Exp(-t / 0.05);
            double rattle = bright * Math.Exp(-t / 0.07);
            output[start + n] += (float)(level * (0.6 * body + 0.5 * rattle) * Math.Min(1.0, t / 0.001));
        }
    }

    private static void Hat(float[] output, Random random, double at, double level)
    {
        int start = (int)(at * Rate);
        int frames = (int)(Rate * 0.06);
        double previous = 0.0;
        double previous2 = 0.0;
        for (int n = 0; n < frames && start + n < output.Length; n++)
        {
            double t = (double)n / Rate;
            double white = random.NextDouble() * 2.0 - 1.0;
            double high = white - 2.0 * previous + previous2; // a second difference: mostly above 8 kHz
            previous2 = previous;
            previous = white;
            output[start + n] += (float)(level * 0.3 * high * Math.Exp(-t / 0.015));
        }
    }

    // The first `seconds` of a sound, played `ratio` times faster, added at a time.
    private static void Add(float[] output, float[] sound, double at, double seconds, double ratio, float level)
    {
        int start = (int)(at * Rate);
        int frames = Math.Min((int)(Rate * seconds), (int)((sound.Length - 1) / ratio));
        int fade = Math.Min(frames, (int)(Rate * 0.03));
        for (int i = 0; i < frames && start + i < output.Length; i++)
        {
            double position = i * ratio;
            int index = (int)position;
            double fraction = position - index;
            double value = sound[index] + (sound[index + 1] - sound[index]) * fraction;
            double gain = i >= frames - fade ? (frames - i) / (double)fade : 1.0;
            output[start + i] += (float)(level * value * gain);
        }
    }

    private static void FadeOut(float[] samples, int frames)
    {
        frames = Math.Min(frames, samples.Length);
        for (int i = 0; i < frames; i++)
        {
            samples[samples.Length - 1 - i] *= (float)i / frames;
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
