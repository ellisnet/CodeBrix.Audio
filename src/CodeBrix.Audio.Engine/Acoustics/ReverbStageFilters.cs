namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A circular delay line for the location arrangement's stages: push one sample, then read any delay
/// back - whole samples, or fractional through the same four-point Lagrange tap as the modulated comb.
/// Allocates only in its constructor.
/// </summary>
internal sealed class ReverbDelayLine
{
    private readonly float[] _buffer;
    private int _write;

    /// <summary>Creates a line that can read back up to <paramref name="maximumDelay"/> samples.</summary>
    /// <param name="maximumDelay">The longest delay, samples.</param>
    public ReverbDelayLine(int maximumDelay)
    {
        _buffer = new float[Math.Max(1, maximumDelay) + 4];
    }

    /// <summary>The longest delay it can read, samples.</summary>
    public int MaximumDelay => _buffer.Length - 4;

    /// <summary>Clears the line.</summary>
    public void Clear() => Array.Clear(_buffer);

    /// <summary>
    /// Takes over another line's history: afterwards <see cref="Read"/> returns what the other line
    /// would for every delay both can hold (zeros beyond the other's). Allocates nothing.
    /// </summary>
    /// <param name="other">The line to continue from.</param>
    public void CopyHistoryFrom(ReverbDelayLine other)
    {
        Array.Clear(_buffer);
        var count = Math.Min(_buffer.Length, other._buffer.Length);
        for (var d = 0; d < count; d++)
        {
            _buffer[count - 1 - d] = other.Read(d);
        }

        _write = count - 1;
    }

    /// <summary>Stores the next sample.</summary>
    /// <param name="value">The sample.</param>
    public void Push(float value)
    {
        var w = _write + 1;
        if (w == _buffer.Length)
        {
            w = 0;
        }

        _buffer[w] = value;
        _write = w;
    }

    /// <summary>The sample pushed <paramref name="delay"/> samples ago (0 = the last one pushed).</summary>
    /// <param name="delay">The delay, 0 to the maximum.</param>
    /// <returns>The sample.</returns>
    public float Read(int delay)
    {
        var i = _write - delay;
        if (i < 0)
        {
            i += _buffer.Length;
        }

        return _buffer[i];
    }

    /// <summary>The line read at a fractional delay (at least 1), interpolated.</summary>
    /// <param name="delay">The delay, samples.</param>
    /// <returns>The sample.</returns>
    public float ReadFractional(float delay) =>
        // ReadTap reads "written d samples ago" BEFORE the current write; here the current sample is
        // already in, so the same position is one later.
        ReverbCombFilter.ReadTap(_buffer, _write + 1 == _buffer.Length ? 0 : _write + 1, delay + 1f);
}

/// <summary>A one-pole low-pass, <c>y += (1 - a)(x - y)</c>, the building block of the band splits.</summary>
internal struct ReverbOnePole
{
    public float A;
    public float State;

    /// <summary>The coefficient for a cutoff.</summary>
    public static float Coefficient(float hz, int sampleRate) =>
        MathF.Exp(-2f * MathF.PI * Math.Clamp(hz, 1f, 0.45f * sampleRate) / sampleRate);

    public float Process(float x)
    {
        State = x + A * (State - x);
        return State;
    }
}

/// <summary>
/// A second-order section (direct form I), used for the resonances (constant-peak band-pass) and the
/// decay analysis' band filters.
/// </summary>
internal struct ReverbBiquad
{
    private float _b0, _b1, _b2, _a1, _a2;
    private float _x1, _x2, _y1, _y2;

    /// <summary>A band-pass with a peak gain of 1 at <paramref name="hz"/>.</summary>
    public static ReverbBiquad BandPass(float hz, float q, int sampleRate)
    {
        var w0 = 2.0 * Math.PI * Math.Clamp(hz, 1f, 0.45f * sampleRate) / sampleRate;
        var alpha = Math.Sin(w0) / (2.0 * q);
        var a0 = 1.0 + alpha;
        return new ReverbBiquad
        {
            _b0 = (float)(alpha / a0),
            _b1 = 0f,
            _b2 = (float)(-alpha / a0),
            _a1 = (float)(-2.0 * Math.Cos(w0) / a0),
            _a2 = (float)((1.0 - alpha) / a0),
        };
    }

    public float Process(float x)
    {
        var y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1;
        _x1 = x;
        _y2 = _y1;
        _y1 = y;
        return y;
    }

    public void Clear()
    {
        _x1 = _x2 = _y1 = _y2 = 0f;
    }
}

