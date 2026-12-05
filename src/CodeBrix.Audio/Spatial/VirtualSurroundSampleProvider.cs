using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// Surround to headphones: renders a multichannel bed - quad, 5.1, 7.1, a height layout such as 7.1.4, or
/// any custom <see cref="SpeakerLayout"/> - as virtual loudspeakers at the layout's angles through the
/// HRTF seam (the analytic head, or a measured HRTF from a SOFA file), into binaural stereo. An ordinary
/// <see cref="ISampleProvider"/> (32-bit float stereo at the source's rate).
/// </summary>
/// <remarks>
/// <para>
/// Each non-LFE channel feeds one virtual speaker at its layout direction and
/// <see cref="VirtualSurroundOptions.SpeakerDistance"/>; the LFE channel(s) reach both ears unplaced at
/// <see cref="VirtualSurroundOptions.LfeGain"/>, delayed to stay lined up with the speakers.
/// </para>
/// <para>
/// HEAD TRACKING (optional). Set <see cref="ListenerOrientation"/> (head to world, library frame: +X right,
/// +Y up, -Z forward) from a head tracker, and the virtual speakers stay where they are in the room while
/// the head turns; leave it at identity and they stay fixed to the head, like ordinary headphone
/// listening. Updated once per sub-block, and the renderers glide, so it never clicks.
/// </para>
/// <para>
/// <see cref="Hrtf"/> may be changed while it plays (a brief fade down and back up). Every property is safe
/// to set from any thread; nothing on the audio path allocates. The provider ends after its source ends and
/// the renderers' tail has played.
/// </para>
/// </remarks>
public sealed class VirtualSurroundSampleProvider : ISampleProvider
{
    private readonly object gate = new object();
    private readonly SeqLockSlot<Quaternion> orientationSlot = new SeqLockSlot<Quaternion>();
    private readonly ISampleProvider source;
    private readonly int sourceChannels;
    private readonly int subBlock;
    private readonly int[] speakerChannels;
    private readonly int[] lfeChannels;
    private readonly float lfeGain;
    private readonly VirtualSpeakerBank bank;
    private readonly float[] input;
    private readonly float[] left;
    private readonly float[] right;
    private readonly float[] scratchLeft;
    private readonly float[] scratchRight;
    private readonly float[] block;
    private Quaternion orientation = Quaternion.Identity;
    private Quaternion renderOrientation = Quaternion.Identity;
    private HrtfModel hrtf;
    private bool sourceEnded;
    private int tailFrames;
    private int blockFrames;
    private int blockPosition;

