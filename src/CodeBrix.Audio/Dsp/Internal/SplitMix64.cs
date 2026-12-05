namespace CodeBrix.Audio.Dsp.Internal;

/// <summary>
/// A small, fast, seeded random number generator (SplitMix64) for audio work that must be
/// reproducible: the same seed always gives the same sequence, on every machine and runtime.
/// </summary>
/// <remarks>
/// <para>
/// It is a mutable struct: copy it and the copy continues the same sequence independently. Hold it
/// in a field and call it through that field (never through a readonly field or a property, which
/// would advance a temporary copy and repeat the same number for ever).
/// </para>
/// <para>
/// The seed is mixed with the golden-ratio increment before the first step, so seed 0 is as good as
/// any other. Not thread-safe: a generator belongs to one thread at a time, or its owner locks.
/// Not for cryptography.
/// </para>
/// </remarks>
internal struct SplitMix64
{
    private const ulong GoldenGamma = 0x9E37_79B9_7F4A_7C15UL;

    private ulong state;

    /// <summary>Creates a generator from a seed.</summary>
    /// <param name="seed">The seed; equal seeds give equal sequences.</param>
    public SplitMix64(ulong seed)
    {
        state = seed ^ GoldenGamma;
    }

    /// <summary>The next 64 uniformly distributed random bits.</summary>
    /// <returns>The number.</returns>
    public ulong NextUInt64()
    {
        unchecked
        {
            state += GoldenGamma;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return z ^ (z >> 31);
        }
    }

    /// <summary>Uniform in [0, 1), with 53 bits of resolution.</summary>
    /// <returns>The number.</returns>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Uniform in [<paramref name="low"/>, <paramref name="high"/>).</summary>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest value (excluded unless equal to <paramref name="low"/>).</param>
    /// <returns>The number; exactly <paramref name="low"/> when the two are equal.</returns>
    public double NextDouble(double low, double high) => low + (high - low) * NextDouble();

    /// <summary>Uniform in [0, 1), with 24 bits of resolution (every value exactly representable).</summary>
    /// <returns>The number.</returns>
    public float NextSingle() => (NextUInt64() >> 40) * (1f / (1UL << 24));

    /// <summary>Uniform in [-1, 1).</summary>
    /// <returns>The number.</returns>
    public float NextBipolar() => NextSingle() * 2f - 1f;

    /// <summary>An integer in [<paramref name="low"/>, <paramref name="high"/>], both included.</summary>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest value (included); must not be below <paramref name="low"/>.</param>
    /// <returns>The number.</returns>
    public int NextInt32(int low, int high)
    {
        ulong span = (ulong)((long)high - low) + 1UL;
        return (int)(low + (long)(NextUInt64() % span));
    }
}
