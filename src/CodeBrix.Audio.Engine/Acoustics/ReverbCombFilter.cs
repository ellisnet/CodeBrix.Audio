// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

namespace CodeBrix.Audio.Engine.Acoustics; //was previously: MeltySynth and SoundFlow.Modifiers

/// <summary>
/// Freeverb's lowpass-feedback comb filter: a delay line whose output is fed back through a one-pole
/// lowpass (the "damping") scaled by the feedback gain. The one comb both Freeverb arrangements of <see cref="Reverberator"/> are built from.
/// </summary>
/// <remarks>
/// <para>
/// DO NOT TIDY THE ARITHMETIC. The fixed-length kernels below reproduce, operation for operation, the
/// code the two reverbs had before they were merged (CodeBrix.Audio's <c>Synth.Reverb</c> and the
/// Engine's <c>AlgorithmicReverbModifier</c>); the frozen-copy fences demand the same bits. A comb is a
/// recursion, so a reordered addition changes every sample after it.
/// </para>
/// <para>
/// The two arrangements differed in exactly three ways, which are now settings rather than copies:
/// <c>Synth.Reverb</c> flushes values under 1e-6 to zero (its denormal guard) and the modifier does not
/// (<c>flushDenormals</c>); <c>Synth.Reverb</c> processes whole blocks (<see cref="Process(float[], float[], int)"/>)
/// and the modifier one sample at a time (<see cref="Process(float)"/>); and only the modifier's combs
/// are MODULATED - their delay swept by a slow LFO while they run (<see cref="Modulated"/>,
/// <see cref="SetDelay"/>).
/// </para>
/// <para>
/// A MODULATED COMB (a deliberate, approved sound change of the modifier from the code it replaced)
/// owns ONE line, allocated once at its maximum length, and reads it through a fractional,
/// third-order Lagrange tap at whatever delay was last set. Changing the delay neither allocates nor
/// discards anything: the tail rings on at the decay its loop gain implies, and the sweep glides
/// without zipper noise. (The code it replaced reallocated and CLEARED the comb on every whole-sample
/// change of its length - an allocation on the audio thread that also cut the tail off about half a
/// second in, whatever the room size.) A four-point Lagrange interpolator never has a gain above one at
/// any frequency or fraction, so a comb that was stable unmodulated stays stable modulated; at a whole
/// number of samples it reads the line exactly.
/// </para>
/// <para>
/// WHERE LATER STAGES WENT. Per-band decay and feedback-matrix mixing did not go into this comb: they
/// are the location arrangement's own tank (ReverbFeedbackDelayNetwork), so the two
/// legacy kernels here stay exactly as they were.
/// </para>
/// </remarks>
internal sealed class ReverbCombFilter
{
    private const float DenormalFloor = 1.0E-6F;

    /// <summary>The shortest delay a modulated comb may be set to (its four-point tap needs two samples).</summary>
    public const float MinimumModulatedDelay = 2f;

    private readonly bool _flushDenormals;
    private readonly bool _modulated;
    private readonly float _maximumDelay;

    private readonly float[] _buffer;
    private int _bufferIndex;
    private float _filterStore;
    private float _delay;

    private float _feedback;
    private float _damp1;
    private float _damp2;

    /// <summary>Creates a fixed-length comb (the send arrangement's, and Freeverb's own).</summary>
    /// <param name="length">The delay in samples, used as given.</param>
    /// <param name="flushDenormals">Whether values under 1e-6 are flushed to zero (Synth.Reverb's guard).</param>
    public ReverbCombFilter(int length, bool flushDenormals)
    {
        _buffer = new float[length];
        _flushDenormals = flushDenormals;
        _delay = length;
        _maximumDelay = length;
    }

    private ReverbCombFilter(float delay, bool flushDenormals, int maximumDelay)
    {
        _maximumDelay = Math.Max(MinimumModulatedDelay, maximumDelay);
        _buffer = new float[(int)_maximumDelay + 4];
        _flushDenormals = flushDenormals;
        _modulated = true;
        _delay = Math.Clamp(delay, MinimumModulatedDelay, _maximumDelay);
    }

    /// <summary>
    /// Creates a modulated comb: one line of <paramref name="maximumDelay"/> (plus the tap's margin),
    /// allocated here and never again, read at a fractional delay that <see cref="SetDelay"/> may move
    /// at any time.
    /// </summary>
    /// <param name="delay">The starting delay in (fractional) samples; clamped to 2 .. the maximum.</param>
    /// <param name="flushDenormals">Whether values under 1e-6 are flushed to zero.</param>
    /// <param name="maximumDelay">The longest delay <see cref="SetDelay"/> may set.</param>
    /// <returns>The comb.</returns>
    public static ReverbCombFilter Modulated(float delay, bool flushDenormals, int maximumDelay) =>
        new(delay, flushDenormals, maximumDelay);

    /// <summary>The current delay in whole samples (a modulated comb's fractional delay, truncated).</summary>
    public int Length => _modulated ? (int)_delay : _buffer.Length;

    /// <summary>The current delay in (possibly fractional) samples.</summary>
    public float Delay => _delay;

    /// <summary>Whether this is a modulated comb.</summary>
    public bool IsModulated => _modulated;

    /// <summary>How many samples the line holds; a modulated comb's never changes.</summary>
    public int Capacity => _buffer.Length;

    /// <summary>The loop gain.</summary>
    public float Feedback
    {
        get => _feedback;
        set => _feedback = value;
    }

    /// <summary>The damping one-pole's coefficient; the input side gets one minus it.</summary>
    public float Damp
    {
        get => _damp1;
        set
        {
            _damp1 = value;
            _damp2 = 1F - value;
        }
    }

