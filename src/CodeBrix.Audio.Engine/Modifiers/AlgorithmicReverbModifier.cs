using CodeBrix.Audio.Engine.Abstracts;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Interfaces;
using CodeBrix.Audio.Engine.Midi.Enums;
using CodeBrix.Audio.Engine.Midi.Structs;
using CodeBrix.Audio.Engine.Structs;

namespace CodeBrix.Audio.Engine.Modifiers;  //was previously: SoundFlow.Modifiers

/// <summary>
/// Free-verb algorithmic reverb modifier.
/// </summary>
/// <remarks>
/// A front over the family's ONE reverb implementation (shared with CodeBrix.Audio's
/// <c>Synth.Reverb</c>), in its per-channel arrangement: every channel of the format has its own
/// comb/all-pass bank, pre-delay and slow modulation. The sound is bit for bit what this modifier has
/// always produced.
/// <para>
/// SET <see cref="ScaleToSampleRate"/> TO TRUE IN NEW CODE. Left at its default (false, for
/// compatibility with existing code and saved projects), the delay lines are the published Freeverb
/// sample counts at EVERY rate, so the room is a different size at each rate - half the size, and a
/// shorter tail, at 88.2 kHz than at 44.1 kHz.
/// </para>
/// <para>
/// TWO DELIBERATE SOUND CHANGES from earlier versions of this modifier: the modulation no longer
/// reallocates and empties a comb whenever it moves (the tail used to die about half a second in,
/// whatever the room size; it now rings for as long as <see cref="RoomSize"/> says, and nothing
/// allocates while it plays), and a <see cref="PreDelay"/> of exactly 100 ms now delays by 100 ms
/// instead of by nothing.
/// </para>
/// <para>
/// ACOUSTIC LOCATIONS: set <see cref="Location"/> to put the sound in a place (a cathedral, a tiled
/// bathroom, a canyon...) instead - the family's location reverb replaces the Freeverb tank, and
/// <see cref="Wet"/> becomes the dry/reverb balance. Left null (the default) nothing changes.
/// </para>
/// </remarks>
public sealed class AlgorithmicReverbModifier : SoundModifier
{
    private const int LocationChunkFrames = 1024;
    private const int LocationSwitchFrames = 2400;

    private readonly Reverberator _reverb;
    private readonly AudioFormat _format;
    private AcousticLocationProcessor? _locationProcessor;
    private AcousticLocation? _location;
    private bool _locationOn;
    private float _locationMix;
    private bool _processedAny;
    private float[] _locationScratch = [];
    private float[] _frameIn = [];
    private float[] _frameOut = [];

    private float _wet = 0.5f; // Wet/dry mix (0-1)
    private float _roomSize = 0.5f; // Room size (0-1)
    private float _damp = 0.5f; // Damping (0-1)
    private float _width = 1f; // Stereo width (0-1) - Now used for multichannel spread
    private float _preDelay; // Pre-delay time (in milliseconds)
    private float _mix = 0.5f; // Early reflection / reverb tail mix (0-1)
    private bool _scaleToSampleRate; // Delay lengths kept in seconds at every rate (opt-in)

    /// <inheritdoc />
    public override string Name { get; set; } = "Free-verb Algorithmic Reverb";

    /// <summary>
    /// Initializes a new instance of the <see cref="AlgorithmicReverbModifier" /> class.
    /// </summary>
    public AlgorithmicReverbModifier(AudioFormat format)
    {
        _format = format;
        _reverb = new Reverberator(ReverbConfiguration.PerChannel(format.SampleRate, format.Channels, false));
        _reverb.SetDecay(_roomSize, _damp);
        _reverb.Wet = _wet;
        _reverb.Width = _width;
        _reverb.Mix = _mix;
    }

