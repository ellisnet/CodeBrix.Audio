namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The DSP of an <see cref="AcousticBarrier"/>, one channel: a fixed chain of a one-pole low-pass, two
/// state-variable low-pass sections, a state-variable bell (the panel resonance) and a gain - all
/// topology-preserving-transform (trapezoidal) filters, which stay stable and smooth however their
/// settings move. Each low-pass stage can be morphed continuously between "filter" and "straight
/// through", so every slope - and no barrier at all - is a setting of the same chain, and a change from
/// one barrier to another (or to none) GLIDES every setting instead of switching filters.
/// </summary>
/// <remarks>
/// <para>
/// THE SLOPES (Butterworth): 6 dB/octave = the one-pole; 12 = one section at Q 0.7071; 18 = the one-pole
/// and one section at Q 1; 24 = two sections at Q 0.5412 and 1.3066. A stage not used is set to "straight
/// through"; during a glide its Q is held at the other end's so only its mix moves.
/// </para>
/// <para>
/// GLIDES. Between two barriers every setting moves in a perceptual scale: the cutoff and the panel
/// resonance's frequency on a log scale, the level drop and the resonance's boost in dB, the Qs and the
/// stage mixes linearly. To or from NO barrier, the "none" end is a filter with its cutoff at the top of
/// the band (0.45 of the rate) and every stage straight through: the stage mixes move only in the
/// fifth of the glide nearest that end - where the filter is nearly transparent anyway - and the rest of
/// the glide is a sweep of the cutoff, so the highs fade evenly in dB rather than all at the last moment.
/// </para>
/// <para>
/// REAL TIME: nothing allocates after construction; settings are recomputed every
/// <see cref="UpdateInterval"/> samples of a glide (counted from the glide's start), and states below
/// 1e-20 are flushed to zero every 64 samples (counted from construction) - so the output does not
/// depend on how the audio is cut into blocks, and silent input settles to exact zeros. With no barrier,
/// once settled, <see cref="IsActive"/> is false and the caller skips it: the sound is untouched, bit for
/// bit.
/// </para>
/// </remarks>
internal sealed class AcousticBarrierFilter
{
    /// <summary>How often (samples) a glide recomputes the coefficients.</summary>
    public const int UpdateInterval = 16;

    private const int FlushInterval = 64;
    private const float FlushBelow = 1e-20f;
    private const float MixPortion = 0.2f;

    // Butterworth section Qs.
    private const float QOrder2 = 0.70710678f;
    private const float QOrder3 = 1.0f;
    private const float QOrder4A = 0.54119610f;
    private const float QOrder4B = 1.30656296f;

    private struct Shape
    {
        public bool None;
        public float LogCutoff;
        public float OnePoleMix; // 0 = filtering, 1 = straight through
        public float QA;
        public float MixA;
        public float QB;
        public float MixB;
        public float LevelDb;
        public float BellLogHz;
        public float BellQ;
        public float BellDb;
    }

    private readonly int _sampleRate;
    private readonly float _maximumHz;

    private Shape _from;
    private Shape _to;
    private Shape _now;
    private int _glideLength;
    private int _glidePosition;
    private bool _fromNone;
    private bool _toNone;
    private bool _active;
    private long _counter;

    // Coefficients.
    private float _onePoleG;
    private float _onePoleMix;
    private float _a1A, _a2A, _a3A, _mixA;
    private float _a1B, _a2B, _a3B, _mixB;
    private float _a1C, _a2C, _a3C, _bellM;
    private float _gain;

    // States.
    private float _s0;
    private float _ic1A, _ic2A;
    private float _ic1B, _ic2B;
    private float _ic1C, _ic2C;

    /// <summary>Creates a filter with no barrier.</summary>
    /// <param name="sampleRate">The rate, Hz.</param>
    public AcousticBarrierFilter(int sampleRate)
    {
        _sampleRate = Math.Max(1, sampleRate);
        _maximumHz = 0.45f * _sampleRate;
        _now = NoneShape();
        _to = _now;
        _from = _now;
    }

    /// <summary>Whether the filter changes the sound (a barrier is set, or a glide to or from one is under way).</summary>
    public bool IsActive => _active;

    /// <summary>Whether a glide is under way.</summary>
    public bool IsGliding => _glidePosition < _glideLength;

