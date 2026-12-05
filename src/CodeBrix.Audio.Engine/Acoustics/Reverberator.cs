// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

namespace CodeBrix.Audio.Engine.Acoustics; //was previously: MeltySynth and SoundFlow.Modifiers

/// <summary>
/// THE ONE REVERB of the CodeBrix.Audio family. CodeBrix.Audio's public <c>Synth.Reverb</c> (the
/// SoundFont and General MIDI synthesizers' reverb, and through it the Decent Sampler reverb effect) and
/// the Engine's public <c>AlgorithmicReverbModifier</c> are fronts over it; the partitioned convolution
/// beside it (<see cref="PartitionedConvolver"/>) is the Decent Sampler convolution effect's engine.
/// </summary>
/// <remarks>
/// <para>
/// It began as two copies of Freeverb that had drifted apart. Both
/// arrangements are now configurations of this one class (<see cref="ReverbConfiguration"/>), and each
/// reproduces the code it replaced bit for bit - fenced, on the same machine, against test-only frozen
/// copies of the pre-merge code (ReverbFrozenCopyTests, AlgorithmicReverbModifierFrozenCopyTests).
/// A FIX TO THE REVERB GOES HERE (or in <see cref="ReverbCombFilter"/> / <see cref="ReverbAllPassFilter"/>),
/// once, for every user. A fix that changes the sound of an existing user must be a new opt-in setting,
/// never a change to a legacy configuration - unless the owner approves it as a deliberate sound change,
/// as he did for the two per-channel fixes recorded under KNOWN LEGACY QUIRKS below.
/// </para>
/// <para>
/// DO NOT TIDY THE ARITHMETIC. Float operations are reproduced in their original order and shape
/// (including the constant expressions, which the compiler folds), because a comb network is a
/// recursion and one reordered addition changes every sample after it.
/// </para>
/// <para>
/// THE SIGNAL PATH of the two legacy (Freeverb) arrangements:
/// </para>
/// <list type="number">
/// <item>Input: the mono send, or the channel's own sample scaled by <see cref="ReverbTunings.FixedGain"/>.</item>
/// <item>Pre-delay (the per-channel arrangement).</item>
/// <item>Tank: <see cref="ReverbTank"/>'s combs then all-passes.</item>
/// <item>Output stage: the send arrangement's width cross-mix, or the per-channel arrangement's
/// early/tail mix, wet/dry blend and channel spread.</item>
/// </list>
/// <para>
/// THE LOCATION ARRANGEMENT (<see cref="ReverbArrangement.Location"/>, added after the merge) is where the
/// enhancement stages went, so the legacy arrangements stay exactly as they were:
/// <see cref="ReverbLocationStages"/> holds a generalised pre-delay, box-room early reflections
/// (<see cref="EarlyReflectionPattern"/>), true all-pass diffusion, the feedback-matrix tank with per-band
/// decay (<see cref="ReverbFeedbackDelayNetwork"/>), echo taps and resonances in parallel, and
/// <see cref="PartitionedConvolver"/> (through <see cref="ReverbConvolution"/>) for convolution and
/// hybrid locations. It is driven by an <see cref="AcousticLocation"/>.
/// </para>
/// <para>
/// KNOWN LEGACY QUIRKS - TWO FIXED when the reverbs were merged, approved as a deliberate sound change of
/// the per-channel arrangement (the Engine's <c>AlgorithmicReverbModifier</c>, with its sample-rate
/// scaling off or on), with no opt-in flag. The send arrangement (<c>Synth.Reverb</c>: the SoundFont and
/// General MIDI synthesizers and the Decent Sampler reverb) was never affected and is still bit for bit
/// what it was. (1) The modulation changed a comb's whole-sample length every few hundred milliseconds,
/// and every change REALLOCATED and cleared that comb - an allocation on the audio thread, and since
/// the eight combs each changed within the first half second or so, the tail died there whatever the
/// room size. Now each comb is a modulated one (<see cref="ReverbCombFilter.Modulated"/>): one line
/// allocated at its maximum length, read through a fractional tap that the LFO moves smoothly, so the
/// tail decays at the rate the room size sets and nothing allocates. (2) A pre-delay of exactly 100 ms
/// equalled the pre-delay line's length and wrapped round to no delay at all; the line is now one
/// sample longer, so 100 ms is 100 ms. Shorter pre-delays read exactly the samples they always did.
/// Saved projects load as before; they now keep their tail.
/// </para>
/// <para>
/// Nothing here is thread-safe beyond what the fronts always offered: one rendering thread, settings
/// written between samples. <see cref="SetTuningScale"/> builds the new tanks before publishing them
/// with one reference write, so the rendering thread sees either the old set or the new one.
/// </para>
/// </remarks>
internal sealed class Reverberator
{
    // The per-channel arrangement's LFO. They are constants on purpose: the phase increment
    // "2 * MathF.PI * ModulationRate / rate" is partly folded by the compiler, and the fences hold it to
    // the exact folding the modifier always had.
    private const float ModulationRate = 0.1f; // Modulation rate in Hz
    private const float ModulationDepth = 0.005f; // Modulation depth