    /// <summary>
    /// Gets or sets the wet mix amount. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Wet", 0.0, 1.0)]
    public float Wet
    {
        get => _wet;
        set
        {
            _wet = Math.Clamp(value, 0f, 1f);
            _reverb.Wet = _wet;
            UpdateLocationBalance();
        }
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
            _reverb.SetDecay(_roomSize, _damp);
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
            _reverb.SetDecay(_roomSize, _damp);
        }
    }

    /// <summary>
    /// Gets or sets the stereo width. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Width", 0.0, 1.0)]
    public float Width
    {
        get => _width;
        set
        {
            _width = Math.Clamp(value, 0f, 1f);
            _reverb.Width = _width;
        }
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
            _reverb.SetPreDelay(_preDelay);
        }
    }

    /// <summary>
    /// Gets or sets the wet/dry mix ratio. Clamped between 0 and 1.
    /// </summary>
    [ControllableParameter("Mix", 0.0, 1.0)]
    public float Mix
    {
        get => _mix;
        set
        {
            _mix = Math.Clamp(value, 0f, 1f);
            _reverb.Mix = _mix;
        }
    }

    /// <summary>
    /// Gets or sets whether the reverb keeps the same size in SECONDS at every sample rate. Default
    /// <see langword="false"/>, which is this modifier's original behaviour, kept bit for bit so existing
    /// code and saved projects sound exactly as they did. ENABLE IT IN ALL NEW CODE.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The comb and all-pass lengths are Freeverb's published tunings, which are sample counts at
    /// 44.1 kHz. With this off they are used as sample counts at whatever rate the format has, so the
    /// room shrinks as the rate rises: at 96 kHz every delay is 0.46 of its 44.1 kHz length in seconds and
    /// the tail decays about twice as fast. With it on they are scaled from 44.1 kHz to the format's rate,
    /// so the delays - and with them the modulation's sweep, which is a fraction of each delay - are the
    /// same in seconds at every rate, and the decay time with them. The pre-delay is in milliseconds
    /// either way. At 44.1 kHz on and off are identical.
    /// </para>
    /// <para>
    /// Changing it rebuilds the delay lines, so whatever tail was ringing is dropped; set it before
    /// playback. It is saved in a composition project; a project saved before it existed loads with it
    /// off.
    /// </para>
    /// </remarks>
    public bool ScaleToSampleRate
    {
        get => _scaleToSampleRate;
        set
        {
            _scaleToSampleRate = value;
            _reverb.SetTuningScale(value ? ReverbTuningScale.ScaledExact : ReverbTuningScale.Unscaled);
        }
    }

    /// <summary>
    /// Gets or sets an ACOUSTIC LOCATION to put the sound in, in place of this modifier's Freeverb tank;
    /// null (the default, and what <see cref="AcousticLocation.None"/> also means) keeps the Freeverb
    /// reverb exactly as it always was.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a location set, the sound goes through the location's early reflections, tail, echoes and
    /// resonances (or its impulse response), decorrelated across every channel of the format, and
    /// <see cref="RoomSize"/>, <see cref="Damp"/>, <see cref="Width"/>, <see cref="PreDelay"/>,
    /// <see cref="Mix"/> and <see cref="ScaleToSampleRate"/> are not used. <see cref="Wet"/> becomes the
    /// balance: at 0.5 (the default) the dry sound and the location's reverb are both at full level, as
    /// the location describes them; towards 0 the reverb fades out, towards 1 the dry sound does.
    /// </para>
    /// <para>
    /// Setting it builds the location's reverb on the calling thread. Changing from one location to
    /// another crossfades (the old tail rings on); switching between the Freeverb tank and a location
    /// crossfades over 50 ms. It is saved in a composition project: a registered location (every
    /// built-in, and any the application registered) by its name, any other by its values (see
    /// <see cref="AcousticLocationRegistry"/>); a project saved without it loads with none.
    /// </para>
    /// </remarks>
    public AcousticLocation? Location
    {
        get => Volatile.Read(ref _location);
        set
        {
            var location = value == null || value.Kind == AcousticLocationKind.None ? null : value;
            lock (_reverb)
            {
                if (location != null)
                {
                    if (_locationProcessor == null)
                    {
                        var channels = Math.Clamp(_format.Channels, 1, 16);
                        _locationScratch = new float[LocationChunkFrames * Math.Max(1, _format.Channels)];
                        _frameIn = new float[channels];
                        _frameOut = new float[channels];
                        var processor = new AcousticLocationProcessor(_format.SampleRate, channels);
                        processor.SetLocation(location);
                        _locationProcessor = processor;
                        UpdateLocationBalance();
                    }
                    else
                    {
                        _locationProcessor.SetLocation(location);
                    }
                }

                Volatile.Write(ref _location, location);
                Volatile.Write(ref _locationOn, location != null);
            }
        }
    }

    // The shared implementation behind this front, for the tests.
    internal Reverberator Core => _reverb;

    // The location effect, once a location has been set (tests).
    internal AcousticLocationProcessor? LocationProcessor => _locationProcessor;

    private void UpdateLocationBalance()
    {
        var processor = _locationProcessor;
        if (processor != null)
        {
            processor.DryGain = Math.Min(1f, 2f * (1f - _wet));
            processor.WetGain = Math.Min(1f, 2f * _wet);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// With no <see cref="Location"/> this is exactly the base behaviour (each sample through
    /// <see cref="ProcessSample"/>). With one, whole frames go through the location effect.
    /// </remarks>
    public override void Process(Span<float> buffer, int channels)
    {
        if (!Enabled)
        {
            return;
        }

        var on = Volatile.Read(ref _locationOn);
        var processor = _locationProcessor;
        if (!_processedAny)
        {
            // Whatever was chosen before the first sound applies from the first sample.
            _processedAny = true;
            _locationMix = on ? 1f : 0f;
        }

        if (processor == null || (!on && _locationMix == 0f))
        {
            base.Process(buffer, channels);
            return;
        }

        channels = Math.Max(1, channels);
        var chunk = LocationChunkFrames * channels;
        for (var offset = 0; offset < buffer.Length; offset += chunk)
        {
            var part = buffer.Slice(offset, Math.Min(chunk, buffer.Length - offset));
            var target = on ? 1f : 0f;
            if (_locationMix == target)
            {
                if (on)
                {
                    processor.Process(part, channels);
                }
                else
                {
                    base.Process(part, channels);
                }

                continue;
            }

            // Switching between the Freeverb tank and the location: both run, crossfaded.
            var frames = part.Length / channels;
            var scratch = _locationScratch.AsSpan(0, part.Length);
            part.CopyTo(scratch);
            base.Process(part, channels);
            processor.Process(scratch, channels);
            var start = _locationMix;
            var end = Math.Abs(target - start) <= frames / (float)LocationSwitchFrames
                ? target
                : start + Math.Sign(target - start) * frames / (float)LocationSwitchFrames;
            for (var i = 0; i < part.Length; i++)
            {
                var m = start + (end - start) * (i / channels + 1) / frames;
                part[i] = part[i] * (1f - m) + scratch[i] * m;
            }

            _locationMix = end;
        }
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

    /// <inheritdoc />
    /// <remarks>
    /// With a <see cref="Location"/> set, a frame is processed once its last channel has arrived, so this
    /// sample-at-a-time path returns each channel's output one frame late (<see cref="Process"/>, which
    /// the engine calls, does not).
    /// </remarks>
    public override float ProcessSample(float sample, int channel)
    {
        var processor = _locationProcessor;
        if (processor == null || !Volatile.Read(ref _locationOn) || channel < 0 || channel >= _frameIn.Length)
        {
            return _reverb.ProcessInsert(sample, channel);
        }

        var output = _frameOut[channel];
        _frameIn[channel] = sample;
        if (channel == _frameIn.Length - 1)
        {
            _frameIn.CopyTo(_frameOut, 0);
            processor.Process(_frameOut, _frameOut.Length);
        }

        return output;
    }
}
