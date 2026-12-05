using System;
using System.Threading;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// A sample provider that mixes any number of <see cref="SampleBuffer"/> plays, started at any
/// time from a control thread, and recycles each play's voice when it ends.
/// </summary>
/// <remarks>
/// <para>
/// This is the type to feed to an output (a <see cref="WaveOutEvent"/>, a mixer, a file writer)
/// when an application fires short sounds - footsteps, impacts, calls - many at once and often the
/// same one several times over. <see cref="Play"/> starts a play and returns a
/// <see cref="SamplePlaybackHandle"/> for stopping or changing it; the play ends on its own when
/// its recording does.
/// </para>
/// <para>
/// It never ends: <see cref="Read"/> always fills the whole buffer, with silence when nothing is
/// playing. Each play's channels are fitted to the pool's: a mono play goes to every channel, a
/// multichannel play into a mono pool is averaged, and otherwise channel goes to channel.
/// </para>
/// <para>
/// THREADING AND REAL TIME. <see cref="Read"/> runs on the audio thread; it takes no lock and, once
/// enough voices exist, allocates nothing. <see cref="Play"/>, <see cref="StopAll"/> and the
/// handles' methods run on control threads; they serialise among themselves with a lock the audio
/// thread never takes. Voices are created on the control thread, up to <see cref="MaxVoices"/>,
/// and reused: a finished play's voice is handed to the next <see cref="Play"/>. When every voice
/// is busy and the limit is reached, a play is dropped (an invalid handle is returned and
/// <see cref="DroppedPlayCount"/> counts it) rather than cutting another off.
/// </para>
/// <code>
/// var pool = new SamplePlaybackPool(48000, 2);
/// var output = new WaveOutEvent();
/// output.Init(pool);
/// output.Play();
/// pool.Play(footstep, new SamplePlaybackOptions { Variation = variation });
/// </code>
/// </remarks>
public sealed class SamplePlaybackPool : ISampleProvider
{
    private const int Free = 0;
    private const int Playing = 1;
    private const int InitialVoices = 16;

    private readonly object gate = new object();
    private readonly WaveFormat waveFormat;
    private readonly int sampleRate;
    private readonly int channels;
    private SamplePlayback[] voices;
    private long droppedPlays;
    private long framesRendered;