    /// <summary>The longest pre-delay the per-channel arrangement holds, in milliseconds.</summary>
    public const float MaximumPreDelayMilliseconds = 100f;

    private readonly ReverbConfiguration _configuration;
    private readonly int _sampleRate;
    private readonly int _channelCount;

    private ReverbTank[] _tanks;
    private ReverbTuningScale _tuningScale;
    private float _feedback;
    private float _damp;

    // Send arrangement output stage.
    private float _wet1;
    private float _wet2;

    // Per-channel arrangement state.
    private float _wet;
    private float _width;
    private float _mix;
    private int _preDelaySamples;
    private readonly float[][] _preDelayBuffers;
    private readonly int[] _preDelayIndices;
    private readonly float[] _lfoPhase;

    // The location arrangement.
    private readonly ReverbLocationStages? _locationStages;

    /// <summary>Creates the reverb in one configuration.</summary>
    /// <param name="configuration">The arrangement and its settings.</param>
    public Reverberator(ReverbConfiguration configuration)
    {
        _configuration = configuration;
        _sampleRate = configuration.SampleRate;
        _tuningScale = configuration.TuningScale;

        if (configuration.Arrangement == ReverbArrangement.Location)
        {
            var location = configuration.AcousticLocation
                ?? throw new ArgumentException("The location arrangement needs a location.", nameof(configuration));
            _locationStages = new ReverbLocationStages(location, _sampleRate, configuration.Channels, configuration.EarlyReflections);
            _channelCount = _locationStages.Channels;
            _preDelayBuffers = [];
            _preDelayIndices = [];
            _lfoPhase = [];
            _tanks = [];
            return;
        }

        if (configuration.Arrangement == ReverbArrangement.MonoSendStereo)
        {
            _channelCount = 2;
            _preDelayBuffers = [];
            _preDelayIndices = [];
            _lfoPhase = [];
        }
        else
        {
            var numChannels = Math.Max(0, configuration.Channels);
            _channelCount = numChannels;

            // The longest pre-delay (100 ms) is a delay of MaxPreDelaySamples, so the line holds one
            // sample more: a line exactly that long wrapped a 100 ms pre-delay round to no delay at all
            // (fixed 2026-12-04 with the modulation fix, approved as a sound change). Shorter
            // pre-delays read the very same samples as before.
            var maxPreDelaySamples = Math.Max((int)(_sampleRate * 0.1f), (int)(MaximumPreDelayMilliseconds * _sampleRate / 1000f));
            maxPreDelaySamples = Math.Max(1, maxPreDelaySamples) + 1;

            _preDelayBuffers = new float[numChannels][];
            for (var channel = 0; channel < numChannels; channel++)
            {
                _preDelayBuffers[channel] = new float[maxPreDelaySamples];
            }

            _preDelayIndices = new int[numChannels];

            _lfoPhase = new float[numChannels];
            for (var channel = 0; channel < numChannels; channel++)
            {
                _lfoPhase[channel] = (numChannels > 0) ? channel * (MathF.PI / numChannels) : 0;
            }
        }

        _tanks = BuildTanks(_tuningScale);
    }

