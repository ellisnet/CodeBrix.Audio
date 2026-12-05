using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Internal;
using CodeBrix.Audio.Wave;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>
/// Encodes a mono source into an Ambisonic sound field (AmbiX: ACN channel order, SN3D normalisation) from
/// a direction that may change while it plays: an <see cref="ISampleProvider"/> with (order + 1)² channels
/// at the source's rate.
/// </summary>
/// <remarks>
/// <para>
/// The <see cref="Direction"/> is in the LIBRARY's frame (+X right, +Y up, -Z forward); the channels are in
/// AmbiX's (see <see cref="AmbiX"/>). Moving sources glide: the coefficients are recomputed every
/// 32-frame sub-block and interpolated per sample, so a fast pan never clicks, and the source is read
/// exactly one sub-block at a time, so the output does not depend on how this provider is read.
/// </para>
/// <para>
/// A multichannel source is averaged to mono. The provider ends when its source ends.
/// <see cref="Direction"/> and <see cref="Gain"/> are safe to set from any thread while it plays.
/// </para>
/// </remarks>
public sealed class AmbisonicEncoder : ISampleProvider
{
    private const int SubBlock = 32;

    private readonly object gate = new object();
    private readonly SeqLockSlot<Vector3> directionSlot = new SeqLockSlot<Vector3>();
    private readonly ISampleProvider source;
    private readonly int sourceChannels;
    private readonly int channels;
    private readonly float[] sourceBlock;
    private readonly float[] block;
    private readonly float[] previous = new float[16];
    private readonly float[] next = new float[16];
    private Vector3 direction = -Vector3.UnitZ;
    private Vector3 renderDirection = -Vector3.UnitZ;
    private float gain = 1f;
    private float renderGain = 1f;
    private bool started;
    private bool ended;
    private int blockFrames;
    private int blockPosition;

    /// <summary>Creates an encoder.</summary>
    /// <param name="source">The source (averaged to mono if it has several channels).</param>
    /// <param name="order">The order, 1 to 3 (default 3: 16 channels).</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 to 3.</exception>
    public AmbisonicEncoder(ISampleProvider source, int order = 3)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        Order = order;
        channels = AmbiX.ChannelCount(order);
        sourceChannels = Math.Max(1, source.WaveFormat.Channels);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, channels);
        sourceBlock = new float[SubBlock * sourceChannels];
        block = new float[SubBlock * channels];
        directionSlot.Write(direction);
    }

    /// <summary>Gets the output format: 32-bit float, (order + 1)² channels, at the source's rate.</summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>Gets the order.</summary>
    public int Order { get; }

    /// <summary>
    /// Gets or sets the direction of the source, library frame (+X right, +Y up, -Z forward; normalised
    /// when used; default straight ahead). Changes glide in over the next sub-block.
    /// </summary>
    public Vector3 Direction
    {
        get { lock (gate) { return direction; } }
        set
        {
            lock (gate)
            {
                direction = value;
                directionSlot.Write(value);
            }
        }
    }

    /// <summary>Gets or sets the linear gain (zero or more; glides to a new value over a sub-block).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The gain is negative or not finite.</exception>
    public float Gain
    {
        get => System.Threading.Volatile.Read(ref gain);
        set
        {
            if (!(value >= 0f) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The gain must be zero or a positive, finite number.");
            }
            System.Threading.Volatile.Write(ref gain, value);
        }
    }

    /// <summary>Reads encoded frames (interleaved, (order + 1)² channels).</summary>
    /// <param name="buffer">The buffer to fill.</param>
    /// <returns>The number of samples written; fewer than asked (eventually zero) once the source has ended.</returns>
    public int Read(Span<float> buffer)
    {
        int frames = buffer.Length / channels;
        int done = 0;
        while (done < frames)
        {
            if (blockPosition == blockFrames)
            {
                if (ended || !RenderBlock())
                {
                    break;
                }
            }
            int count = Math.Min(blockFrames - blockPosition, frames - done);
            block.AsSpan(blockPosition * channels, count * channels).CopyTo(buffer.Slice(done * channels));
            blockPosition += count;
            done += count;
        }
        return done * channels;
    }

    private bool RenderBlock()
    {
        int read = 0;
        int want = SubBlock * sourceChannels;
        while (read < want)
        {
            int got = source.Read(sourceBlock.AsSpan(read, want - read));
            if (got <= 0)
            {
                break;
            }
            read += got;
        }
        int n = read / sourceChannels;
        if (n < SubBlock)
        {
            ended = true;
        }
        if (n == 0)
        {
            blockFrames = 0;
            blockPosition = 0;
            return false;
        }

        directionSlot.TryRead(ref renderDirection);
        AmbiX.EncodeUnchecked(renderDirection, Order, next);
        float g1 = Gain;
        if (!started)
        {
            Array.Copy(next, previous, channels);
            renderGain = g1;
            started = true;
        }
        float g0 = renderGain;
        float inverse = 1f / SubBlock;
        for (int i = 0; i < n; i++)
        {
            float x;
            if (sourceChannels == 1)
            {
                x = sourceBlock[i];
            }
            else
            {
                x = 0f;
                for (int c = 0; c < sourceChannels; c++)
                {
                    x += sourceBlock[i * sourceChannels + c];
                }
                x /= sourceChannels;
            }
            float t = (i + 1) * inverse;
            x *= g0 + (g1 - g0) * t;
            int o = i * channels;
            for (int c = 0; c < channels; c++)
            {
                block[o + c] = x * (previous[c] + (next[c] - previous[c]) * t);
            }
        }
        Array.Copy(next, previous, channels);
        renderGain = g1;
        blockFrames = n;
        blockPosition = 0;
        return true;
    }
}
