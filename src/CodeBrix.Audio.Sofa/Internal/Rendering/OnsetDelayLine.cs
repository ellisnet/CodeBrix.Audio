using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// The per-ear delay line of <see cref="SofaHrtfDelayHandling.ExtractOnsets"/>: a ring buffer read
/// at a fractional delay through a Kaiser-windowed sinc of <see cref="Taps"/> taps, tabulated in
/// <see cref="Phases"/> phases and interpolated linearly between neighbouring phases. A
/// whole-sample delay reads exactly one stored sample, so a whole-sample arrival renders exactly.
/// Every read is at least <see cref="BaseDelayFrames"/> behind the newest sample (the
/// interpolator looks that far ahead), which is the fixed latency the mode adds. Every sample is
/// stored twice, half a buffer apart, so the taps of any read are contiguous and the dot product
/// is vectorised. Allocation-free after construction.
/// </summary>
internal sealed class OnsetDelayLine
{
    /// <summary>Half the interpolator's taps, and the fixed delay added to every read.</summary>
    internal const int BaseDelayFrames = 16;

    /// <summary>The interpolator's length.</summary>
    internal const int Taps = 2 * BaseDelayFrames;

    /// <summary>The tabulated fractional positions per sample.</summary>
    internal const int Phases = 512;

    private static readonly float[] Table = BuildTable();

    private readonly float[] _buffer;
    private readonly float[] _coefficients = new float[Taps];
    private readonly int _size;
    private readonly int _mask;
    private int _write;

    internal OnsetDelayLine(float maxDelay)
    {
        int needed = (int)Math.Ceiling(maxDelay) + 2 * Taps + 4;
        _size = (int)BitOperations.RoundUpToPowerOf2((uint)needed);
        _mask = _size - 1;
        _buffer = new float[2 * _size];
    }

    internal void Clear()
    {
        Array.Clear(_buffer);
        _write = 0;
    }

    /// <summary>Stores the next sample.</summary>
    internal void Push(float x)
    {
        _write = (_write + 1) & _mask;
        _buffer[_write] = x;
        _buffer[_write + _size] = x;
    }

    /// <summary>The signal <paramref name="delay"/> + <see cref="BaseDelayFrames"/> frames before the newest sample.</summary>
    internal float Read(float delay)
    {
        float t = delay + BaseDelayFrames;
        int whole = (int)t;
        float fraction = t - whole;
        int centre = _write - whole;
        if (fraction == 0f)
        {
            return _buffer[centre & _mask];
        }
        // Tap k (0 to Taps - 1) multiplies sample centre - BaseDelayFrames + k, which lies
        // (k - BaseDelayFrames + fraction) after the wanted time centre - fraction.
        float position = fraction * Phases;
        int phase = (int)position;
        float blend = position - phase;
        int start = (centre - BaseDelayFrames) & _mask;
        ReadOnlySpan<Vector<float>> row = MemoryMarshal.Cast<float, Vector<float>>(new ReadOnlySpan<float>(Table, phase * Taps, Taps));
        ReadOnlySpan<Vector<float>> next = MemoryMarshal.Cast<float, Vector<float>>(new ReadOnlySpan<float>(Table, (phase + 1) * Taps, Taps));
        ReadOnlySpan<float> samples = new ReadOnlySpan<float>(_buffer, start, Taps);
        Vector<float> b = new Vector<float>(blend);
        Vector<float> sum = Vector<float>.Zero;
        int width = Vector<float>.Count;
        for (int i = 0; i < row.Length; i++)
        {
            Vector<float> c = row[i] + (next[i] - row[i]) * b;
            sum += c * new Vector<float>(samples.Slice(i * width, width));
        }
        return Vector.Sum(sum);
    }

    // Row p (0 to Phases) holds the taps for fraction p / Phases.
    private static float[] BuildTable()
    {
        WindowedSinc kernel = new WindowedSinc(BaseDelayFrames, 9.0, 4096);
        float[] table = new float[(Phases + 1) * Taps];
        for (int p = 0; p <= Phases; p++)
        {
            double fraction = p / (double)Phases;
            for (int k = 0; k < Taps; k++)
            {
                table[p * Taps + k] = (float)kernel.Evaluate(k - BaseDelayFrames + fraction);
            }
        }
        return table;
    }
}