    /// <summary>The configuration it was built with (its tuning scale may since have changed).</summary>
    public ReverbConfiguration Configuration => _configuration;

    /// <summary>How the delay lengths currently follow the rate.</summary>
    public ReverbTuningScale TuningScale => _tuningScale;

    /// <summary>The tanks, for the tests: two for the send arrangement, one per channel otherwise.</summary>
    internal ReverbTank[] Tanks => _tanks;

    /// <summary>The pre-delay in samples the per-channel arrangement applies.</summary>
    public int PreDelaySamples => _preDelaySamples;

    /// <summary>Sets every comb's loop gain and damping.</summary>
    /// <param name="feedback">The loop gain.</param>
    /// <param name="damp">The damping coefficient.</param>
    public void SetDecay(float feedback, float damp)
    {
        _feedback = feedback;
        _damp = damp;

        foreach (var tank in _tanks)
        {
            tank.SetDecay(feedback, damp);
        }
    }

    /// <summary>Clears every line of every tank. Write positions and settings are kept.</summary>
    public void Mute()
    {
        foreach (var tank in _tanks)
        {
            tank.Mute();
        }
    }

    /// <summary>
    /// Changes how the delay lengths follow the rate. Builds fresh tanks (empty lines, current decay)
    /// and publishes them in one write; the pre-delay and LFO are not disturbed.
    /// </summary>
    /// <param name="scale">The new scale.</param>
    public void SetTuningScale(ReverbTuningScale scale)
    {
        if (scale == _tuningScale)
        {
            return;
        }

        var tanks = BuildTanks(scale);
        foreach (var tank in tanks)
        {
            tank.SetDecay(_feedback, _damp);
        }

        _tuningScale = scale;
        Volatile.Write(ref _tanks, tanks);
    }

    // ---- The send arrangement ----------------------------------------------------------------------

    /// <summary>Sets the send arrangement's output cross-mix: left = L*wet1 + R*wet2, and mirrored.</summary>
    /// <param name="wet1">The same-side gain.</param>
    /// <param name="wet2">The cross gain.</param>
    public void SetStereoMix(float wet1, float wet2)
    {
        _wet1 = wet1;
        _wet2 = wet2;
    }

    /// <summary>
    /// The send arrangement: reverberates the first <paramref name="count"/> samples of the mono send
    /// into the two outputs, which are OVERWRITTEN over those samples.
    /// </summary>
    public void ProcessSend(float[] input, float[] outputLeft, float[] outputRight, int count)
    {
        if (count <= 0)
        {
            return;
        }

        var tanks = _tanks;

        Array.Clear(outputLeft, 0, count);
        Array.Clear(outputRight, 0, count);

        tanks[0].ProcessBlock(input, outputLeft, count);
        tanks[1].ProcessBlock(input, outputRight, count);

        // With the default settings, we can skip this part.
        if (1F - _wet1 > 1.0E-3 || _wet2 > 1.0E-3)
        {
            for (var t = 0; t < count; t++)
            {
                var left = outputLeft[t];
                var right = outputRight[t];
                outputLeft[t] = left * _wet1 + right * _wet2;
                outputRight[t] = right * _wet1 + left * _wet2;
            }
        }
    }

    // ---- The per-channel arrangement ---------------------------------------------------------------

    /// <summary>The per-channel arrangement's wet level, 0 to 1 (the dry gets one minus it).</summary>
    public float Wet
    {
        get => _wet;
        set => _wet = value;
    }

    /// <summary>The per-channel arrangement's channel spread, 0 to 1.</summary>
    public float Width
    {
        get => _width;
        set => _width = value;
    }

