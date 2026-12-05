namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The location arrangement's DISCRETE ECHOES: one recirculating line per echo, read at its delay
/// through a one-pole damping filter, fed back for repeats, and panned a little to alternate sides so
/// the repeats are not stacked in the middle. Parallel to the tank, fed with the undelayed send, so an
/// echo's delay is counted from the direct sound. Allocates only in its constructor.
/// </summary>
internal sealed class ReverbEchoes
{
    private readonly float[][] _lines;
    private readonly int[] _write;
    private readonly int[] _delay;
    private readonly float[] _level;
    private readonly float[] _damping;
    private readonly float[] _feedback;
    private readonly float[] _state;
    private readonly float[] _pan;
    private readonly int _channels;

    public ReverbEchoes(IReadOnlyList<AcousticEcho> echoes, int sampleRate, int channels)
    {
        var count = echoes.Count;
        _channels = Math.Max(1, channels);
        _lines = new float[count][];
        _write = new int[count];
        _delay = new int[count];
        _level = new float[count];
        _damping = new float[count];
        _feedback = new float[count];
        _state = new float[count];
        _pan = new float[count * _channels];

        for (var e = 0; e < count; e++)
        {
            var echo = echoes[e];
            _delay[e] = Math.Max(1, (int)MathF.Round(echo.DelaySeconds * sampleRate));
            _lines[e] = new float[_delay[e]];
            _level[e] = echo.Level;
            _damping[e] = echo.Damping;
            _feedback[e] = echo.Feedback;

            // Alternate sides, 30% off centre, with the two ears' power summing to that of a centred
            // sound (which reaches both ears at full level); dealt round the channels otherwise.
            for (var ch = 0; ch < _channels; ch++)
            {
                float gain;
                if (_channels == 2)
                {
                    var p = e % 2 == 0 ? -0.3f : 0.3f;
                    gain = MathF.Sqrt(ch == 0 ? 1f - p : 1f + p);
                }
                else
                {
                    gain = _channels == 1 || e % _channels == ch ? 1f : 0f;
                }

                _pan[e * _channels + ch] = gain;
            }
        }
    }

    public int Count => _lines.Length;

    public void Clear()
    {
        foreach (var line in _lines)
        {
            Array.Clear(line);
        }

        Array.Clear(_state);
    }

    /// <summary>One sample in; ADDS the echoes to <paramref name="outputs"/>[ch][<paramref name="index"/>].</summary>
    public void Process(float input, float[][] outputs, int index)
    {
        for (var e = 0; e < _lines.Length; e++)
        {
            var line = _lines[e];
            var w = _write[e];
            var delayed = line[w]; // the line is exactly the delay long: what is here was written that long ago
            var damped = _state[e] = (1f - _damping[e]) * delayed + _damping[e] * _state[e];
            line[w] = input + _feedback[e] * damped;
            _write[e] = w + 1 == line.Length ? 0 : w + 1;

            var y = damped * _level[e];
            for (var ch = 0; ch < _channels && ch < outputs.Length; ch++)
            {
                outputs[ch][index] += y * _pan[e * _channels + ch];
            }
        }
    }
}

/// <summary>
/// The location arrangement's LOW-FREQUENCY ROOM RESONANCES: a constant-peak band-pass per mode, in
/// parallel, fed with the pre-delayed send and added equally to every output (low frequencies are not
/// heard as coming from a side).
/// </summary>
internal sealed class ReverbResonances
{
    private readonly ReverbBiquad[] _filters;
    private readonly float[] _gain;

    public ReverbResonances(IReadOnlyList<AcousticResonance> resonances, int sampleRate)
    {
        _filters = new ReverbBiquad[resonances.Count];
        _gain = new float[resonances.Count];
        for (var i = 0; i < resonances.Count; i++)
        {
            var r = resonances[i];
            _filters[i] = ReverbBiquad.BandPass(r.FrequencyHz, r.Q, sampleRate);
            _gain[i] = r.Gain;
        }
    }

    public int Count => _filters.Length;

    public void Clear()
    {
        for (var i = 0; i < _filters.Length; i++)
        {
            _filters[i].Clear();
        }
    }

    /// <summary>One sample in; the resonances' sum out.</summary>
    public float Process(float input)
    {
        var sum = 0f;
        for (var i = 0; i < _filters.Length; i++)
        {
            sum += _gain[i] * _filters[i].Process(input);
        }

        return sum;
    }
}