/// <summary>
/// A second-order shelving filter (the familiar audio-cookbook design with a shelf slope of 1): a LOW
/// shelf (gain G at DC, 1 at Nyquist) or a HIGH shelf (1 at DC, G at Nyquist), half-way (in dB) at its
/// frequency. With a slope of 1 its magnitude moves monotonically between the two, so a loop gain built
/// from shelves never overshoots its band targets, and the transition takes about an octave, so each
/// band's decay is close to uniform across the band.
/// </summary>
internal struct ReverbShelf
{
    private float _b0, _b1, _b2, _a1, _a2;
    private float _x1, _x2, _y1, _y2;

    public static ReverbShelf Low(float gain, float hz, int sampleRate) => Design(gain, hz, sampleRate, high: false);

    public static ReverbShelf High(float gain, float hz, int sampleRate) => Design(gain, hz, sampleRate, high: true);

    private static ReverbShelf Design(float gain, float hz, int sampleRate, bool high)
    {
        var a = Math.Sqrt(Math.Max(gain, 1e-6));
        var w0 = 2.0 * Math.PI * Math.Clamp(hz, 1f, 0.45f * sampleRate) / sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / 2.0 * Math.Sqrt(2.0);
        var twoRootAAlpha = 2.0 * Math.Sqrt(a) * alpha;
        double b0, b1, b2, a0, a1, a2;
        if (high)
        {
            b0 = a * ((a + 1) + (a - 1) * cos + twoRootAAlpha);
            b1 = -2 * a * ((a - 1) + (a + 1) * cos);
            b2 = a * ((a + 1) + (a - 1) * cos - twoRootAAlpha);
            a0 = (a + 1) - (a - 1) * cos + twoRootAAlpha;
            a1 = 2 * ((a - 1) - (a + 1) * cos);
            a2 = (a + 1) - (a - 1) * cos - twoRootAAlpha;
        }
        else
        {
            b0 = a * ((a + 1) - (a - 1) * cos + twoRootAAlpha);
            b1 = 2 * a * ((a - 1) - (a + 1) * cos);
            b2 = a * ((a + 1) - (a - 1) * cos - twoRootAAlpha);
            a0 = (a + 1) + (a - 1) * cos + twoRootAAlpha;
            a1 = -2 * ((a - 1) + (a + 1) * cos);
            a2 = (a + 1) + (a - 1) * cos - twoRootAAlpha;
        }

        return new ReverbShelf
        {
            _b0 = (float)(b0 / a0),
            _b1 = (float)(b1 / a0),
            _b2 = (float)(b2 / a0),
            _a1 = (float)(a1 / a0),
            _a2 = (float)(a2 / a0),
        };
    }

    public float Process(float x)
    {
        var y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
        _x2 = _x1;
        _x1 = x;
        _y2 = _y1;
        _y1 = y;
        return y;
    }

    /// <summary>The magnitude response at a frequency.</summary>
    public readonly double Magnitude(double hz, int sampleRate)
    {
        var w = 2.0 * Math.PI * hz / sampleRate;
        var c1 = Math.Cos(w);
        var s1 = Math.Sin(w);
        var c2 = Math.Cos(2 * w);
        var s2 = Math.Sin(2 * w);
        var nr = _b0 + _b1 * c1 + _b2 * c2;
        var ni = -_b1 * s1 - _b2 * s2;
        var dr = 1.0 + _a1 * c1 + _a2 * c2;
        var di = -_a1 * s1 - _a2 * s2;
        return Math.Sqrt((nr * nr + ni * ni) / (dr * dr + di * di));
    }

    public void Clear()
    {
        _x1 = _x2 = _y1 = _y2 = 0f;
    }
}

/// <summary>
/// A true Schroeder all-pass (unit gain at every frequency): <c>w = x + g·w[n-M]</c>,
/// <c>y = w[n-M] - g·w</c>. Unlike Freeverb's, it adds no colour, so a chain of them diffuses the
/// tank's input without changing its spectrum or energy.
/// </summary>
internal sealed class ReverbDiffuserStage
{
    private readonly float[] _buffer;
    private int _index;

    public ReverbDiffuserStage(int delay)
    {
        _buffer = new float[Math.Max(1, delay)];
    }

    public float Gain { get; set; }

    public float Process(float x)
    {
        var delayed = _buffer[_index];
        var w = x + Gain * delayed;
        _buffer[_index] = w;
        if (++_index == _buffer.Length)
        {
            _index = 0;
        }

        return delayed - Gain * w;
    }

    public void Clear()
    {
        Array.Clear(_buffer);
    }
}
