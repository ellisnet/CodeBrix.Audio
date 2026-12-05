// FROZEN REFERENCE COPY - TEST ONLY. NEVER "TIDY" THIS FILE.
//
// This is a verbatim copy of src/CodeBrix.Audio.Engine/Modifiers/AlgorithmicReverbModifier.cs as it
// stood on 2026-12-04, BEFORE its Freeverb was merged with CodeBrix.Audio's Synth/Reverb into one
// shared implementation (CodeBrix.Audio.Engine.Acoustics). The only edits are the usings this test
// project needs (the Engine has ImplicitUsings on, this project does not), the namespace, the class
// name (FrozenAlgorithmicReverbModifier), its visibility (internal), a "#nullable enable" so the
// Engine's annotations read as they did, and this header. The bit-identity fences demand that the
// live modifier still produces exactly these bits, on the same machine, for every input, channel
// layout and setting. Do not refactor, reformat, fix or "improve" anything in it.
//
// TWO DELIBERATE EXCEPTIONS, made 2026-12-04 together with the same changes to the live reverb
// (src/CodeBrix.Audio.Engine/Acoustics/ReverbCombFilter.cs and Reverberator.cs), approved by the owner
// as a deliberate sound change of the modifier (no opt-in flag):
//
//   1. CombFilter. It used to REALLOCATE and clear its buffer whenever the LFO moved its whole-sample
//      length (SetDelay(int)) - an allocation on the audio thread, and the tail cut off about half a
//      second in whatever the room size. It now allocates ONE buffer of MaxCombDelaySamples + 4 in its
//      constructor and reads it through a fractional, third-order Lagrange tap at the (clamped, float)
//      delay SetDelay(float) last set, so the tail rings on and the sweep glides. ProcessSample passes
//      the unrounded modulated delay. The read is the same arithmetic as the live ReadTap.
//   2. The pre-delay buffer is one sample longer than the longest pre-delay (and that longest is
//      computed the way the PreDelay setter computes 100 ms), so a pre-delay of exactly 100 ms really
//      delays by 100 ms instead of wrapping round to no delay. Shorter pre-delays read the same samples
//      as before.
//
// Everything else - the tunings, the LFO, the pre-delay arithmetic, the all-passes, the early/tail
// mix, the channel spread, clamping and the MIDI mapping - is still the pre-merge code verbatim, so
// the fence keeps meaning "the MERGE into the shared implementation changed nothing". The two fixes
// themselves are fenced by explicit new-behaviour tests (AlgorithmicReverbModifierTests: the tail
// decays as the room size implies, nothing allocates, 100 ms delays by 100 ms); and what did NOT
// change - the send arrangement - by ReverbFrozenCopyTests in CodeBrix.Audio.Tests.

#nullable enable

using System;
using CodeBrix.Audio.Engine.Abstracts;
using System.Runtime.CompilerServices;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Interfaces;
using CodeBrix.Audio.Engine.Midi.Enums;
using CodeBrix.Audio.Engine.Midi.Structs;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Tests.Frozen;

/// <summary>
/// Free-verb algorithmic reverb modifier.
/// </summary>
internal sealed class FrozenAlgorithmicReverbModifier : SoundModifier
{
    private const int NumCombs = 8;
    private const int NumAllPasses = 4;

    // Comb filters (indexed by channel, then by comb filter index)
    private CombFilter[][] _combFilters;

    // All-pass filters (indexed by channel, then by all-pass filter index)
    private AllPassFilter[][] _allPassFilters;

    private float _wet = 0.5f; // Wet/dry mix (0-1)
    private float _roomSize = 0.5f; // Room size (0-1)
    private float _damp = 0.5f; // Damping (0-1)
    private float _width = 1f; // Stereo width (0-1) - Now used for multichannel spread
    private float _preDelay; // Pre-delay time (in milliseconds)
    private float _mix = 0.5f; // Early reflection / reverb tail mix (0-1)
    private int _preDelaySamples;
    private float[][] _preDelayBuffers; // Pre-delay buffer per channel
    private int[] _preDelayIndices;

    // Modulation
    private const float ModulationRate = 0.1f; // Modulation rate in Hz (fixed for now)
    private const float ModulationDepth = 0.005f; // Modulation depth
    private float[] _modulatedCombTuning;
    private float[] _lfoPhase;
    
