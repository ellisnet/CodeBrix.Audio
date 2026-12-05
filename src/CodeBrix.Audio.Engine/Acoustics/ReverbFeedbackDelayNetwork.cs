namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The location arrangement's TANK: a feedback delay network of sixteen delay lines whose outputs are
/// mixed back into their inputs through a lossless (orthogonal) Hadamard matrix, with a three-band decay
/// filter in every line's feedback path. The feedback-matrix tank type the Freeverb arrangements left
/// room for; it gives the smooth, dense long tails a cathedral or a large cave needs, where parallel
/// combs ring.
/// </summary>
/// <remarks>
/// <para>
/// DELAY LENGTHS come from the room: their mean is about the time sound takes to cross the mean free
/// path (bounded below so there are enough modes for the decay time - a total length of at least 15%
/// of the longest decay - and kept between 4 and 90 ms), spread geometrically over 0.6 to 1.5 times
/// that, more tightly for a higher density, and each rounded to a different prime so no two lines share
/// a factor (mutually prime lengths keep their echoes from lining up).
/// </para>
/// <para>
/// DECAY PER BAND: a line of m samples must lose <c>60·m/(fs·T60)</c> dB per pass in each band. Each
/// line's loop filter is a gain times a second-order low shelf (at the low crossover) times a
/// second-order high shelf (at the high crossover); the three gains are fitted, per line, so its response at the
/// three band centres (half the low crossover, the geometric middle, twice the high crossover) is
/// exactly the per-pass loss those decay times need. Shelves are monotonic, so the loop never gains
/// between the centres; the fit is checked across the spectrum and scaled down if anything would reach
/// one.
/// </para>
/// <para>
/// INPUT AND OUTPUT: the send enters every line with the same sign (Hadamard row 0); output channel
/// <c>k</c> sums the lines with the signs of row <c>k + 1</c> - mutually orthogonal sign patterns, all
/// orthogonal to the input's, so the channels are decorrelated (up to fifteen of them; a sixteenth
/// reuses row 0) and no output favours the paths that run straight from the input to it. The level is
/// normalised so an impulse's tail carries the requested energy.
/// </para>
/// <para>
/// MODULATION: each line's delay drifts by up to a fraction of a millisecond on its own slow sine
/// (read through the four-point Lagrange tap); quadrature oscillators, so no trigonometry per sample.
/// Allocates only in its constructor.
/// </para>
/// </remarks>
internal sealed class ReverbFeedbackDelayNetwork
{
    /// <summary>How many delay lines.</summary>
    public const int LineCount = 16;

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly float[][] _lines;
    private readonly int[] _write;
    private readonly float[] _delay;
    private readonly float _modDepth;
    private readonly float[] _oscCos;
    private readonly float[] _oscSin;
    private readonly float[] _rotCos;
    private readonly float[] _rotSin;
    private readonly float[] _gain;
    private readonly ReverbShelf[] _lowShelf;
    private readonly ReverbShelf[] _highShelf;
    private readonly float[] _y;
    private readonly float[] _channelSigns;
    private readonly float _inputGain;
    private int _renormalise;

