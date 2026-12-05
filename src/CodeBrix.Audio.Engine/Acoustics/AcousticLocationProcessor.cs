using System.Threading;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A PLAIN LOCATION EFFECT on interleaved audio of any channel count: each channel's dry sound through
/// the location's direct-sound filter, plus the location's reverb of the channels' mean, decorrelated
/// across all of them. The engine behind CodeBrix.Audio's <c>AcousticLocationSampleProvider</c> and
/// <c>AlgorithmicReverbModifier.Location</c>.
/// </summary>
/// <remarks>
/// <para>
/// CHANGING LOCATION CROSSFADES: the new location's reverb is built on the calling (control) thread and
/// handed over whole; at the start of the next block its input fades in while the old one's input fades
/// out over <see cref="CrossfadeSeconds"/> - the old tail rings on and dies away naturally, as it would
/// walking out of one room into another - and the direct-sound filter glides. Up to three reverbs may
/// be sounding at once; a fourth change fades the oldest out over 20 ms.
/// </para>
/// <para>
/// A location's BARRIER (<see cref="AcousticLocation.Barrier"/>) filters every channel first, before the
/// send is taken - so the direct sound and the reverb's input are both muffled - and glides to the next
/// location's barrier over the same crossfade. With no barrier on either side nothing about the
/// processing changes.
/// </para>
/// <para>
/// The audio thread (<see cref="Process"/>) takes no lock and allocates nothing.
/// </para>
/// </remarks>
internal sealed class AcousticLocationProcessor
{
    private const int MaximumVoices = 3;
    private const int Chunk = 256;
    private const float FilterLowHz = 500f;
    private const float FilterHighHz = 4000f;

    private sealed class Voice
    {
        public required AcousticLocation Location;
        public Reverberator? Reverb;
        public float InputGain;
        public float InputTarget;
        public float OutputGain = 1f;
        public float OutputTarget = 1f;
        public long SilentFor;
        public long TailFrames;
    }

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _crossfadeFrames;
    private readonly int _evictFrames;
    private readonly Voice?[] _voices = new Voice?[MaximumVoices];
    private readonly float[] _send = new float[Chunk];
    private readonly float[] _scaledSend = new float[Chunk];
    private readonly float[][] _wet;
    private readonly ReverbOnePole[] _low;
    private readonly ReverbOnePole[] _high;
    private readonly AcousticBarrierFilter[] _barrier;

    private Voice? _pending;
    private AcousticLocation _location = AcousticLocation.None;
    private AcousticBands _dryFrom = AcousticBands.One;
    private AcousticBands _dryTarget = AcousticBands.One;
    private float _dryProgress = 1f;
    private float _dryGain = 1f;
    private float _wetGain = 1f;
    private float _renderDry = 1f;
    private float _renderWet = 1f;
    private bool _started;
    private long _silentInput;

    /// <summary>Creates the effect.</summary>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <param name="channels">The channel count (1 to 16).</param>
    /// <param name="crossfadeSeconds">How long a change of location crossfades.</param>
    public AcousticLocationProcessor(int sampleRate, int channels, double crossfadeSeconds = 0.5)
    {
        _sampleRate = sampleRate;
        _channels = Math.Clamp(channels, 1, ReverbFeedbackDelayNetwork.LineCount);
        CrossfadeSeconds = crossfadeSeconds;
        _crossfadeFrames = Math.Max(1, (int)Math.Round(crossfadeSeconds * sampleRate));
        _evictFrames = Math.Max(1, sampleRate / 50);
        _wet = new float[_channels][];
        _low = new ReverbOnePole[_channels];
        _high = new ReverbOnePole[_channels];
        _barrier = new AcousticBarrierFilter[_channels];
        for (var ch = 0; ch < _channels; ch++)
        {
            _barrier[ch] = new AcousticBarrierFilter(sampleRate);
            _wet[ch] = new float[Chunk];
            _low[ch].A = ReverbOnePole.Coefficient(FilterLowHz, sampleRate);
            _high[ch].A = ReverbOnePole.Coefficient(FilterHighHz, sampleRate);
        }
    }

    /// <summary>The rate, Hz.</summary>
    public int SampleRate => _sampleRate;

    /// <summary>The channel count.</summary>
    public int Channels => _channels;

    /// <summary>How long a change of location crossfades, seconds.</summary>
    public double CrossfadeSeconds { get; }

    /// <summary>The location last asked for (<see cref="AcousticLocation.None"/> for none).</summary>
    public AcousticLocation Location => Volatile.Read(ref _location);

    /// <summary>The gain on the dry (direct) sound; glides over a block when changed.</summary>
    public float DryGain
    {
        get => Volatile.Read(ref _dryGain);
        set => Volatile.Write(ref _dryGain, value);
    }