    /// <summary>Clears the line and the damping filter. The write position is kept, as it always was.</summary>
    public void Mute()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        _filterStore = 0F;
    }

    /// <summary>
    /// Moves a modulated comb's read tap, clamped to 2 .. the maximum. Allocates nothing and keeps the
    /// line's contents: the tail rings on through the change.
    /// </summary>
    /// <param name="delay">The new delay in (fractional) samples.</param>
    /// <exception cref="InvalidOperationException">The comb is a fixed-length one.</exception>
    public void SetDelay(float delay)
    {
        if (!_modulated)
        {
            throw new InvalidOperationException("Only a modulated comb's delay can change.");
        }

        _delay = Math.Clamp(delay, MinimumModulatedDelay, _maximumDelay);
    }

    /// <summary>
    /// The block kernel (fixed-length combs): runs <paramref name="count"/> samples of
    /// <paramref name="inputBlock"/> through the comb and ADDS its output into <paramref name="outputBlock"/>.
    /// </summary>
    public void Process(float[] inputBlock, float[] outputBlock, int count)
    {
        var buffer = _buffer;
        var blockIndex = 0;
        while (blockIndex < count)
        {
            if (_bufferIndex == buffer.Length)
            {
                _bufferIndex = 0;
            }

            var srcRem = buffer.Length - _bufferIndex;
            var dstRem = count - blockIndex;
            var rem = Math.Min(srcRem, dstRem);

            for (var t = 0; t < rem; t++)
            {
                var blockPos = blockIndex + t;
                var bufferPos = _bufferIndex + t;

                var input = inputBlock[blockPos];

                // The denormal guard: the original Freeverb tests the bit pattern; MeltySynth found a
                // plain Math.Abs comparison faster.
                var output = buffer[bufferPos];
                if (_flushDenormals && MathF.Abs(output) < DenormalFloor)
                {
                    output = 0F;
                }

                _filterStore = (output * _damp2) + (_filterStore * _damp1);
                if (_flushDenormals && MathF.Abs(_filterStore) < DenormalFloor)
                {
                    _filterStore = 0F;
                }

                buffer[bufferPos] = input + (_filterStore * _feedback);
                outputBlock[blockPos] += output;
            }

            _bufferIndex += rem;
            blockIndex += rem;
        }
    }

    /// <summary>The sample kernel: one sample in, the comb's output for it out.</summary>
    public float Process(float input)
    {
        if (_modulated)
        {
            return ProcessModulated(input);
        }

        var buffer = _buffer;
        var index = _bufferIndex;
        if (index >= buffer.Length)
        {
            index = 0; // only after the block kernel left it at the end
        }

        var output = buffer[index];
        if (_flushDenormals && MathF.Abs(output) < DenormalFloor)
        {
            output = 0F;
        }

        _filterStore = (output * _damp2) + (_filterStore * _damp1);
        if (_flushDenormals && MathF.Abs(_filterStore) < DenormalFloor)
        {
            _filterStore = 0F;
        }

        buffer[index] = input + _filterStore * _feedback;

        index++;
        _bufferIndex = index == buffer.Length ? 0 : index;
        return output;
    }

    // The modulated kernel: the same loop as the fixed one, with the delayed sample read through the
    // fractional tap instead of at the write position. The frozen modifier copy carries exactly this
    // arithmetic (see its header) - change one, change both.
    private float ProcessModulated(float input)
    {
        var buffer = _buffer;
        var index = _bufferIndex;

        var output = ReadTap(buffer, index, _delay);
        if (_flushDenormals && MathF.Abs(output) < DenormalFloor)
        {
            output = 0F;
        }

        _filterStore = (output * _damp2) + (_filterStore * _damp1);
        if (_flushDenormals && MathF.Abs(_filterStore) < DenormalFloor)
        {
            _filterStore = 0F;
        }

        buffer[index] = input + _filterStore * _feedback;

        index++;
        _bufferIndex = index == buffer.Length ? 0 : index;
        return output;
    }

    /// <summary>
    /// Reads a line <paramref name="delay"/> samples behind the write position (the sample written that
    /// many samples ago, fractional delays interpolated) with a four-point, third-order Lagrange
    /// interpolator on the samples at whole delays <c>d-1 .. d+2</c>. Exact at a whole delay.
    /// </summary>
    /// <param name="buffer">The circular line.</param>
    /// <param name="writeIndex">Where the current sample is about to be written.</param>
    /// <param name="delay">The delay, at least 2 and at most the line's length minus 3.</param>
    /// <returns>The delayed sample.</returns>
    internal static float ReadTap(float[] buffer, int writeIndex, float delay)
    {
        var length = buffer.Length;
        var whole = (int)delay;
        var f = delay - whole;

        var i0 = writeIndex - whole + 1; // the sample at delay (whole - 1)
        if (i0 < 0) i0 += length;
        var i1 = i0 == 0 ? length - 1 : i0 - 1;
        var i2 = i1 == 0 ? length - 1 : i1 - 1;
        var i3 = i2 == 0 ? length - 1 : i2 - 1;

        var fm1 = f - 1f;
        var fm2 = f - 2f;
        var fp1 = f + 1f;
        var h0 = -f * fm1 * fm2 * (1f / 6f);
        var h1 = fp1 * fm1 * fm2 * 0.5f;
        var h2 = -fp1 * f * fm2 * 0.5f;
        var h3 = fp1 * f * fm1 * (1f / 6f);

        return h0 * buffer[i0] + h1 * buffer[i1] + h2 * buffer[i2] + h3 * buffer[i3];
    }
}