    private readonly AudioFormat _format;

    /// <inheritdoc />
    public override string Name { get; set; } = "Free-verb Algorithmic Reverb";

    // Default values for filter parameters (per channel)
    private static readonly float[][] CombTunings =
    [
        [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], // Channel 0
        [1139, 1211, 1298, 1379, 1445, 1514, 1580, 1640], // Channel 1
        [1150, 1222, 1311, 1392, 1460, 1529, 1597, 1657], // Channel 2 
        [1163, 1235, 1324, 1405, 1475, 1544, 1614, 1674], // Channel 3
        [1176, 1248, 1337, 1418, 1490, 1559, 1631, 1691], // Channel 4
        [1189, 1261, 1350, 1431, 1505, 1574, 1648, 1708], // Channel 5
        [1202, 1274, 1363, 1444, 1520, 1589, 1665, 1725], // Channel 6
        [1215, 1287, 1376, 1457, 1535, 1604, 1682, 1742]  // Channel 7
    ];

    private static readonly float[][] AllPassTunings =
    [
        [556, 441, 341, 225], // Channel 0
        [569, 454, 354, 238], // Channel 1
        [582, 467, 367, 251], // Channel 2
        [595, 480, 380, 264], // Channel 3
        [608, 493, 393, 277], // Channel 4
        [621, 506, 406, 290], // Channel 5
        [634, 519, 419, 303], // Channel 6
        [647, 532, 432, 316]  // Channel 7
    ];

    private const float FixedGain = 0.015f;
    private const int MaxCombDelaySamples = 8000; // Max delay for comb filters (e.g. ~180ms @ 44.1kHz)

    /// <summary>
    /// Initializes a new instance of the <see cref="FrozenAlgorithmicReverbModifier" /> class.
    /// </summary>
    public FrozenAlgorithmicReverbModifier(AudioFormat format)
    {
        _format = format;
        _combFilters = [];
        _allPassFilters = [];
        _preDelayBuffers = [];
        _preDelayIndices = [];
        _lfoPhase = [];
        _modulatedCombTuning = [];
        UpdateParameters();
    }