    /// <summary>The per-channel arrangement's early-combs / full-tail mix, 0 to 1.</summary>
    public float Mix
    {
        get => _mix;
        set => _mix = value;
    }

    /// <summary>Sets the per-channel pre-delay, in milliseconds (the caller clamps).</summary>
    /// <param name="milliseconds">The pre-delay.</param>
    public void SetPreDelay(float milliseconds)
    {
        var samples = (int)(milliseconds * _sampleRate / 1000f);
        if (_preDelayBuffers.Length > 0)
        {
            samples = Math.Min(samples, _preDelayBuffers[0].Length - 1);
        }

        _preDelaySamples = samples;
    }

    /// <summary>
    /// The per-channel arrangement: one sample of one channel in, that channel's dry/wet blend out. A
    /// channel the arrangement does not have passes through untouched.
    /// </summary>
    public float ProcessInsert(float sample, int channel)
    {
        var tanks = _tanks;
        if (channel < 0 || channel >= _channelCount || channel >= tanks.Length)
            return sample;

        var lfo = 0f;
        if (_configuration.Modulation)
        {
            lfo = MathF.Sin(_lfoPhase[channel]) * ModulationDepth;
            _lfoPhase[channel] += 2 * MathF.PI * ModulationRate / _sampleRate;
            if (_lfoPhase[channel] > MathF.PI)
                _lfoPhase[channel] -= 2 * MathF.PI;
        }

        var input = sample * ReverbTunings.FixedGain;

        if (_configuration.PreDelay && _preDelaySamples > 0 && _preDelayBuffers[channel].Length > 0)
        {
            _preDelayBuffers[channel][_preDelayIndices[channel]] = input;
            input = _preDelayBuffers[channel][(_preDelayIndices[channel] - _preDelaySamples + _preDelayBuffers[channel].Length) % _preDelayBuffers[channel].Length];
            _preDelayIndices[channel] = (_preDelayIndices[channel] + 1) % _preDelayBuffers[channel].Length;
        }

        float earlyReflectionsOutput = 0;
        float reverbTailOutput = 0;

        var tank = tanks[channel];
        var combs = tank.Combs;
        var tunings = tank.CombTunings;

        for (var i = 0; i < combs.Length; i++)
        {
            var comb = combs[i];

            if (_configuration.Modulation)
            {
                var modulatedDelay = tunings[i] * (1 + lfo);
                comb.SetDelay(modulatedDelay);
            }

            var combOutput = comb.Process(input);
            if (i < ReverbTank.CombCount / 2)
                earlyReflectionsOutput += combOutput;
            reverbTailOutput += combOutput;
        }

        var allPasses = tank.AllPasses;
        for (var i = 0; i < allPasses.Length; i++)
        {
            reverbTailOutput = allPasses[i].Process(reverbTailOutput);
        }

        var mixedOutput = earlyReflectionsOutput * (1 - _mix) + reverbTailOutput * _mix;

        var spread = 0f;
        if (_channelCount > 1)
        {
            spread = _width * (channel - (_channelCount - 1) / 2f) / (_channelCount - 1);
        }

        return sample * (1 - _wet) + mixedOutput * _wet * (1 - spread);
    }

    // ---- The location arrangement ------------------------------------------------------------------

    /// <summary>The location arrangement's stages; null for the legacy arrangements.</summary>
    internal ReverbLocationStages? LocationStages => _locationStages;

    /// <summary>
    /// The location arrangement: reverberates <paramref name="count"/> samples of the mono send and ADDS
    /// the wet channels, scaled by a gain gliding from <paramref name="gainStart"/> to
    /// <paramref name="gainEnd"/>, into <paramref name="outputs"/> from <paramref name="offset"/>.
    /// </summary>
    public void ProcessLocation(ReadOnlySpan<float> send, float[][] outputs, int offset, int count, float gainStart = 1f, float gainEnd = 1f)
    {
        _locationStages!.Process(send, outputs, offset, count, gainStart, gainEnd);
    }

    // ---- Construction ------------------------------------------------------------------------------