    /// <summary>Creates a tank.</summary>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <param name="channels">How many decorrelated outputs (1 to 16).</param>
    /// <param name="meanFreePathSeconds">The room's mean free path in seconds of travel.</param>
    /// <param name="decayTimes">The decay time per band, seconds.</param>
    /// <param name="lowCrossoverHz">The low/mid crossover.</param>
    /// <param name="highCrossoverHz">The mid/high crossover.</param>
    /// <param name="density">0 to 1: how tightly the line lengths are packed.</param>
    /// <param name="modulation">0 to 1: how far the delays drift.</param>
    /// <param name="level">The requested tail level (its impulse response's RMS energy).</param>
    public ReverbFeedbackDelayNetwork(
        int sampleRate, int channels, float meanFreePathSeconds, AcousticBands decayTimes,
        float lowCrossoverHz, float highCrossoverHz, float density, float modulation, float level)
    {
        _sampleRate = sampleRate;
        _channels = Math.Clamp(channels, 1, LineCount);
        DecayTimes = decayTimes;

        // Line lengths.
        var minimumTotal = 0.15f * decayTimes.Max * sampleRate;
        var mean = MathF.Max(meanFreePathSeconds * sampleRate, minimumTotal / LineCount);
        mean = Math.Clamp(mean, 0.004f * sampleRate, 0.09f * sampleRate);
        var spread = 1.6f + (1f - Math.Clamp(density, 0f, 1f)) * 1.4f; // longest / shortest
        var shortest = mean * 2f / (1f + spread);
        _modDepth = Math.Clamp(modulation, 0f, 1f) * 0.0004f * sampleRate;
        var lengths = PrimeLengths(shortest, spread, LineCount);

        _lines = new float[LineCount][];
        _write = new int[LineCount];
        _delay = new float[LineCount];
        _oscCos = new float[LineCount];
        _oscSin = new float[LineCount];
        _rotCos = new float[LineCount];
        _rotSin = new float[LineCount];
        _gain = new float[LineCount];
        _lowShelf = new ReverbShelf[LineCount];
        _highShelf = new ReverbShelf[LineCount];
        _y = new float[LineCount];
        var totalLength = 0.0;

        for (var i = 0; i < LineCount; i++)
        {
            _delay[i] = lengths[i];
            totalLength += lengths[i];
            _lines[i] = new float[lengths[i] + 2 * (int)MathF.Ceiling(_modDepth) + 6];

            // Each line's own slow drift: 0.11 to about 0.6 Hz, phases spread round the circle.
            var rate = 0.11f + 0.033f * i;
            var step = 2.0 * Math.PI * rate / sampleRate;
            _rotCos[i] = (float)Math.Cos(step);
            _rotSin[i] = (float)Math.Sin(step);
            var phase = 2.0 * Math.PI * i * 0.618034;
            _oscCos[i] = (float)Math.Cos(phase);
            _oscSin[i] = (float)Math.Sin(phase);

            FitLoopFilter(i, lengths[i], decayTimes, lowCrossoverHz, highCrossoverHz);
        }

        ShortestLine = lengths[0];
        LongestLine = lengths[LineCount - 1];
        Lengths = lengths;

        // Output signs: Hadamard rows 1..15 then 0, normalised so each output is the lines' RMS.
        _channelSigns = new float[_channels * LineCount];
        for (var k = 0; k < _channels; k++)
        {
            var row = (k + 1) % LineCount;
            for (var i = 0; i < LineCount; i++)
            {
                _channelSigns[k * LineCount + i] = (System.Numerics.BitOperations.PopCount((uint)(row & i)) & 1) == 0 ? 0.25f : -0.25f;
            }
        }

        // Level. A unit impulse enters the lines with energy 1 (sixteen gains of 1/4); after each pass
        // round the lines the network holds q = mean |loop gain|^2 of what it held, and each output
        // channel reads 1/16 of it - so, at each frequency, the energy that comes out is the geometric
        // series q / (16 (1 - q)). Integrated over the spectrum (a white input), using the fitted loop
        // filters and the fractional tap's own treble loss, that is the impulse response's energy.
        var energy = 0.0;
        const int points = 192;
        for (var k = 0; k < points; k++)
        {
            var f = (k + 0.5) / points * 0.5 * sampleRate;
            var tap = _modDepth > 0f ? LagrangeMeanGain(f, sampleRate) : 1.0;
            var q = 0.0;
            for (var i = 0; i < LineCount; i++)
            {
                var g = _gain[i] * _lowShelf[i].Magnitude(f, sampleRate) * _highShelf[i].Magnitude(f, sampleRate) * tap;
                q += g * g;
            }

            q /= LineCount;
            energy += Math.Min(q, 0.999999) / (LineCount * (1.0 - Math.Min(q, 0.999999)));
        }

        energy /= points;

        _inputGain = (float)(level / Math.Sqrt(Math.Max(energy, 1e-12)));
    }