    /// <summary>Creates a pool whose output has the given format.</summary>
    /// <param name="sampleRate">The output sample rate, in Hz.</param>
    /// <param name="channels">The output channel count (default stereo).</param>
    /// <param name="maxVoices">The most plays that can sound at once (default 256).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is not positive.</exception>
    public SamplePlaybackPool(int sampleRate, int channels = 2, int maxVoices = 256)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        }
        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
        }
        if (maxVoices <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxVoices), maxVoices, "The voice limit must be positive.");
        }

        this.sampleRate = sampleRate;
        this.channels = channels;
        MaxVoices = maxVoices;
        waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
        voices = CreateVoices(Array.Empty<SamplePlayback>(), Math.Min(InitialVoices, maxVoices));
    }

    /// <summary>Gets the output format: 32-bit float at the pool's sample rate and channel count.</summary>
    public WaveFormat WaveFormat => waveFormat;

    /// <summary>Gets the most plays that can sound at once.</summary>
    public int MaxVoices { get; }

    /// <summary>Gets how many voices exist so far (they are created as needed, up to <see cref="MaxVoices"/>).</summary>
    public int Capacity => Volatile.Read(ref voices).Length;

    /// <summary>Gets how many plays are sounding (or waiting out a delay) right now.</summary>
    public int ActiveCount
    {
        get
        {
            int count = 0;
            foreach (var voice in Volatile.Read(ref voices))
            {
                if (Volatile.Read(ref voice.PoolState) == Playing)
                {
                    count++;
                }
            }
            return count;
        }
    }

    /// <summary>Gets how many plays were dropped because every voice was busy at the limit.</summary>
    public long DroppedPlayCount => Interlocked.Read(ref droppedPlays);

    /// <summary>
    /// Gets how many output frames the pool has rendered so far - its own clock, in samples. A
    /// scheduler can read it to place plays ahead of time with <see cref="SamplePlaybackOptions.DelaySeconds"/>.
    /// </summary>
    public long FramesRendered => Interlocked.Read(ref framesRendered);

    /// <summary>
    /// Starts a play of a recording. Safe from any control thread.
    /// </summary>
    /// <param name="buffer">The recording. It is shared, not copied.</param>
    /// <param name="options">How it plays; null for the defaults. Read now and not kept.</param>
    /// <returns>
    /// A handle for the play, or an invalid handle (<see cref="SamplePlaybackHandle.IsValid"/> false)
    /// when every voice is busy at <see cref="MaxVoices"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="buffer"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    /// <exception cref="ArgumentException">The loop points are inconsistent.</exception>
    /// <exception cref="InvalidOperationException">The options' variation has an inverted range.</exception>
    public SamplePlaybackHandle Play(SampleBuffer buffer, SamplePlaybackOptions options = null)
    {
        if (buffer == null)
        {
            throw new ArgumentNullException(nameof(buffer));
        }

        lock (gate)
        {
            var voice = FindFreeVoice();
            if (voice == null)
            {
                Interlocked.Increment(ref droppedPlays);
                return default;
            }

            voice.Start(buffer, sampleRate, options);
            long generation = ++voice.Generation;
            Volatile.Write(ref voice.PoolState, Playing);
            return new SamplePlaybackHandle(this, voice, generation);
        }
    }

    /// <summary>Stops every play with a fade-out. Safe from any control thread.</summary>
    /// <param name="fadeSeconds">How long each fade takes, in seconds of output; 0 ends them at the next block.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fadeSeconds"/> is negative or not finite.</exception>
    public void StopAll(double fadeSeconds = SamplePlayback.DefaultStopFadeSeconds)
    {
        CheckFade(fadeSeconds);
        lock (gate)
        {
            foreach (var voice in voices)
            {
                if (Volatile.Read(ref voice.PoolState) == Playing)
                {
                    voice.RequestStop(fadeSeconds);
                }
            }
        }
    }

    /// <summary>
    /// Mixes the next block of every active play into the buffer. Always fills the whole buffer.
    /// </summary>
    /// <param name="buffer">The buffer to fill, interleaved by channel.</param>
    /// <returns>The buffer's length: the pool never ends.</returns>
    public int Read(Span<float> buffer)
    {
        buffer.Clear();
        int frameCount = buffer.Length / channels;
        var span = buffer.Slice(0, frameCount * channels);

        foreach (var voice in Volatile.Read(ref voices))
        {
            if (Volatile.Read(ref voice.PoolState) != Playing)
            {
                continue;
            }

            voice.RenderAdd(span, channels);
            if (voice.IsFinished)
            {
                Volatile.Write(ref voice.PoolState, Free);
            }
        }

        Interlocked.Add(ref framesRendered, frameCount);
        return buffer.Length;
    }

    internal bool IsPlaying(SamplePlayback voice, long generation)
    {
        lock (gate)
        {
            return voice.Generation == generation && Volatile.Read(ref voice.PoolState) == Playing && !voice.IsFinished;
        }
    }

    internal bool Stop(SamplePlayback voice, long generation, double fadeSeconds)
    {
        CheckFade(fadeSeconds);
        lock (gate)
        {
            if (!IsCurrent(voice, generation))
            {
                return false;
            }

            voice.RequestStop(fadeSeconds);
            return true;
        }
    }

    internal bool SetRate(SamplePlayback voice, long generation, double rate)
    {
        if (!(rate > 0.0) || double.IsInfinity(rate))
        {
            throw new ArgumentOutOfRangeException(nameof(rate), rate, "The playback rate must be a positive, finite number.");
        }

        lock (gate)
        {
            if (!IsCurrent(voice, generation))
            {
                return false;
            }

            voice.Rate = rate;
            return true;
        }
    }

    internal bool SetGain(SamplePlayback voice, long generation, float gain)
    {
        if (!(gain >= 0f) || float.IsInfinity(gain))
        {
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "The gain must be zero or a positive, finite number.");
        }

        lock (gate)
        {
            if (!IsCurrent(voice, generation))
            {
                return false;
            }

            voice.Gain = gain;
            return true;
        }
    }

    // Under the gate: the voice still belongs to the play the handle was given for. (The audio
    // thread may free it a moment later; anything written to a free voice is overwritten by the
    // next Play, which needs this same gate.)
    private static bool IsCurrent(SamplePlayback voice, long generation) =>
        voice.Generation == generation && Volatile.Read(ref voice.PoolState) == Playing;

    // Under the gate.
    private SamplePlayback FindFreeVoice()
    {
        var current = voices;
        foreach (var voice in current)
        {
            if (Volatile.Read(ref voice.PoolState) == Free)
            {
                return voice;
            }
        }

        if (current.Length >= MaxVoices)
        {
            return null;
        }

        var grown = CreateVoices(current, Math.Min(MaxVoices, Math.Max(current.Length * 2, 1)));
        Volatile.Write(ref voices, grown);
        return grown[current.Length];
    }

    private static SamplePlayback[] CreateVoices(SamplePlayback[] existing, int count)
    {
        var created = new SamplePlayback[count];
        Array.Copy(existing, created, existing.Length);
        for (int i = existing.Length; i < count; i++)
        {
            created[i] = new SamplePlayback();
        }
        return created;
    }

    private static void CheckFade(double fadeSeconds)
    {
        if (!(fadeSeconds >= 0.0) || double.IsInfinity(fadeSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds), fadeSeconds, "A fade must be zero or a positive, finite number of seconds.");
        }
    }
}