    /// <summary>
    /// Gets or sets the wet mix amount. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Wet", 0.0, 1.0)]
    public float Wet
    {
        get => _wet;
        set => _wet = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>
    /// Gets or sets the room size. Clamped between 0 and 1. Updates parameters when changed.
    /// </summary>
    [ControllableParameter("Room Size", 0.0, 1.0)]
    public float RoomSize
    {
        get => _roomSize;
        set
        {
            _roomSize = Math.Clamp(value, 0f, 1f);
            UpdateReverbSettings();
        }
    }

    /// <summary>
    /// Gets or sets the damping factor. Clamped between 0 and 1. Updates parameters when changed.
    /// </summary>
    [ControllableParameter("Damping", 0.0, 1.0)]
    public float Damp
    {
        get => _damp;
        set
        {
            _damp = Math.Clamp(value, 0f, 1f);
            UpdateReverbSettings();
        }
    }

    /// <summary>
    /// Gets or sets the stereo width. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Width", 0.0, 1.0)]
    public float Width
    {
        get => _width;
        set => _width = Math.Clamp(value, 0f, 1f);
    }

    /// <summary>
    /// Gets or sets the pre-delay time in milliseconds. Clamped between 0 and 100ms.
    /// </summary>
    [ControllableParameter("Pre-Delay", 0.0, 100.0)]
    public float PreDelay
    {
        get => _preDelay;
        set
        {
            _preDelay = Math.Clamp(value, 0f, 100f);
            _preDelaySamples = (int)(_preDelay * _format.SampleRate / 1000f);
        }
    }

    /// <summary>
    /// Gets or sets the wet/dry mix ratio. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Mix", 0.0, 1.0)]
    public float Mix
    {
        get => _mix;
        set => _mix = Math.Clamp(value, 0f, 1f);
    }

    /// <inheritdoc />
    public override void ProcessMidiMessage(MidiMessage message)
    {
        if (message.Command != MidiCommand.ControlChange) return;
        
        var value = message.ControllerValue / 127.0f;

        switch (message.ControllerNumber)
        {
            case 91: // Effects 1 Depth (Reverb Send/Wet)
                Wet = value;
                break;
            case 93: // Effects 3 Depth (Chorus/Decay)
                RoomSize = value;
                break;
            case 12: // Effect Control 1
                Damp = value;
                break;
            case 13: // Effect Control 2
                PreDelay = value * 100.0f; // Map 0-127 to 0-100ms
                break;
        }
    }

    private void UpdateReverbSettings()
    {
        foreach (var filter in _combFilters)
        {
            if (filter == null) continue;
            foreach (var innerFilter in filter)
            {
                if (innerFilter != null)
                {
                    innerFilter.Feedback = _roomSize;
                    innerFilter.Damp = _damp;
                }
            }
        }
    }

    private void UpdateParameters()
    {
        var numChannels = _format.Channels;
        var structureChanged = false;

        // Ensure filter arrays are the correct size
        if (_combFilters.Length != numChannels)
        {
            _combFilters = new CombFilter[numChannels][];
            _modulatedCombTuning = new float[numChannels * NumCombs];
            structureChanged = true;
        }

        if (_allPassFilters.Length != numChannels)
        {
            _allPassFilters = new AllPassFilter[numChannels][];
            structureChanged = true;
        }

        for (var channel = 0; channel < numChannels; channel++)
        {
            if (structureChanged || _combFilters[channel] == null || _combFilters[channel].Length != NumCombs)
            {
                var newChannelCombs = new CombFilter[NumCombs];
                for (var i = 0; i < NumCombs; i++)
                {
                    var combTuning = CombTunings[channel % CombTunings.Length][i];
                    _modulatedCombTuning[channel * NumCombs + i] = combTuning;
                    newChannelCombs[i] = new CombFilter(combTuning)
                    {
                        Feedback = _roomSize,
                        Damp = _damp
                    };
                }
                _combFilters[channel] = newChannelCombs;
            }
            else
            {
                 for (var i = 0; i < NumCombs; i++)
                 {
                    _modulatedCombTuning[channel * NumCombs + i] = CombTunings[channel % CombTunings.Length][i];
                    _combFilters[channel][i].Feedback = _roomSize;
                    _combFilters[channel][i].Damp = _damp;
                 }
            }

            if (structureChanged || _allPassFilters[channel] == null || _allPassFilters[channel].Length != NumAllPasses)
            {
                var newChannelAllPass = new AllPassFilter[NumAllPasses];
                for (var i = 0; i < NumAllPasses; i++)
                {
                    newChannelAllPass[i] = new AllPassFilter((int)AllPassTunings[channel % AllPassTunings.Length][i]);
                }
                _allPassFilters[channel] = newChannelAllPass;
            }
        }

        var maxPreDelaySamples = Math.Max((int)(_format.SampleRate * 0.1f), (int)(100f * _format.SampleRate / 1000f)); // Max 100ms
        maxPreDelaySamples = Math.Max(1, maxPreDelaySamples) + 1; // Ensure at least 1 sample; one more so 100 ms fits

        if (structureChanged || _preDelayBuffers.Length != numChannels || (_preDelayBuffers.Length > 0 && (_preDelayBuffers[0] == null || _preDelayBuffers[0].Length != maxPreDelaySamples)))
        {
            _preDelayBuffers = new float[numChannels][];
            for (var channel = 0; channel < numChannels; channel++)
            {
                _preDelayBuffers[channel] = new float[maxPreDelaySamples];
            }
        }

        if (structureChanged || _preDelayIndices.Length != numChannels)
        {
            _preDelayIndices = new int[numChannels]; // Resets to 0
        }

        if (structureChanged || _lfoPhase.Length != numChannels)
        {
            var newLfoPhase = new float[numChannels];
            for (var channel = 0; channel < numChannels; channel++)
            {
                newLfoPhase[channel] = (numChannels > 0) ? channel * (MathF.PI / numChannels) : 0;
            }
            _lfoPhase = newLfoPhase;
        }

        // Update preDelaySamples based on current sample rate if not explicitly set yet
        if (_preDelaySamples == 0 && _preDelay > 0)
        {
             _preDelaySamples = (int)(_preDelay * _format.SampleRate / 1000f);
        }
    }

    /// <inheritdoc />
    public override float ProcessSample(float sample, int channel)
    {
        if (channel < 0 || channel >= _format.Channels || channel >= _combFilters.Length)
            return sample;

        var lfo = MathF.Sin(_lfoPhase[channel]) * ModulationDepth;
        _lfoPhase[channel] += 2 * MathF.PI * ModulationRate / _format.SampleRate;
        if (_lfoPhase[channel] > MathF.PI)
            _lfoPhase[channel] -= 2 * MathF.PI;

        var input = sample * FixedGain;

        if (_preDelaySamples > 0 && _preDelayBuffers[channel].Length > 0)
        {
            _preDelayBuffers[channel][_preDelayIndices[channel]] = input;
            input = _preDelayBuffers[channel][(_preDelayIndices[channel] - _preDelaySamples + _preDelayBuffers[channel].Length) % _preDelayBuffers[channel].Length];
            _preDelayIndices[channel] = (_preDelayIndices[channel] + 1) % _preDelayBuffers[channel].Length;
        }


        float earlyReflectionsOutput = 0;
        float reverbTailOutput = 0;

        var channelCombs = _combFilters[channel];
        if (channelCombs == null) return sample; // Should not happen if UpdateParameters is correct

        for (var i = 0; i < NumCombs; i++)
        {
            var comb = channelCombs[i];
            if (comb == null) continue; // Should not happen

            var modulatedDelay = _modulatedCombTuning[channel * NumCombs + i] * (1 + lfo);
            comb.SetDelay(modulatedDelay);

            var combOutput = comb.Process(input);
            if (i < NumCombs / 2)
                earlyReflectionsOutput += combOutput;
            reverbTailOutput += combOutput;
        }

        var channelAllPasses = _allPassFilters[channel];
        if (channelAllPasses == null) return sample; // Should not happen

        for (var i = 0; i < NumAllPasses; i++)
        {
            var allPass = channelAllPasses[i];
            if (allPass == null) continue; // Should not happen
            reverbTailOutput = allPass.Process(reverbTailOutput);
        }

        var mixedOutput = earlyReflectionsOutput * (1 - _mix) + reverbTailOutput * _mix;

        var spread = 0f;
        if (_format.Channels > 1)
        {
            spread = _width * (channel - (_format.Channels - 1) / 2f) / (_format.Channels - 1);
        }

        return sample * (1 - _wet) + mixedOutput * _wet * (1 - spread);
    }

    private class CombFilter
    {
        private readonly float[] _buffer;
        private int _bufferIndex;
        private float _feedback;
        private float _damp1;
        private float _damp2;
        private float _lastOut;
        private float _delay;

        public CombFilter(float initialDelay)
        {
            _feedback = 0.5f;
            _damp1 = 0.5f;
            _damp2 = 1f - _damp1;
            _lastOut = 0f;
            _bufferIndex = 0;
            _buffer = new float[MaxCombDelaySamples + 4];
            _delay = Math.Clamp(initialDelay, 2f, MaxCombDelaySamples);
        }

        public float Feedback
        {
            get => _feedback;
            set => _feedback = value;
        }

        public float Damp
        {
            get => _damp1;
            set
            {
                _damp1 = value;
                _damp2 = 1f - value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Process(float input)
        {
            var output = Tap();
            _lastOut = (output * _damp2) + (_lastOut * _damp1);
            _buffer[_bufferIndex] = input + _lastOut * _feedback;
            _bufferIndex = (_bufferIndex + 1) % _buffer.Length;
            return output;
        }

        public void SetDelay(float delay)
        {
            _delay = Math.Clamp(delay, 2f, MaxCombDelaySamples);
        }

        private float Tap()
        {
            var length = _buffer.Length;
            var whole = (int)_delay;
            var f = _delay - whole;

            var i0 = _bufferIndex - whole + 1;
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

            return h0 * _buffer[i0] + h1 * _buffer[i1] + h2 * _buffer[i2] + h3 * _buffer[i3];
        }
    }

    private class AllPassFilter
    {
        private readonly float[] _buffer;
        private int _bufferIndex;
        private const float Feedback = 0.5f;

        public AllPassFilter(int delay)
        {
            delay = Math.Clamp(delay, 1, MaxCombDelaySamples / 2);
            _buffer = new float[delay];
            _bufferIndex = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Process(float input)
        {
            var buffered = _buffer[_bufferIndex];
            var output = -input + buffered;
            _buffer[_bufferIndex] = input + buffered * Feedback;
            _bufferIndex = (_bufferIndex + 1) % _buffer.Length;
            return output;
        }
    }
}