    /// <summary>The decay times the loop filters were fitted to.</summary>
    public AcousticBands DecayTimes { get; }

    /// <summary>The shortest line, samples.</summary>
    public int ShortestLine { get; }

    /// <summary>The longest line, samples.</summary>
    public int LongestLine { get; }

    /// <summary>Every line's length, samples, shortest first.</summary>
    public int[] Lengths { get; }

    /// <summary>Clears every line and filter.</summary>
    public void Clear()
    {
        for (var i = 0; i < LineCount; i++)
        {
            Array.Clear(_lines[i]);
            _lowShelf[i].Clear();
            _highShelf[i].Clear();
        }
    }

    /// <summary>
    /// Runs one sample of the (diffused, pre-delayed) send through the tank and ADDS each decorrelated
    /// output to <paramref name="outputs"/>[k][<paramref name="index"/>].
    /// </summary>
    public void Process(float input, float[][] outputs, int index)
    {
        var y = _y;
        var depth = _modDepth;

        // Read and filter every line.
        for (var i = 0; i < LineCount; i++)
        {
            var line = _lines[i];
            float value;
            if (depth > 0f)
            {
                // Rotate the line's oscillator one step.
                var c = _oscCos[i];
                var s = _oscSin[i];
                _oscCos[i] = c * _rotCos[i] - s * _rotSin[i];
                _oscSin[i] = s * _rotCos[i] + c * _rotSin[i];
                value = ReverbCombFilter.ReadTap(line, _write[i], _delay[i] + depth * (1f + s));
            }
            else
            {
                var r = _write[i] - (int)_delay[i];
                if (r < 0)
                {
                    r += line.Length;
                }

                value = line[r];
            }

            y[i] = _gain[i] * _highShelf[i].Process(_lowShelf[i].Process(value));
        }

        if (depth > 0f && ++_renormalise >= 4096)
        {
            _renormalise = 0;
            for (var i = 0; i < LineCount; i++)
            {
                var norm = 1f / MathF.Sqrt(_oscCos[i] * _oscCos[i] + _oscSin[i] * _oscSin[i]);
                _oscCos[i] *= norm;
                _oscSin[i] *= norm;
            }
        }

        // Outputs.
        for (var k = 0; k < _channels; k++)
        {
            var sum = 0f;
            var signs = k * LineCount;
            for (var i = 0; i < LineCount; i++)
            {
                sum += _channelSigns[signs + i] * y[i];
            }

            outputs[k][index] += sum;
        }

        // Mix through the Hadamard matrix (a fast Walsh-Hadamard transform, scaled to be orthogonal) and
        // feed back with the input.
        for (var h = 1; h < LineCount; h <<= 1)
        {
            for (var i = 0; i < LineCount; i += h << 1)
            {
                for (var j = i; j < i + h; j++)
                {
                    var a = y[j];
                    var b = y[j + h];
                    y[j] = a + b;
                    y[j + h] = a - b;
                }
            }
        }

        var x = input * _inputGain;
        for (var i = 0; i < LineCount; i++)
        {
            var line = _lines[i];
            var w = _write[i];
            line[w] = 0.25f * y[i] + x * 0.25f;
            w++;
            _write[i] = w == line.Length ? 0 : w;
        }
    }