    private ReverbTank[] BuildTanks(ReverbTuningScale scale)
    {
        if (_configuration.Arrangement == ReverbArrangement.MonoSendStereo)
        {
            return
            [
                BuildSendTank(scale, 0),
                BuildSendTank(scale, ReverbTunings.StereoSpread),
            ];
        }

        var tanks = new ReverbTank[_channelCount];
        for (var channel = 0; channel < _channelCount; channel++)
        {
            tanks[channel] = BuildChannelTank(scale, channel);
        }

        return tanks;
    }

    // A send tank: the published tunings plus a spread, each line taken to the rate.
    private ReverbTank BuildSendTank(ReverbTuningScale scale, int spread)
    {
        var flush = _configuration.FlushDenormals;
        var combs = new ReverbCombFilter[ReverbTank.CombCount];
        var tunings = new float[ReverbTank.CombCount];
        var allPasses = new ReverbAllPassFilter[ReverbTank.AllPassCount];

        for (var i = 0; i < combs.Length; i++)
        {
            var length = SendLength(scale, ReverbTunings.CombTunings[i] + spread);
            tunings[i] = length;
            combs[i] = new ReverbCombFilter(length, flush);
        }

        for (var i = 0; i < allPasses.Length; i++)
        {
            var length = SendLength(scale, ReverbTunings.AllPassTunings[i] + spread);
            allPasses[i] = new ReverbAllPassFilter(length, flush, ReverbTunings.AllPassFeedback);
        }

        return new ReverbTank(combs, tunings, allPasses);
    }

    private int SendLength(ReverbTuningScale scale, int tuning) => scale switch
    {
        ReverbTuningScale.ScaledRounded => ReverbTunings.ScaleRounded(_sampleRate, tuning),
        ReverbTuningScale.ScaledExact => (int)Math.Round(ReverbTunings.ScaleExact(_sampleRate, tuning)),
        _ => tuning,
    };

    // A per-channel tank: that channel's row of the table, clamped as the modifier always clamped.
    private ReverbTank BuildChannelTank(ReverbTuningScale scale, int channel)
    {
        var flush = _configuration.FlushDenormals;
        var combRow = ReverbTunings.ChannelCombTunings[channel % ReverbTunings.ChannelCombTunings.Length];
        var allPassRow = ReverbTunings.ChannelAllPassTunings[channel % ReverbTunings.ChannelAllPassTunings.Length];
        var maximum = MaximumCombDelay(scale);

        var combs = new ReverbCombFilter[ReverbTank.CombCount];
        var tunings = new float[ReverbTank.CombCount];
        var allPasses = new ReverbAllPassFilter[ReverbTank.AllPassCount];

        for (var i = 0; i < combs.Length; i++)
        {
            var combTuning = scale == ReverbTuningScale.Unscaled
                ? combRow[i]
                : ReverbTunings.ScaleExact(_sampleRate, combRow[i]);
            tunings[i] = combTuning;
            combs[i] = ReverbCombFilter.Modulated(combTuning, flush, maximum);
        }

        for (var i = 0; i < allPasses.Length; i++)
        {
            var delay = scale == ReverbTuningScale.Unscaled
                ? (int)allPassRow[i]
                : (int)Math.Round((double)allPassRow[i] * _sampleRate / ReverbTunings.ReferenceSampleRate);
            delay = Math.Clamp(delay, 1, maximum / 2);
            allPasses[i] = new ReverbAllPassFilter(delay, flush, ReverbTunings.AllPassFeedback);
        }

        return new ReverbTank(combs, tunings, allPasses);
    }

    private int MaximumCombDelay(ReverbTuningScale scale)
    {
        if (scale == ReverbTuningScale.Unscaled)
        {
            return ReverbTunings.MaximumCombDelaySamples;
        }

        var scaled = Math.Ceiling(
            (double)ReverbTunings.MaximumCombDelaySamples * _sampleRate / ReverbTunings.ReferenceSampleRate);
        return Math.Max(2, (int)scaled);
    }
}
