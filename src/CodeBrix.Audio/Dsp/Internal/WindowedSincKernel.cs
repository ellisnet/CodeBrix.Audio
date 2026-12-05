using System;

namespace CodeBrix.Audio.Dsp.Internal;

/// <summary>
/// A Kaiser-windowed sinc interpolation kernel: the higher-quality, higher-cost alternative to
/// <see cref="CatmullRom"/> for reading a sampled signal at fractional positions.
/// </summary>
/// <remarks>
/// <para>
/// The kernel is a low-pass filter evaluated at the read position. Its cutoff sits just below the
/// source's Nyquist frequency when reading at or below the source rate, and moves down in
/// proportion when reading faster (<c>step &gt; 1</c>, a transposition up) so that content which
/// would land above the output's Nyquist frequency is removed instead of folding back as
/// inharmonic whistles. The kernel widens as the cutoff falls, up to <see cref="MaxStretch"/>
/// times; beyond that step the cutoff stops falling and some folding returns.
/// </para>
/// <para>
/// One immutable table is shared by every caller (<see cref="Shared"/>), so it is safe from any
/// thread and computing weights allocates nothing. Callers gather the taps themselves from their
/// own storage - a flat buffer, a looped region, a circular delay line - using the offsets
/// <see cref="ComputeWeights"/> reports. The weights are normalised to sum to one, so a constant
/// signal passes at exactly unity gain.
/// </para>
/// </remarks>
internal sealed class WindowedSincKernel
{
    /// <summary>Zero crossings of the sinc on each side of the centre at full bandwidth.</summary>
    public const int HalfWidth = 32;

    /// <summary>How far (as a factor) the kernel may widen to keep anti-aliasing at high read steps.</summary>
    public const int MaxStretch = 4;

    /// <summary>The cutoff as a fraction of the source's Nyquist frequency, at read steps up to 1.</summary>
    public const double Bandwidth = 0.92;

    /// <summary>Enough room for the weights of the widest kernel; size a weight buffer with this.</summary>
    public const int MaxTaps = 2 * (int)(HalfWidth * MaxStretch / Bandwidth + 2);

    private const double KaiserBeta = 8.5;
    private const int TableResolution = 512;

    private static readonly Lazy<WindowedSincKernel> SharedInstance =
        new Lazy<WindowedSincKernel>(() => new WindowedSincKernel());

    // table[i] = K(i / TableResolution), K(u) = sinc(u) * kaiser(u / HalfWidth), for 0 <= u <= HalfWidth;
    // two trailing zeros so a lookup at the very edge can read its right-hand neighbour.
    private readonly float[] table;

    private WindowedSincKernel()
    {
        int length = HalfWidth * TableResolution + 1;
        table = new float[length + 2];
        double denominator = BesselI0(KaiserBeta);

        for (int i = 0; i < length; i++)
        {
            double u = (double)i / TableResolution;
            double sinc = i == 0 ? 1.0 : Math.Sin(Math.PI * u) / (Math.PI * u);
            double ratio = u / HalfWidth;
            double window = BesselI0(KaiserBeta * Math.Sqrt(Math.Max(0.0, 1.0 - ratio * ratio))) / denominator;
            table[i] = (float)(sinc * window);
        }
    }

    /// <summary>The one table, built on first use and shared by every caller.</summary>
    public static WindowedSincKernel Shared => SharedInstance.Value;

    /// <summary>
    /// The cutoff, as a fraction of the source's Nyquist frequency, for a given read step.
    /// </summary>
    /// <param name="step">Source samples advanced per output sample (1 = same rate).</param>
    /// <returns>The cutoff.</returns>
    public static double CutoffFor(double step)
    {
        double stretch = Math.Clamp(step, 1.0, MaxStretch);
        return Bandwidth / stretch;
    }

    /// <summary>
    /// Computes the interpolation weights for a read at <c>k + fraction</c>, where <c>k</c> is the
    /// caller's integer sample index.
    /// </summary>
    /// <param name="fraction">The fractional part of the read position, in [0, 1).</param>
    /// <param name="cutoff">The cutoff from <see cref="CutoffFor"/>.</param>
    /// <param name="weights">Receives the weights; at least <see cref="MaxTaps"/> long.</param>
    /// <param name="firstOffset">
    /// The offset from <c>k</c> of the sample the first weight applies to; weight <c>i</c> applies to
    /// sample <c>k + firstOffset + i</c>.
    /// </param>
    /// <returns>The number of weights written.</returns>
    public int ComputeWeights(double fraction, double cutoff, Span<float> weights, out int firstOffset)
    {
        int reach = (int)Math.Ceiling(HalfWidth / cutoff);
        int count = 2 * reach;
        firstOffset = 1 - reach;

        double sum = 0.0;
        double scaledResolution = cutoff * TableResolution;
        double tableEnd = HalfWidth * TableResolution;

        for (int i = 0; i < count; i++)
        {
            double distance = Math.Abs(firstOffset + i - fraction);
            double position = distance * scaledResolution;
            float weight;

            if (position >= tableEnd)
            {
                weight = 0f;
            }
            else
            {
                int index = (int)position;
                float blend = (float)(position - index);
                weight = table[index] + (table[index + 1] - table[index]) * blend;
            }

            weights[i] = weight;
            sum += weight;
        }

        float normalise = sum != 0.0 ? (float)(1.0 / sum) : 0f;
        for (int i = 0; i < count; i++)
        {
            weights[i] *= normalise;
        }

        return count;
    }

    // Modified Bessel function of the first kind, order zero, by its power series (converges fast
    // for the arguments a Kaiser window uses).
    private static double BesselI0(double x)
    {
        double sum = 1.0;
        double term = 1.0;
        double quarterSquare = x * x / 4.0;

        for (int k = 1; k < 64; k++)
        {
            term *= quarterSquare / ((double)k * k);
            sum += term;
            if (term < sum * 1e-17)
            {
                break;
            }
        }

        return sum;
    }
}
