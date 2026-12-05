using System;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// A real-input FFT of a fixed power-of-two size n for the partitioned convolution, with every
/// table (bit reversal, twiddles) computed once in double precision: an n/2-point complex
/// radix-2 transform on planar arrays plus the usual split into the n/2 + 1 bins of a real
/// signal. The forward transform is unscaled and the inverse scales by 1/n, so
/// <c>Inverse(Forward(x) * Forward(h))</c> is the circular convolution of x and h. Library code
/// for the audio thread: no allocation after construction. One instance per thread (it has
/// scratch buffers).
/// </summary>
/// <remarks>
/// Core's public FftProcessor was used first; it computes its twiddle factors anew on every
/// transform, which made the per-block transforms the dominant cost of a source (about ten times
/// the arithmetic of the convolution itself), so the convolution carries this small transform of
/// its own.
/// </remarks>
internal sealed class RealFft
{
    private readonly int _n;
    private readonly int _half;
    private readonly int[] _reverse;
    private readonly float[] _cos;
    private readonly float[] _sin;
    private readonly float[] _splitCos;
    private readonly float[] _splitSin;
    private readonly float[] _re;
    private readonly float[] _im;

    internal RealFft(int n)
    {
        if (n < 4 || (n & (n - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(n), n, "The size must be a power of two, at least 4.");
        }
        _n = n;
        _half = n / 2;
        int bits = 0;
        while ((1 << bits) < _half)
        {
            bits++;
        }
        _reverse = new int[_half];
        for (int i = 0; i < _half; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
            {
                r |= ((i >> b) & 1) << (bits - 1 - b);
            }
            _reverse[i] = r;
        }
        // Twiddles of the n/2-point complex transform: exp(-2 pi i k / (n/2)), k < n/4.
        int quarter = Math.Max(1, _half / 2);
        _cos = new float[quarter];
        _sin = new float[quarter];
        for (int k = 0; k < quarter; k++)
        {
            double a = -2.0 * Math.PI * k / _half;
            _cos[k] = (float)Math.Cos(a);
            _sin[k] = (float)Math.Sin(a);
        }
        // Twiddles of the real split: exp(-2 pi i k / n), k < n/2.
        _splitCos = new float[_half];
        _splitSin = new float[_half];
        for (int k = 0; k < _half; k++)
        {
            double a = -2.0 * Math.PI * k / n;
            _splitCos[k] = (float)Math.Cos(a);
            _splitSin[k] = (float)Math.Sin(a);
        }
        _re = new float[_half];
        _im = new float[_half];
    }

    /// <summary>The transform size n.</summary>
    internal int Size => _n;

    /// <summary>The spectrum of the real signal <paramref name="x"/> (n samples): bins 0 to n/2 of <paramref name="re"/> and <paramref name="im"/>.</summary>
    internal void Forward(ReadOnlySpan<float> x, Span<float> re, Span<float> im)
    {
        int m = _half;
        float[] zr = _re;
        float[] zi = _im;
        for (int i = 0; i < m; i++)
        {
            int r = _reverse[i];
            zr[r] = x[2 * i];
            zi[r] = x[2 * i + 1];
        }
        Transform(zr, zi, false);
        re[0] = zr[0] + zi[0];
        im[0] = 0f;
        re[m] = zr[0] - zi[0];
        im[m] = 0f;
        for (int k = 1; k < m; k++)
        {
            float ar = zr[k];
            float ai = zi[k];
            float br = zr[m - k];
            float bi = -zi[m - k];
            // Even part E = (A + B) / 2, odd part O = (A - B) / (2i).
            float er = 0.5f * (ar + br);
            float ei = 0.5f * (ai + bi);
            float or0 = 0.5f * (ai - bi);
            float oi = -0.5f * (ar - br);
            float wr = _splitCos[k];
            float wi = _splitSin[k];
            re[k] = er + wr * or0 - wi * oi;
            im[k] = ei + wr * oi + wi * or0;
        }
    }

    /// <summary>The real signal (n samples, scaled by 1/n) whose bins 0 to n/2 are <paramref name="re"/> and <paramref name="im"/>.</summary>
    internal void Inverse(ReadOnlySpan<float> re, ReadOnlySpan<float> im, Span<float> x)
    {
        int m = _half;
        float[] zr = _re;
        float[] zi = _im;
        for (int k = 0; k < m; k++)
        {
            float ar = re[k];
            float ai = im[k];
            float br = re[m - k];
            float bi = -im[m - k];
            float er = 0.5f * (ar + br);
            float ei = 0.5f * (ai + bi);
            float dr = 0.5f * (ar - br);
            float di = 0.5f * (ai - bi);
            // O = D * conj(W^k); Z = E + i O.
            float wr = _splitCos[k];
            float wi = -_splitSin[k];
            float or0 = dr * wr - di * wi;
            float oi = dr * wi + di * wr;
            int r = _reverse[k];
            zr[r] = er - oi;
            zi[r] = ei + or0;
        }
        Transform(zr, zi, true);
        float scale = 1f / m;
        for (int i = 0; i < m; i++)
        {
            x[2 * i] = zr[i] * scale;
            x[2 * i + 1] = zi[i] * scale;
        }
    }

    // In-place iterative radix-2 transform of bit-reversed input (unscaled).
    private void Transform(float[] re, float[] im, bool inverse)
    {
        int m = _half;
        float sign = inverse ? -1f : 1f;
        for (int size = 2; size <= m; size <<= 1)
        {
            int halfSize = size >> 1;
            int step = m / size;
            for (int k = 0; k < halfSize; k++)
            {
                float wr = _cos[k * step];
                float wi = sign * _sin[k * step];
                for (int start = k; start < m; start += size)
                {
                    int b = start + halfSize;
                    float tr = wr * re[b] - wi * im[b];
                    float ti = wr * im[b] + wi * re[b];
                    re[b] = re[start] - tr;
                    im[b] = im[start] - ti;
                    re[start] += tr;
                    im[start] += ti;
                }
            }
        }
    }
}
