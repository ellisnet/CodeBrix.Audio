using System;
using CodeBrix.Audio.Dsp.Internal;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// Random variation of pitch, level and start point for repeated plays of the same recording,
/// drawn from a seeded generator so that the result is reproducible.
/// </summary>
/// <remarks>
/// <para>
/// Identical repeats of a footstep or an impact sound mechanical; a few cents of pitch, a decibel
/// or two of level and a few milliseconds of start point, different every time, do not. Give a
/// variation to <see cref="SamplePlaybackOptions.Variation"/>: every play started with those
/// options draws one pitch, one gain and one start offset from it, uniformly within the ranges,
/// and combines them with the options' own rate, gain and start offset.
/// </para>
/// <para>
/// The draws come from a SplitMix64 generator seeded by <see cref="Seed"/>: the same seed and the
/// same sequence of plays give exactly the same output, on any machine, which is what makes a
/// varied render testable. <see cref="Reset"/> starts the sequence again. Drawing is thread-safe
/// (it takes a short lock on the calling control thread; the audio thread never touches it).
/// </para>
/// <code>
/// var variation = new PlaybackVariation(seed: 7) { MinPitchCents = -60, MaxPitchCents = 60, MinGainDb = -3 };
/// var options = new SamplePlaybackOptions { Variation = variation };
/// pool.Play(footstep, options);   // a slightly different footstep every time
/// </code>
/// </remarks>
public sealed class PlaybackVariation
{
    private readonly object gate = new object();
    private SplitMix64 generator;

    /// <summary>Creates a variation whose draws follow from a seed.</summary>
    /// <param name="seed">The seed; equal seeds give equal draws.</param>
    public PlaybackVariation(ulong seed)
    {
        Seed = seed;
        generator = new SplitMix64(seed);
    }

    /// <summary>Gets the seed the draws follow from.</summary>
    public ulong Seed { get; }

    /// <summary>Gets or sets the lowest pitch offset, in cents (default 0).</summary>
    public double MinPitchCents { get; set; }

    /// <summary>Gets or sets the highest pitch offset, in cents (default 0).</summary>
    public double MaxPitchCents { get; set; }

    /// <summary>Gets or sets the lowest level offset, in decibels (default 0).</summary>
    public double MinGainDb { get; set; }

    /// <summary>Gets or sets the highest level offset, in decibels (default 0).</summary>
    public double MaxGainDb { get; set; }

    /// <summary>Gets or sets the smallest extra start offset into the recording, in seconds (default 0).</summary>
    public double MinStartOffsetSeconds { get; set; }

    /// <summary>Gets or sets the largest extra start offset into the recording, in seconds (default 0).</summary>
    public double MaxStartOffsetSeconds { get; set; }

    /// <summary>Starts the sequence of draws again from <see cref="Seed"/>.</summary>
    public void Reset()
    {
        lock (gate)
        {
            generator = new SplitMix64(Seed);
        }
    }

    /// <summary>
    /// Draws one play's pitch, level and start offset. Each value is uniform within its range;
    /// three numbers are drawn every time, whatever the ranges, so changing one range never shifts
    /// the others' sequence.
    /// </summary>
    /// <returns>The draw.</returns>
    /// <exception cref="InvalidOperationException">A range's minimum is above its maximum, or a value is not finite.</exception>
    internal VariationDraw Draw()
    {
        double minPitch = MinPitchCents, maxPitch = MaxPitchCents;
        double minGain = MinGainDb, maxGain = MaxGainDb;
        double minOffset = MinStartOffsetSeconds, maxOffset = MaxStartOffsetSeconds;

        CheckRange(minPitch, maxPitch, nameof(MinPitchCents), nameof(MaxPitchCents));
        CheckRange(minGain, maxGain, nameof(MinGainDb), nameof(MaxGainDb));
        CheckRange(minOffset, maxOffset, nameof(MinStartOffsetSeconds), nameof(MaxStartOffsetSeconds));
        if (minOffset < 0.0)
        {
            throw new InvalidOperationException($"{nameof(MinStartOffsetSeconds)} must not be negative.");
        }

        double pitchUnit, gainUnit, offsetUnit;
        lock (gate)
        {
            pitchUnit = generator.NextDouble();
            gainUnit = generator.NextDouble();
            offsetUnit = generator.NextDouble();
        }

        return new VariationDraw(
            minPitch + (maxPitch - minPitch) * pitchUnit,
            minGain + (maxGain - minGain) * gainUnit,
            minOffset + (maxOffset - minOffset) * offsetUnit);
    }

    private static void CheckRange(double min, double max, string minName, string maxName)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max))
        {
            throw new InvalidOperationException($"{minName} and {maxName} must be finite numbers.");
        }
        if (min > max)
        {
            throw new InvalidOperationException($"{minName} ({min}) is above {maxName} ({max}).");
        }
    }
}
