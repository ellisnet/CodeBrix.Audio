using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Ambisonics.Internal;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>
/// Plays an Ambisonic sound field - any 4-, 9- or 16-channel source the library can read (WAV, FLAC, Ogg
/// Vorbis, MP3, or Opus with the Opus add-on), treated as AmbiX (ACN order, SN3D) of order 1, 2 or 3 - rotated
/// by the listener's head and decoded for headphones (through the HRTF seam: the analytic head or a measured
/// HRTF) or for a loudspeaker layout. An ordinary <see cref="ISampleProvider"/>: stereo for headphones, the
/// layout's channels for speakers, at the source's rate.
/// </summary>
/// <remarks>
/// <para>
/// HEAD TRACKING. Set <see cref="ListenerOrientation"/> (head to world, LIBRARY frame: +X right, +Y up,
/// -Z forward - the same quaternion a <see cref="SpatialListener"/> takes) as often as the head moves. With
/// the default <see cref="AmbisonicFieldAnchor.World"/> anchor the field stays put in the world: it is
/// rotated by the inverse of the orientation, with a full spherical-harmonic rotation recomputed every
/// sub-block and glided per sample, so a turning head never clicks.
/// </para>
/// <para>
/// HEADPHONES. The field is decoded (a sampling decode, max-rE weighted by default) onto a virtual
/// loudspeaker layout that is a spherical design for its order - 8 speakers at the corners of a cube for
/// first order, the 12 vertices of an icosahedron for second, the 32 vertices of an icosahedron and its
/// dual dodecahedron (weighted 25:27) for third - so a source is localised exactly where it was encoded
/// and as sharply as the order allows; each virtual speaker is rendered through the head model. The decode
/// is energy-normalised so a field is about as loud as its sources rendered directly.
/// <see cref="Hrtf"/> can be changed while it plays (a brief fade down and up).
/// </para>
/// <para>
/// AAC. The library has no AAC decoder; a 360-degree video's AAC soundtrack has to be decoded by whatever
/// plays the video and handed in as PCM (any <see cref="ISampleProvider"/>).
/// </para>
/// <para>
/// Every property is safe to set from any thread while it plays; nothing on the audio path allocates.
/// </para>
/// </remarks>
public sealed class AmbisonicPlayback : ISampleProvider, IDisposable
{
    private readonly object gate = new object();
    private readonly SeqLockSlot<Quaternion> orientationSlot = new SeqLockSlot<Quaternion>();
    private readonly ISampleProvider source;
    private readonly bool ownsSource;
    private readonly int fieldChannels;
    private readonly int subBlock;
    private readonly AmbisonicFieldAnchor anchor;
    private readonly AmbisonicFieldRotator rotator;
    private readonly AmbisonicSpeakerDecoder speakerDecoder;
    private readonly AmbisonicBinauralDecoder binauralDecoder;
    private readonly float[] field;
    private readonly float[] rotated;
    private readonly float[] left;
    private readonly float[] right;
    private readonly float[] block;
    private readonly int outputChannels;
    private Quaternion orientation = Quaternion.Identity;
    private Quaternion renderOrientation = Quaternion.Identity;
    private HrtfModel hrtf;
    private float gain = 1f;
    private float renderGain = 1f;
    private bool gainStarted;
    private bool sourceEnded;
    private int tailFrames = -1;
    private int blockFrames;
    private int blockPosition;

    /// <summary>Creates a playback of a sound field.</summary>
    /// <param name="source">The field: 4, 9 or 16 channels, AmbiX (ACN, SN3D).</param>
    /// <param name="options">How to render it; null for headphones through the analytic head, max-rE, world-fixed.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException">The source does not have 4, 9 or 16 channels.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public AmbisonicPlayback(ISampleProvider source, AmbisonicPlaybackOptions options = null)
        : this(source, options, ownsSource: false)
    {
    }

