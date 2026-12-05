using System;
using SilverAssertions;

namespace CodeBrix.Audio.Engine.Tests.Frozen;

/// <summary>
/// The inputs the bit-identity fences feed both a frozen copy and the live type, and the one assertion
/// they all end in.
/// </summary>
/// <remarks>
/// The fences compare two implementations on the SAME machine, so the inputs only have to be identical
/// within one run; they are still built from seeded generators so a failure reproduces.
/// </remarks>
internal static class FenceSignals
{
    /// <summary>The kinds of input every fence runs.</summary>
    public static readonly string[] Kinds = ["impulse", "noise", "music"];

    /// <summary>Builds one of the <see cref="Kinds"/>.</summary>
    /// <param name="kind">"impulse", "noise" or "music".</param>
    /// <param name="length">How many samples.</param>
    /// <param name="sampleRate">The rate the signal is meant for, in Hz.</param>
    /// <param name="seed">The seed for anything random.</param>
    /// <returns>The samples.</returns>
    public static float[] Make(string kind, int length, int sampleRate, int seed = 1234)
    {
        return kind switch
        {
            "impulse" => Impulse(length),
            "noise" => Noise(length, seed),
            "music" => Music(length, sampleRate, seed),
            _ => throw new ArgumentException("unknown signal kind " + kind, nameof(kind)),
        };
    }

    /// <summary>A full-scale first sample, then a second, softer one a little later, then silence.</summary>
    /// <param name="length">How many samples.</param>
    /// <returns>The samples.</returns>
    public static float[] Impulse(int length)
    {
        var samples = new float[length];
        samples[0] = 1f;

        if (length > 3001)
        {
            samples[3001] = -0.5f;
        }

        return samples;
    }

    /// <summary>Seeded white noise at about -6 dBFS peak.</summary>
    /// <param name="length">How many samples.</param>
    /// <param name="seed">The seed.</param>
    /// <returns>The samples.</returns>
    public static float[] Noise(int length, int seed)
    {
        var random = new Random(seed);
        var samples = new float[length];

        for (var i = 0; i < length; i++)
        {
            samples[i] = (float)((random.NextDouble() * 2.0 - 1.0) * 0.5);
        }

        return samples;
    }

    /// <summary>
    /// Something shaped like music: plucked harmonic notes that change every fifth of a second, chords
    /// now and then, gaps of silence, and a little seeded noise under it.
    /// </summary>
    /// <param name="length">How many samples.</param>
    /// <param name="sampleRate">The rate, in Hz.</param>
    /// <param name="seed">The seed.</param>
    /// <returns>The samples.</returns>
    public static float[] Music(int length, int sampleRate, int seed)
    {
        var random = new Random(seed);
        var samples = new float[length];
        var noteLength = Math.Max(1, sampleRate / 5);
        double[] scale = [220.0, 246.94, 277.18, 293.66, 329.63, 369.99, 415.30, 440.0];

        for (var start = 0; start < length; start += noteLength)
        {
            if (random.Next(6) == 0)
            {
                continue; // a rest
            }

            var voices = random.Next(3) == 0 ? 3 : 1;

            for (var voice = 0; voice < voices; voice++)
            {
                var frequency = scale[random.Next(scale.Length)] * (voice + 1);
                var level = 0.3 / voices;

                for (var i = 0; i < noteLength && start + i < length; i++)
                {
                    var t = (double)i / sampleRate;
                    var envelope = Math.Exp(-t * 6.0);
                    var tone = Math.Sin(2.0 * Math.PI * frequency * t)
                        + 0.5 * Math.Sin(4.0 * Math.PI * frequency * t)
                        + 0.25 * Math.Sin(6.0 * Math.PI * frequency * t);
                    samples[start + i] += (float)(level * envelope * tone);
                }
            }
        }

        for (var i = 0; i < length; i++)
        {
            samples[i] += (float)((random.NextDouble() - 0.5) * 0.002);
        }

        return samples;
    }

    /// <summary>
    /// Demands that two renders are the same bits, sample for sample - not merely equal as numbers, so a
    /// negative zero standing in for a positive one fails too.
    /// </summary>
    /// <param name="actual">What the live type rendered.</param>
    /// <param name="expected">What the frozen copy rendered.</param>
    /// <param name="what">What is being compared, for the failure message.</param>
    public static void ShouldBeBitIdentical(float[] actual, float[] expected, string what)
    {
        actual.Length.Should().Be(expected.Length, "{0} must render the same number of samples", what);

        var first = -1;
        for (var i = 0; i < expected.Length; i++)
        {
            if (BitConverter.SingleToInt32Bits(actual[i]) != BitConverter.SingleToInt32Bits(expected[i]))
            {
                first = i;
                break;
            }
        }

        var detail = first < 0
            ? string.Empty
            : $" (first difference at {first}: live {actual[first]:R}, frozen {expected[first]:R})";

        first.Should().Be(-1, "{0} must render exactly the frozen copy's bits{1}", what, detail);
    }
}