    // Fits gain x low shelf x high shelf so the response at the three band centres is the per-pass loss.
    private void FitLoopFilter(int line, int length, AcousticBands decay, float lowHz, float highHz)
    {
        var rate = _sampleRate;
        double fLow = lowHz / 2f;
        double fMid = Math.Sqrt(lowHz * (double)highHz);
        double fHigh = Math.Min(2.0 * highHz, 0.45 * rate);

        // A modulated line is read through the fractional tap, whose small treble loss (averaged over
        // the fractions the drift passes through) is part of the loop: the filter makes up for it.
        var tap = _modDepth > 0f ? LagrangeMeanGain(fHigh, rate) : 1.0;
        var tapMid = _modDepth > 0f ? LagrangeMeanGain(fMid, rate) : 1.0;
        var targetLow = PerPass(length, decay.Low);
        var targetMid = PerPass(length, decay.Mid) / tapMid;
        var targetHigh = PerPass(length, decay.High) / tap;

        double g = targetMid, rL = targetLow / targetMid, rH = targetHigh / targetMid;
        ReverbShelf low = default, high = default;
        for (var iteration = 0; iteration < 8; iteration++)
        {
            low = ReverbShelf.Low((float)rL, lowHz, rate);
            high = ReverbShelf.High((float)rH, highHz, rate);
            double Response(double f) => g * low.Magnitude(f, rate) * high.Magnitude(f, rate);
            g *= targetMid / Response(fMid);
            rL *= targetLow / Response(fLow);
            rH *= targetHigh / Response(fHigh);
            rL = Math.Clamp(rL, 1e-4, 1e4);
            rH = Math.Clamp(rH, 1e-4, 1e4);
        }

        low = ReverbShelf.Low((float)rL, lowHz, rate);
        high = ReverbShelf.High((float)rH, highHz, rate);

        // Never let the loop reach unity anywhere.
        var peak = 0.0;
        for (var k = 0; k <= 64; k++)
        {
            var f = 10.0 * Math.Pow(0.49 * rate / 10.0, k / 64.0);
            peak = Math.Max(peak, g * low.Magnitude(f, rate) * high.Magnitude(f, rate));
        }

        var ceiling = Math.Max(Math.Max(targetLow, targetMid), targetHigh);
        ceiling = Math.Min(ceiling * 1.0005, 0.9995);
        if (peak > ceiling)
        {
            g *= ceiling / peak;
        }

        _gain[line] = (float)g;
        _lowShelf[line] = low;
        _highShelf[line] = high;
    }

    // The four-point Lagrange tap's magnitude at a frequency, averaged over the fraction.
    private static double LagrangeMeanGain(double hz, int rate)
    {
        var w = 2.0 * Math.PI * hz / rate;
        var sum = 0.0;
        const int steps = 16;
        for (var k = 0; k < steps; k++)
        {
            double f = (k + 0.5) / steps;
            double fm1 = f - 1, fm2 = f - 2, fp1 = f + 1;
            double[] h = [-f * fm1 * fm2 / 6.0, fp1 * fm1 * fm2 / 2.0, -fp1 * f * fm2 / 2.0, fp1 * f * fm1 / 6.0];
            double re = 0, im = 0;
            for (var n = 0; n < 4; n++)
            {
                re += h[n] * Math.Cos(w * n);
                im -= h[n] * Math.Sin(w * n);
            }

            sum += Math.Sqrt(re * re + im * im);
        }

        return sum / steps;
    }

    private double PerPass(int length, float t60) => Math.Pow(10.0, -3.0 * length / (_sampleRate * (double)t60));

    // Distinct primes spread geometrically from `shortest` to `shortest * spread`.
    private static int[] PrimeLengths(float shortest, float spread, int count)
    {
        var lengths = new int[count];
        var previous = 1;
        for (var i = 0; i < count; i++)
        {
            var target = shortest * MathF.Pow(spread, i / (float)(count - 1));
            var candidate = Math.Max(previous + 1, (int)MathF.Round(target));
            while (!IsPrime(candidate))
            {
                candidate++;
            }

            lengths[i] = candidate;
            previous = candidate;
        }

        return lengths;
    }

    private static bool IsPrime(int n)
    {
        if (n < 2)
        {
            return false;
        }

        if (n % 2 == 0)
        {
            return n == 2;
        }

        for (var d = 3; d * d <= n; d += 2)
        {
            if (n % d == 0)
            {
                return false;
            }
        }

        return true;
    }
}
