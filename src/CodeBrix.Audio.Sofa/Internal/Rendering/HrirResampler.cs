using System;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// Offline band-limited resampling (and fractional delaying) of impulse responses: a
/// Kaiser-windowed sinc low-pass evaluated at the exact position of every output sample. When
/// the two rates are whole numbers with a small enough ratio, the coefficients of every phase are
/// computed once and reused (a polyphase filter bank); otherwise each output sample's kernel is
/// read from the finely tabulated window. Quality is chosen over speed: it runs once per model
/// and output rate, on a control thread.
/// </summary>
/// <remarks>
/// <para>
/// The low-pass is centred so that its stop band starts at the lower Nyquist frequency:
/// 48 zero crossings each side and a Kaiser beta of 10.06 (about 100 dB stop-band attenuation)
/// give a transition band of 0.1335 times the cut-off; the cut-off (the -6 dB point) is
/// <c>min(fsIn, fsOut) / 2 / 1.0667</c>, so at 48 kHz the pass band reaches about 21 kHz and the
/// stop band starts at 24 kHz. The kernel is scaled for unity gain in the pass band (each output
/// sample's coefficients are normalised to sum to one), so a resampled SIGNAL keeps its
/// amplitude and its delays scale with time, not with samples. (An impulse response used as a
/// filter must also be multiplied by <c>fsIn / fsOut</c> to keep its frequency response; the
/// caller does that.)
/// </para>
/// <para>
/// Output frame <c>m</c> is the input signal at time <c>(m - lead) / fsOut - delay / fsIn</c>:
/// <c>lead</c> output frames before time zero hold the low-pass's pre-ringing of the first input
/// samples.
/// </para>
/// </remarks>
internal sealed class HrirResampler
{
    internal const int ZeroCrossings = 48;
    internal const double Beta = 10.06;
    private const double StopbandAttenuationDb = 100.0;
    private const int MaxPhases = 8192;

    private static readonly WindowedSinc Kernel = new WindowedSinc(ZeroCrossings, Beta, 2048);

    private readonly double _ratio;
    private readonly double _r;
    private readonly int _halfTaps;
    private readonly long _a;
    private readonly long _b;
    private readonly double[] _phases;

    /// <summary>Plans a conversion.</summary>
    /// <param name="inRate">The input rate, Hz.</param>
    /// <param name="outRate">The output rate, Hz.</param>
    internal HrirResampler(double inRate, double outRate)
    {
        if (!(inRate > 0) || !(outRate > 0) || double.IsInfinity(inRate) || double.IsInfinity(outRate))
        {
            throw new ArgumentOutOfRangeException(nameof(inRate), "Sample rates must be positive and finite.");
        }
        InRate = inRate;
        OutRate = outRate;
        _ratio = inRate / outRate;
        CutoffHz = CutoffFor(Math.Min(inRate, outRate));
        _r = 2.0 * CutoffHz / inRate;
        _halfTaps = (int)Math.Ceiling(ZeroCrossings / _r);
        LeadFrames = (int)Math.Ceiling(_halfTaps / _ratio) + 1;

        if (inRate == Math.Floor(inRate) && outRate == Math.Floor(outRate) && inRate < int.MaxValue && outRate < int.MaxValue)
        {
            long g = Gcd((long)inRate, (long)outRate);
            long a = (long)inRate / g;
            long b = (long)outRate / g;
            if (b <= MaxPhases)
            {
                _a = a;
                _b = b;
                int taps = 2 * _halfTaps;
                _phases = new double[b * taps];
                for (int p = 0; p < b; p++)
                {
                    double fraction = p / (double)b;
                    double sum = 0.0;
                    for (int j = 0; j < taps; j++)
                    {
                        double c = Coefficient(fraction - (j - _halfTaps + 1));
                        _phases[p * taps + j] = c;
                        sum += c;
                    }
                    for (int j = 0; j < taps; j++)
                    {
                        _phases[p * taps + j] /= sum;
                    }
                }
            }
        }
    }

    /// <summary>The input rate, Hz.</summary>
    internal double InRate { get; }

    /// <summary>The output rate, Hz.</summary>
    internal double OutRate { get; }

    /// <summary>The low-pass cut-off (-6 dB point), Hz.</summary>
    internal double CutoffHz { get; }

    /// <summary>The output frames before time zero that hold the pre-ringing of the first input sample.</summary>
    internal int LeadFrames { get; }

    /// <summary>The -6 dB cut-off used for a conversion whose lower rate is <paramref name="lowerRate"/>.</summary>
    internal static double CutoffFor(double lowerRate)
    {
        double transitionOverCutoff = (StopbandAttenuationDb - 7.95) / (14.36 * ZeroCrossings);
        return lowerRate / 2.0 / (1.0 + transitionOverCutoff / 2.0);
    }

    /// <summary>The output length that holds an input of <paramref name="inputLength"/> samples delayed by up to <paramref name="maxDelay"/> input samples, with lead and ringing.</summary>
    internal int OutputLength(int inputLength, double maxDelay) =>
        (int)Math.Ceiling((inputLength + Math.Max(0.0, maxDelay)) / _ratio) + 2 * LeadFrames;

    /// <summary>Resamples <paramref name="input"/> delayed by <paramref name="delay"/> input samples into <paramref name="output"/> (every frame written).</summary>
    internal void Resample(ReadOnlySpan<float> input, double delay, Span<float> output)
    {
        int taps = 2 * _halfTaps;
        double whole = Math.Floor(delay);
        bool integerDelay = whole == delay;
        if (_phases != null && integerDelay && Math.Abs(whole) < int.MaxValue / 4)
        {
            long shift = (long)whole;
            for (int m = 0; m < output.Length; m++)
            {
                long numerator = (m - (long)LeadFrames) * _a;
                long n0 = FloorDiv(numerator, _b);
                int phase = (int)(numerator - n0 * _b);
                int row = phase * taps;
                long first = n0 - _halfTaps + 1 - shift;
                double sum = 0.0;
                for (int j = 0; j < taps; j++)
                {
                    long n = first + j;
                    if (n >= 0 && n < input.Length)
                    {
                        sum += input[(int)n] * _phases[row + j];
                    }
                }
                output[m] = (float)sum;
            }
            return;
        }

        for (int m = 0; m < output.Length; m++)
        {
            double t = (m - LeadFrames) * _ratio - delay;
            double n0 = Math.Floor(t);
            double fraction = t - n0;
            double sum = 0.0;
            double norm = 0.0;
            for (int j = 0; j < taps; j++)
            {
                int offset = j - _halfTaps + 1;
                double c = Coefficient(fraction - offset);
                norm += c;
                double n = n0 + offset;
                if (n >= 0 && n < input.Length)
                {
                    sum += input[(int)n] * c;
                }
            }
            output[m] = (float)(sum / norm);
        }
    }

    private double Coefficient(double inputSamples) => _r * Kernel.Evaluate(_r * inputSamples);

    private static long FloorDiv(long numerator, long denominator)
    {
        long q = numerator / denominator;
        if ((numerator % denominator != 0) && ((numerator < 0) != (denominator < 0)))
        {
            q--;
        }
        return q;
    }

    private static long Gcd(long a, long b)
    {
        while (b != 0)
        {
            long t = a % b;
            a = b;
            b = t;
        }
        return a;
    }
}