    /// <summary>The gain on the location's reverb; glides over a block when changed.</summary>
    public float WetGain
    {
        get => Volatile.Read(ref _wetGain);
        set => Volatile.Write(ref _wetGain, value);
    }

    /// <summary>The most reverbs that ever sound at once: the newest location's and those still fading.</summary>
    public const int MaximumSoundingReverbs = MaximumVoices;

    /// <summary>How many reverbs are sounding now (the newest location's and those still fading). Audio thread.</summary>
    public int SoundingReverbCount
    {
        get
        {
            var count = 0;
            foreach (var voice in _voices)
            {
                if (voice?.Reverb != null)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// Whether anything may still sound with silent input: a reverb whose tail has not yet died away.
    /// Audio thread.
    /// </summary>
    public bool IsRinging
    {
        get
        {
            foreach (var voice in _voices)
            {
                if (voice?.Reverb != null && _silentInput < voice.TailFrames)
                {
                    return true;
                }
            }

            return Volatile.Read(ref _pending) != null;
        }
    }

    /// <summary>
    /// Asks for a location (null or <see cref="AcousticLocation.None"/> for none). Builds its reverb on
    /// the calling thread - for a convolution location this is where the response is prepared - and
    /// hands it to the audio thread, which crossfades to it at its next block.
    /// </summary>
    /// <param name="location">The location.</param>
    public void SetLocation(AcousticLocation? location)
    {
        location ??= AcousticLocation.None;
        var voice = new Voice { Location = location };
        if (location.Kind != AcousticLocationKind.None)
        {
            voice.Reverb = new Reverberator(ReverbConfiguration.Location(location, _sampleRate, _channels, earlyReflections: true));
            voice.TailFrames = voice.Reverb.LocationStages!.TailSamples;
        }

        lock (_voices)
        {
            Volatile.Write(ref _location, location);
            Volatile.Write(ref _pending, voice);
        }
    }

    /// <summary>
    /// Processes interleaved audio in place, every whole frame of it. Channels beyond the
    /// effect's own pass through untouched; a buffer with fewer channels uses only those.
    /// </summary>
    /// <param name="buffer">The interleaved audio.</param>
    /// <param name="bufferChannels">How many channels the buffer has.</param>
    public void Process(Span<float> buffer, int bufferChannels)
    {
        var frames = buffer.Length / Math.Max(1, bufferChannels);
        var used = Math.Min(bufferChannels, _channels);
        var done = 0;
        while (done < frames)
        {
            var n = Math.Min(Chunk, frames - done);
            ProcessChunk(buffer.Slice(done * bufferChannels, n * bufferChannels), bufferChannels, used, n);
            done += n;
        }
    }

    private void ProcessChunk(Span<float> buffer, int bufferChannels, int used, int n)
    {
        TakePending();

        // Gains glide across the chunk.
        var dryTarget = Volatile.Read(ref _dryGain);
        var wetTarget = Volatile.Read(ref _wetGain);
        if (!_started)
        {
            _renderDry = dryTarget;
            _renderWet = wetTarget;
            _started = true;
        }

        var dry0 = _renderDry;
        var wet0 = _renderWet;

        // The barrier, if any: every channel, before the send is taken.
        for (var ch = 0; ch < used; ch++)
        {
            if (_barrier[ch].IsActive)
            {
                _barrier[ch].Process(buffer, ch, bufferChannels, n);
            }
        }

        // The send: the mean of the channels.
        var scale = 1f / used;
        for (var i = 0; i < n; i++)
        {
            var sum = 0f;
            for (var ch = 0; ch < used; ch++)
            {
                sum += buffer[i * bufferChannels + ch];
            }

            _send[i] = sum * scale;
        }

        var quiet = true;
        for (var i = 0; i < n && quiet; i++)
        {
            quiet = _send[i] == 0f;
        }

        _silentInput = quiet ? _silentInput + n : 0;

        for (var ch = 0; ch < _channels; ch++)
        {
            Array.Clear(_wet[ch], 0, n);
        }

        var anyWet = false;
        for (var v = 0; v < MaximumVoices; v++)
        {
            var voice = _voices[v];
            if (voice == null)
            {
                continue;
            }

            if (voice.Reverb == null)
            {
                _voices[v] = null; // a None request: nothing to render once it has been taken
                continue;
            }

            // The input ramp (crossfade in or out), then the reverb with its output ramp.
            var in0 = voice.InputGain;
            var in1 = Step(in0, voice.InputTarget, n, _crossfadeFrames);
            var out0 = voice.OutputGain;
            var out1 = Step(out0, voice.OutputTarget, n, _evictFrames);
            for (var i = 0; i < n; i++)
            {
                _scaledSend[i] = _send[i] * (in0 + (in1 - in0) * (i + 1) / n);
            }

            voice.Reverb.ProcessLocation(_scaledSend.AsSpan(0, n), _wet, 0, n, out0, out1);
            voice.InputGain = in1;
            voice.OutputGain = out1;
            anyWet = true;

            // Retire a voice once its input has been off for its whole tail, or once evicted.
            if (in1 == 0f && voice.InputTarget == 0f)
            {
                voice.SilentFor += n;
            }

            if ((voice.SilentFor >= voice.TailFrames && voice.InputTarget == 0f) || (out1 == 0f && voice.OutputTarget == 0f))
            {
                _voices[v] = null;
            }
        }

        // The direct-sound filter glides to its target over the crossfade.
        var p0 = _dryProgress;
        var p1 = Math.Min(1f, p0 + n / (float)_crossfadeFrames);
        var bands0 = Lerp(_dryFrom, _dryTarget, p0);
        var bands1 = Lerp(_dryFrom, _dryTarget, p1);
        _dryProgress = p1;

        var filtering = !(bands0 == AcousticBands.One && bands1 == AcousticBands.One);
        for (var i = 0; i < n; i++)
        {
            var t = (i + 1) / (float)n;
            var dry = dry0 + (dryTarget - dry0) * t;
            var wet = wet0 + (wetTarget - wet0) * t;
            var gl = bands0.Low + (bands1.Low - bands0.Low) * t;
            var gm = bands0.Mid + (bands1.Mid - bands0.Mid) * t;
            var gh = bands0.High + (bands1.High - bands0.High) * t;
            for (var ch = 0; ch < used; ch++)
            {
                var index = i * bufferChannels + ch;
                var x = buffer[index];
                if (filtering)
                {
                    var l = _low[ch].Process(x);
                    var lm = _high[ch].Process(x);
                    x = gl * l + gm * (lm - l) + gh * (x - lm);
                }

                buffer[index] = x * dry + (anyWet ? _wet[ch][i] * wet : 0f);
            }
        }

        if (!filtering)
        {
            // Keep the filters' history current so switching them on later does not click.
            for (var i = 0; i < n; i++)
            {
                for (var ch = 0; ch < used; ch++)
                {
                    var x = buffer[i * bufferChannels + ch];
                    _low[ch].State = x;
                    _high[ch].State = x;
                }
            }
        }

        _renderDry = dryTarget;
        _renderWet = wetTarget;
    }

    private void TakePending()
    {
        var next = Interlocked.Exchange(ref _pending, null);
        if (next == null)
        {
            return;
        }

        var first = !_started && AllEmpty();

        // Everything sounding now fades its input out.
        foreach (var voice in _voices)
        {
            if (voice != null)
            {
                voice.InputTarget = 0f;
            }
        }

        // A free slot, or the oldest (most faded) voice evicted.
        var slot = Array.IndexOf(_voices, null);
        if (slot < 0)
        {
            var oldest = 0;
            for (var v = 1; v < MaximumVoices; v++)
            {
                if (_voices[v]!.SilentFor > _voices[oldest]!.SilentFor)
                {
                    oldest = v;
                }
            }

            _voices[oldest]!.OutputTarget = 0f;
            _voices[oldest]!.InputTarget = 0f;
            // It keeps its slot until it has faded; the new voice waits for the slot to free (unless a
            // newer request has arrived meanwhile, which then wins).
            Interlocked.CompareExchange(ref _pending, next, null);
            return;
        }

        next.InputGain = first ? 1f : 0f; // the very first location applies from the first sample
        next.InputTarget = 1f;
        _voices[slot] = next.Reverb != null ? next : null;
        _dryFrom = first ? next.Location.DryBands : Lerp(_dryFrom, _dryTarget, _dryProgress);
        _dryTarget = next.Location.DryBands;
        _dryProgress = first ? 1f : 0f;
        foreach (var barrier in _barrier)
        {
            barrier.SetTarget(next.Location.Barrier, first ? 0 : _crossfadeFrames);
        }
    }

    private static AcousticBands Lerp(AcousticBands a, AcousticBands b, float t) => t >= 1f
        ? b
        : new AcousticBands(a.Low + (b.Low - a.Low) * t, a.Mid + (b.Mid - a.Mid) * t, a.High + (b.High - a.High) * t);

    private bool AllEmpty()
    {
        foreach (var voice in _voices)
        {
            if (voice != null)
            {
                return false;
            }
        }

        return true;
    }

    private static float Step(float value, float target, int n, int fadeFrames)
    {
        var delta = n / (float)fadeFrames;
        return Math.Abs(target - value) <= delta ? target : value + Math.Sign(target - value) * delta;
    }
}