    /// <summary>
    /// Sets the barrier to glide to (null for none) over <paramref name="glideFrames"/> samples - 0 to
    /// take it at once. A glide already under way continues from wherever it has got to.
    /// </summary>
    /// <param name="barrier">The barrier, or null.</param>
    /// <param name="glideFrames">How long the glide takes, samples.</param>
    public void SetTarget(AcousticBarrier? barrier, int glideFrames)
    {
        var target = barrier is { } b ? ShapeOf(b) : NoneShape();
        if (!_active && target.None)
        {
            // Nothing sounding and nothing wanted.
            _now = target;
            _to = target;
            _glideLength = _glidePosition = 0;
            return;
        }

        if (!_active)
        {
            ClearState();
            _now = NoneShape();
        }

        _active = true;
        if (glideFrames <= 0)
        {
            _from = target;
            _to = target;
            _now = target;
            _glideLength = _glidePosition = 0;
            Settle();
            return;
        }

        _from = _now;
        _to = target;
        _fromNone = _from.None;
        _toNone = _to.None;
        Pair(ref _from, ref _to);
        _glideLength = glideFrames;
        _glidePosition = 0;
        _now = _from;
        Compute(_now);
    }

    /// <summary>Clears the filter's memory (not its settings).</summary>
    public void ClearState()
    {
        _s0 = 0f;
        _ic1A = _ic2A = 0f;
        _ic1B = _ic2B = 0f;
        _ic1C = _ic2C = 0f;
    }