    /// <summary>Creates the provider.</summary>
    /// <param name="source">The bed, its channels in the layout's order.</param>
    /// <param name="options">The settings; null for the defaults (standard layout by channel count, analytic head).</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException">No layout was given and the channel count has no standard one, or the layout's channel count differs from the source's.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is out of range.</exception>
    public VirtualSurroundSampleProvider(ISampleProvider source, VirtualSurroundOptions options = null)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        options ??= new VirtualSurroundOptions();
        sourceChannels = source.WaveFormat.Channels;
        Layout = options.Layout ?? SpeakerLayout.ForChannelCount(sourceChannels)
            ?? throw new ArgumentException($"There is no standard layout for {sourceChannels} channels; give one in the options.", nameof(source));
        if (Layout.ChannelCount != sourceChannels)
        {
            throw new ArgumentException($"The layout '{Layout.Name}' has {Layout.ChannelCount} channels but the source has {sourceChannels}.", nameof(options));
        }
        if (options.SubBlockFrames < 1 || options.SubBlockFrames > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.SubBlockFrames, "The sub-block must be 1 to 1024 frames.");
        }
        if (!(options.LfeGain >= 0f) || float.IsInfinity(options.LfeGain))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.LfeGain, "The LFE gain must be zero or a positive, finite number.");
        }
        if (!(options.SpeakerDistance > 0f) || float.IsInfinity(options.SpeakerDistance))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.SpeakerDistance, "The speaker distance must be positive and finite.");
        }

        subBlock = options.SubBlockFrames;
        lfeGain = options.LfeGain;
        hrtf = options.Hrtf ?? AnalyticHeadModel.Default;
        var speakers = new List<int>();
        var lfe = new List<int>();
        var directions = new List<Vector3>();
        for (int ch = 0; ch < Layout.ChannelCount; ch++)
        {
            if (Layout.Speakers[ch].IsLfe)
            {
                lfe.Add(ch);
            }
            else
            {
                speakers.Add(ch);
                directions.Add(Layout.Speakers[ch].Direction);
            }
        }
        speakerChannels = speakers.ToArray();
        lfeChannels = lfe.ToArray();
        int rate = source.WaveFormat.SampleRate;
        bank = new VirtualSpeakerBank(directions.ToArray(), options.SpeakerDistance, hrtf, rate, subBlock);
        input = new float[subBlock * sourceChannels];
        left = new float[subBlock];
        right = new float[subBlock];
        scratchLeft = new float[subBlock];
        scratchRight = new float[subBlock];
        block = new float[subBlock * 2];
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        orientationSlot.Write(orientation);
    }

    /// <summary>Gets the output format: 32-bit float stereo at the source's rate.</summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>Gets the bed's speaker layout.</summary>
    public SpeakerLayout Layout { get; }

    /// <summary>
    /// Gets or sets the listener's head orientation (head to world, library frame; default identity, which
    /// leaves the virtual speakers fixed to the head). Set it from a head tracker to keep them fixed in the room.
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
    /// Gets or sets the head-related model. Setting it creates the new renderers on the calling thread; the
    /// output fades briefly down and back up.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public HrtfModel Hrtf
    {
        get { lock (gate) { return hrtf; } }
        set
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            lock (gate)
            {
                if (ReferenceEquals(value, hrtf))
                {
                    return;
                }
                bank.QueueModel(value);
                hrtf = value;
            }
        }
    }

    /// <summary>Reads binaural stereo frames.</summary>
    /// <param name="buffer">The buffer to fill, interleaved stereo.</param>
    /// <returns>The number of samples written; fewer (eventually zero) once the source has ended and the tail played.</returns>
    public int Read(Span<float> buffer)
    {
        int frames = buffer.Length / 2;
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
            block.AsSpan(blockPosition * 2, count * 2).CopyTo(buffer.Slice(done * 2));
            blockPosition += count;
            done += count;
        }
        return done * 2;
    }

    private bool RenderBlock()
    {
        int n = subBlock;
        if (!sourceEnded)
        {
            int want = n * sourceChannels;
            int read = 0;
            while (read < want)
            {
                int got = source.Read(input.AsSpan(read, want - read));
                if (got <= 0)
                {
                    break;
                }
                read += got;
            }
            if (read < want)
            {
                sourceEnded = true;
                read -= read % sourceChannels;
                input.AsSpan(read).Clear();
                tailFrames = bank.LatencyFrames + n * 2;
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
            Array.Clear(input);
            tailFrames -= n;
        }

        float[][] feeds = bank.Feeds;
        for (int s = 0; s < speakerChannels.Length; s++)
        {
            float[] feed = feeds[s];
            int ch = speakerChannels[s];
            for (int i = 0; i < n; i++)
            {
                feed[i] = input[i * sourceChannels + ch];
            }
        }
        bool useLfe = lfeGain > 0f && lfeChannels.Length > 0;
        if (useLfe)
        {
            float[] direct = bank.Direct;
            for (int i = 0; i < n; i++)
            {
                float sum = 0f;
                foreach (int ch in lfeChannels)
                {
                    sum += input[i * sourceChannels + ch];
                }
                direct[i] = sum * lfeGain;
            }
        }

        orientationSlot.TryRead(ref renderOrientation);
        float length = renderOrientation.Length();
        Quaternion q = length > 1e-6f && float.IsFinite(length) ? Quaternion.Multiply(renderOrientation, 1f / length) : Quaternion.Identity;
        Array.Clear(left, 0, n);
        Array.Clear(right, 0, n);
        bank.Render(n, q, useLfe, left, right, scratchLeft, scratchRight);
        for (int i = 0; i < n; i++)
        {
            block[2 * i] = left[i];
            block[2 * i + 1] = right[i];
        }
        blockFrames = n;
        blockPosition = 0;
        return true;
    }
}