    private AmbisonicPlayback(ISampleProvider source, AmbisonicPlaybackOptions options, bool ownsSource)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        this.ownsSource = ownsSource;
        options ??= new AmbisonicPlaybackOptions();
        int channels = source.WaveFormat.Channels;
        Order = AmbiX.OrderForChannelCount(channels);
        if (Order < 0)
        {
            throw new ArgumentException(
                $"An Ambisonic source has 4, 9 or 16 channels (orders 1 to 3, AmbiX); this one has {channels}.", nameof(source));
        }
        if (options.SubBlockFrames < 1 || options.SubBlockFrames > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.SubBlockFrames, "The sub-block must be 1 to 1024 frames.");
        }
        if (!Enum.IsDefined(options.Anchor))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Anchor, "Unknown anchor.");
        }

        fieldChannels = channels;
        subBlock = options.SubBlockFrames;
        anchor = options.Anchor;
        int rate = source.WaveFormat.SampleRate;
        rotator = new AmbisonicFieldRotator(Order);
        field = new float[subBlock * fieldChannels];
        rotated = new float[subBlock * fieldChannels];
        Speakers = options.Speakers;
        if (options.Speakers != null)
        {
            speakerDecoder = new AmbisonicSpeakerDecoder(Order, options.Speakers, options.Weighting);
            outputChannels = options.Speakers.ChannelCount;
        }
        else
        {
            hrtf = options.Hrtf ?? AnalyticHeadModel.Default;
            binauralDecoder = new AmbisonicBinauralDecoder(Order, options.Weighting, hrtf, rate, subBlock);
            outputChannels = 2;
            left = new float[subBlock];
            right = new float[subBlock];
        }
        block = new float[subBlock * outputChannels];
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, outputChannels);
        orientationSlot.Write(orientation);
    }

    /// <summary>
    /// Opens a sound-field FILE (WAV, FLAC, Ogg Vorbis, MP3 - or any format an add-on registered) with
    /// <see cref="AudioFileReader"/>; disposing the playback closes the file.
    /// </summary>
    /// <param name="path">The file: 4, 9 or 16 channels, AmbiX.</param>
    /// <param name="options">How to render it; null for the defaults.</param>
    /// <returns>The playback.</returns>
    /// <exception cref="ArgumentException">The file does not have 4, 9 or 16 channels.</exception>
    public static AmbisonicPlayback Open(string path, AmbisonicPlaybackOptions options = null)
    {
        var reader = new AudioFileReader(path);
        try
        {
            return new AmbisonicPlayback(reader, options, ownsSource: true);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    /// <summary>Gets the output format: 32-bit float; stereo for headphones or the layout's channels; the source's rate.</summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>Gets the field's order (1, 2 or 3, from its channel count).</summary>
    public int Order { get; }

    /// <summary>Gets the loudspeaker layout decoded to, or null for headphones.</summary>
    public SpeakerLayout Speakers { get; }

    /// <summary>Gets the field source.</summary>
    public ISampleProvider Source => source;

    /// <summary>
    /// Gets or sets the listener's head orientation (head to world, library frame; default identity: facing
    /// the field's front). Ignored with <see cref="AmbisonicFieldAnchor.Head"/>.
    /// </summary>
    public Quaternion ListenerOrientation
    {
        get { lock (gate) { return orientation; } }
        set
        {
            lock (gate)
            {
                orientation = value;
                orientationSlot.Write(value);
            }
        }
    }

    /// <summary>
    /// Gets or sets the head-related model for headphone output (null for speaker output). Setting it
    /// creates the new renderers on the calling thread; the output fades briefly down and back up.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    /// <exception cref="InvalidOperationException">The playback decodes to speakers.</exception>
    public HrtfModel Hrtf
    {
        get { lock (gate) { return hrtf; } }
        set
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            if (binauralDecoder == null)
            {
                throw new InvalidOperationException("This playback decodes to loudspeakers; it has no head-related model.");
            }
            lock (gate)
            {
                if (ReferenceEquals(value, hrtf))
                {
                    return;
                }
                binauralDecoder.Bank.QueueModel(value);
                hrtf = value;
            }
        }
    }

    /// <summary>Gets or sets the linear output gain (zero or more; glides to a new value).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The gain is negative or not finite.</exception>
    public float Gain
    {
        get => Volatile.Read(ref gain);
        set
        {
            if (!(value >= 0f) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The gain must be zero or a positive, finite number.");
            }
            Volatile.Write(ref gain, value);
        }
    }

    /// <summary>Reads decoded frames. Ends (returns fewer, then zero) after the source ends and the decoder's tail has played.</summary>
    /// <param name="buffer">The buffer to fill, interleaved.</param>
    /// <returns>The number of samples written.</returns>
    public int Read(Span<float> buffer)
    {
        int frames = buffer.Length / outputChannels;
        int done = 0;
        while (done < frames)
        {
            if (blockPosition == blockFrames)
            {
                if (!RenderBlock())
                {
                    break;
                }
            }
            int count = Math.Min(blockFrames - blockPosition, frames - done);
            block.AsSpan(blockPosition * outputChannels, count * outputChannels).CopyTo(buffer.Slice(done * outputChannels));
            blockPosition += count;
            done += count;
        }
        return done * outputChannels;
    }

    /// <summary>Disposes the source when the playback opened it (<see cref="Open"/>).</summary>
    public void Dispose()
    {
        if (ownsSource && source is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private bool RenderBlock()
    {
        int n = subBlock;
        int read = 0;
        if (!sourceEnded)
        {
            int want = n * fieldChannels;
            while (read < want)
            {
                int got = source.Read(field.AsSpan(read, want - read));
                if (got <= 0)
                {
                    break;
                }
                read += got;
            }
            if (read < want)
            {
                sourceEnded = true;
                read -= read % fieldChannels;
                field.AsSpan(read).Clear();
                tailFrames = (binauralDecoder != null ? binauralDecoder.Bank.LatencyFrames : 0) + n * 2;
            }
        }
        else
        {
            if (tailFrames <= 0)
            {
                blockFrames = 0;
                blockPosition = 0;
                return false;
            }
            field.AsSpan().Clear();
            tailFrames -= n;
        }

        orientationSlot.TryRead(ref renderOrientation);
        ReadOnlySpan<float> input = field;
        if (anchor == AmbisonicFieldAnchor.World)
        {
            float length = renderOrientation.Length();
            Quaternion q = length > 1e-6f && float.IsFinite(length) ? Quaternion.Multiply(renderOrientation, 1f / length) : Quaternion.Identity;
            rotator.Process(field, rotated, n, Quaternion.Conjugate(q));
            input = rotated;
        }

        float g1 = Gain;
        if (!gainStarted)
        {
            renderGain = g1;
            gainStarted = true;
        }
        float g0 = renderGain;
        renderGain = g1;

        if (binauralDecoder != null)
        {
            Array.Clear(left, 0, n);
            Array.Clear(right, 0, n);
            binauralDecoder.Decode(input, n, false, left, right);
            for (int i = 0; i < n; i++)
            {
                float g = g0 + (g1 - g0) * (i + 1) / n;
                block[2 * i] = left[i] * g;
                block[2 * i + 1] = right[i] * g;
            }
        }
        else
        {
            speakerDecoder.Decode(input, block, n);
            for (int i = 0; i < n; i++)
            {
                float g = g0 + (g1 - g0) * (i + 1) / n;
                for (int c = 0; c < outputChannels; c++)
                {
                    block[i * outputChannels + c] *= g;
                }
            }
        }

        blockFrames = n;
        blockPosition = 0;
        return true;
    }
}