    /// <summary>Filters samples in place.</summary>
    /// <param name="samples">The samples.</param>
    public void Process(Span<float> samples)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = Tick(samples[i]);
        }
    }

    /// <summary>Filters one channel of interleaved audio in place.</summary>
    /// <param name="buffer">The interleaved audio.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="stride">The buffer's channel count.</param>
    /// <param name="frames">How many frames.</param>
    public void Process(Span<float> buffer, int channel, int stride, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            var index = i * stride + channel;
            buffer[index] = Tick(buffer[index]);
        }
    }

    /// <summary>One sample through the filter.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The output.</returns>
    public float Tick(float x)
    {
        if (!_active)
        {
            return x;
        }

        if (_glidePosition < _glideLength)
        {
            if (_glidePosition % UpdateInterval == 0)
            {
                var t = _glidePosition / (float)_glideLength;
                var mix = _fromNone ? Math.Min(1f, t / MixPortion)
                    : _toNone ? Math.Max(0f, (t - (1f - MixPortion)) / MixPortion)
                    : t;
                _now = Interpolate(_from, _to, t, mix);
                Compute(_now);
            }

            if (++_glidePosition == _glideLength)
            {
                Settle(); // the target exactly, from the next sample on
            }
        }

        // The one-pole (TPT): v = (x - s)·G, lp = v + s, s = lp + v.
        var v = (x - _s0) * _onePoleG;
        var lp = v + _s0;
        _s0 = lp + v;
        var y = lp + _onePoleMix * (x - lp);

        // Two state-variable low-pass sections (TPT).
        var v3 = y - _ic2A;
        var v1 = _a1A * _ic1A + _a2A * v3;
        var v2 = _ic2A + _a2A * _ic1A + _a3A * v3;
        _ic1A = 2f * v1 - _ic1A;
        _ic2A = 2f * v2 - _ic2A;
        y = v2 + _mixA * (y - v2);

        v3 = y - _ic2B;
        v1 = _a1B * _ic1B + _a2B * v3;
        v2 = _ic2B + _a2B * _ic1B + _a3B * v3;
        _ic1B = 2f * v1 - _ic1B;
        _ic2B = 2f * v2 - _ic2B;
        y = v2 + _mixB * (y - v2);

        // The panel resonance: a bell, y + m·band.
        v3 = y - _ic2C;
        v1 = _a1C * _ic1C + _a2C * v3;
        v2 = _ic2C + _a2C * _ic1C + _a3C * v3;
        _ic1C = 2f * v1 - _ic1C;
        _ic2C = 2f * v2 - _ic2C;
        y += _bellM * v1;

        if (++_counter % FlushInterval == 0)
        {
            Flush();
        }

        return y * _gain;
    }

    /// <summary>
    /// The magnitude response the barrier is designed to have at a frequency, linear - the digital
    /// (bilinear) Butterworth low-pass, the level drop and the panel resonance, as this filter realises
    /// them at <paramref name="sampleRate"/>. For tests and for drawing the curve.
    /// </summary>
    /// <param name="barrier">The barrier.</param>
    /// <param name="hz">The frequency, Hz.</param>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <returns>The magnitude.</returns>
    public static double DesignMagnitude(AcousticBarrier barrier, double hz, int sampleRate)
    {
        var fc = Math.Min(barrier.CutoffHz, 0.45 * sampleRate);
        var ratio = Math.Tan(Math.PI * hz / sampleRate) / Math.Tan(Math.PI * fc / sampleRate);
        var order = (int)barrier.Slope;
        var magnitude = 1.0 / Math.Sqrt(1.0 + Math.Pow(ratio, 2 * order));
        if (barrier.HasPanelResonance)
        {
            // The bell's prototype, warped the same way: y = x + k(A² - 1)·band with band(s) = s / (s² + k·s + 1),
            // so H(s) = (s² + k·A²·s + 1) / (s² + k·s + 1), whose magnitude at the centre is A².
            var f0 = Math.Min(barrier.PanelResonanceHz, 0.45 * sampleRate);
            var w = Math.Tan(Math.PI * hz / sampleRate) / Math.Tan(Math.PI * f0 / sampleRate);
            var a = Math.Pow(10.0, barrier.PanelResonanceGainDecibels / 40.0);
            var k = 1.0 / (barrier.PanelResonanceQ * a);
            var re = 1.0 - w * w;
            var numerator = Math.Sqrt(re * re + Math.Pow(k * a * a * w, 2));
            var denominator = Math.Sqrt(re * re + Math.Pow(k * w, 2));
            magnitude *= numerator / denominator;
        }

        return magnitude * Math.Pow(10.0, -barrier.LevelDropDecibels / 20.0);
    }

    private void Settle()
    {
        _now = _to;
        _from = _to;
        _glideLength = _glidePosition = 0;
        if (_to.None)
        {
            _active = false;
            ClearState();
            return;
        }

        Compute(_now);
    }

    private void Flush()
    {
        if (MathF.Abs(_s0) < FlushBelow) _s0 = 0f;
        if (MathF.Abs(_ic1A) < FlushBelow) _ic1A = 0f;
        if (MathF.Abs(_ic2A) < FlushBelow) _ic2A = 0f;
        if (MathF.Abs(_ic1B) < FlushBelow) _ic1B = 0f;
        if (MathF.Abs(_ic2B) < FlushBelow) _ic2B = 0f;
        if (MathF.Abs(_ic1C) < FlushBelow) _ic1C = 0f;
        if (MathF.Abs(_ic2C) < FlushBelow) _ic2C = 0f;
    }

    private void Compute(in Shape shape)
    {
        var g = Warp(MathF.Exp(shape.LogCutoff));
        _onePoleG = g / (1f + g);
        _onePoleMix = shape.OnePoleMix;
        Section(g, shape.QA, out _a1A, out _a2A, out _a3A);
        _mixA = shape.MixA;
        Section(g, shape.QB, out _a1B, out _a2B, out _a3B);
        _mixB = shape.MixB;

        // The bell (constant-Q peaking, a state-variable band output scaled): A = 10^(dB/40),
        // k = 1/(Q·A), output = x + k(A² - 1)·band.
        var a = MathF.Pow(10f, shape.BellDb / 40f);
        var k = 1f / (shape.BellQ * a);
        var gb = Warp(MathF.Exp(shape.BellLogHz));
        var a1 = 1f / (1f + gb * (gb + k));
        _a1C = a1;
        _a2C = gb * a1;
        _a3C = gb * _a2C;
        _bellM = k * (a * a - 1f);

        _gain = MathF.Pow(10f, -shape.LevelDb / 20f);
    }

    private float Warp(float hz) => MathF.Tan(MathF.PI * Math.Clamp(hz, 1f, _maximumHz) / _sampleRate);

    private static void Section(float g, float q, out float a1, out float a2, out float a3)
    {
        var k = 1f / q;
        a1 = 1f / (1f + g * (g + k));
        a2 = g * a1;
        a3 = g * a2;
    }

    private static Shape NoneShape() => new()
    {
        None = true,
        LogCutoff = MathF.Log(1000f),
        OnePoleMix = 1f,
        QA = QOrder2,
        MixA = 1f,
        QB = QOrder2,
        MixB = 1f,
        LevelDb = 0f,
        BellLogHz = MathF.Log(1000f),
        BellQ = 1f,
        BellDb = 0f,
    };

    private static Shape ShapeOf(AcousticBarrier barrier)
    {
        var shape = NoneShape();
        shape.None = false;
        shape.LogCutoff = MathF.Log(barrier.CutoffHz);
        shape.LevelDb = barrier.LevelDropDecibels;
        switch (barrier.Slope)
        {
            case AcousticBarrierSlope.DecibelsPerOctave6:
                shape.OnePoleMix = 0f;
                shape.QA = float.NaN;
                shape.QB = float.NaN;
                break;
            case AcousticBarrierSlope.DecibelsPerOctave12:
                shape.QA = QOrder2;
                shape.MixA = 0f;
                shape.QB = float.NaN;
                break;
            case AcousticBarrierSlope.DecibelsPerOctave18:
                shape.OnePoleMix = 0f;
                shape.QA = QOrder3;
                shape.MixA = 0f;
                shape.QB = float.NaN;
                break;
            default:
                shape.QA = QOrder4A;
                shape.MixA = 0f;
                shape.QB = QOrder4B;
                shape.MixB = 0f;
                break;
        }

        if (barrier.HasPanelResonance)
        {
            shape.BellLogHz = MathF.Log(barrier.PanelResonanceHz);
            shape.BellQ = barrier.PanelResonanceQ;
            shape.BellDb = barrier.PanelResonanceGainDecibels;
        }
        else
        {
            shape.BellQ = float.NaN; // no resonance: frequency and Q follow the other end of a glide
        }

        Resolve(ref shape);
        return shape;
    }

    // A shape on its own: unused stages get harmless placeholder settings.
    private static void Resolve(ref Shape shape)
    {
        if (float.IsNaN(shape.QA))
        {
            shape.QA = QOrder2;
            shape.MixA = 1f;
        }

        if (float.IsNaN(shape.QB))
        {
            shape.QB = QOrder2;
            shape.MixB = 1f;
        }

        if (float.IsNaN(shape.BellQ))
        {
            shape.BellQ = 1f;
            shape.BellDb = 0f;
        }
    }

    // The two ends of a glide: what one end does not use (a stage straight through, no resonance) takes
    // the other end's frequency and Q, so only the parts that matter move; no barrier at all is a cutoff
    // at the top of the band with the other end's Qs.
    private void Pair(ref Shape from, ref Shape to)
    {
        var top = MathF.Log(_maximumHz);
        if (from.None)
        {
            from.LogCutoff = top;
            from.QA = to.QA;
            from.QB = to.QB;
            from.BellLogHz = to.BellLogHz;
            from.BellQ = to.BellQ;
            return;
        }

        if (to.None)
        {
            to.LogCutoff = top;
            to.QA = from.QA;
            to.QB = from.QB;
            to.BellLogHz = from.BellLogHz;
            to.BellQ = from.BellQ;
            return;
        }

        if (to.MixA >= 1f) to.QA = from.QA;
        else if (from.MixA >= 1f) from.QA = to.QA;
        if (to.MixB >= 1f) to.QB = from.QB;
        else if (from.MixB >= 1f) from.QB = to.QB;
        if (to.BellDb <= 0f)
        {
            to.BellLogHz = from.BellLogHz;
            to.BellQ = from.BellQ;
        }
        else if (from.BellDb <= 0f)
        {
            from.BellLogHz = to.BellLogHz;
            from.BellQ = to.BellQ;
        }
    }

    private static Shape Interpolate(in Shape a, in Shape b, float t, float mix)
    {
        static float L(float x, float y, float t) => x + (y - x) * t;
        return new Shape
        {
            None = false,
            LogCutoff = L(a.LogCutoff, b.LogCutoff, t),
            OnePoleMix = L(a.OnePoleMix, b.OnePoleMix, mix),
            QA = L(a.QA, b.QA, t),
            MixA = L(a.MixA, b.MixA, mix),
            QB = L(a.QB, b.QB, t),
            MixB = L(a.MixB, b.MixB, mix),
            LevelDb = L(a.LevelDb, b.LevelDb, t),
            BellLogHz = L(a.BellLogHz, b.BellLogHz, t),
            BellQ = L(a.BellQ, b.BellQ, t),
            BellDb = L(a.BellDb, b.BellDb, t),
        };
    }
}
