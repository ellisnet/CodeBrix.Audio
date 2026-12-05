using System;
using System.Threading;
using CodeBrix.Audio.Dsp.Internal;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// One play of a <see cref="SampleBuffer"/> at its own rate and gain: a sample provider that reads
/// the shared recording, without copying it, and ends when the recording does (or, when looping,
/// when it is stopped).
/// </summary>
/// <remarks>
/// <para>
/// The rate is a ratio of the recording's own speed (<see cref="PitchRatio"/> converts from
/// semitones and cents). When the output sample rate differs from the recording's, the play folds
/// the difference into its rate, so the recording sounds at its recorded pitch at a rate of 1 with
/// no separate conversion pass. A play whose effective rate is exactly 1 (same sample rates, no
/// transposition, a whole-sample start) copies the recording sample for sample; any other rate
/// reads it with <see cref="SampleInterpolation.CatmullRom"/> or, if chosen,
/// <see cref="SampleInterpolation.WindowedSinc"/> interpolation.
/// </para>
/// <para>
/// Output is 32-bit float at the output sample rate given to the constructor, with the recording's
/// channel count - or one channel when <see cref="SamplePlaybackOptions.Channel"/> picks one.
/// <see cref="ISampleProvider.Read"/> returns fewer samples than asked for once, at the end, and
/// then 0.
/// </para>
/// <para>
/// THREADING. Read runs on the audio thread; <see cref="Rate"/>, <see cref="Gain"/> and
/// <see cref="Stop"/> may be called from any other thread while it plays. Changes are picked up at
/// the start of the next block: a rate change takes effect there, a gain change glides over a few
/// milliseconds, and a stop fades out over the time asked for, so none of them clicks. Reading
/// allocates nothing and takes no lock.
/// </para>
/// <para>
/// To play many sounds at once, and the same sound many times at once, use
/// <see cref="SamplePlaybackPool"/>, which mixes plays like this one and recycles them when they
/// finish.
/// </para>
/// </remarks>
public sealed class SamplePlayback : ISampleProvider
{
    /// <summary>The fade, in seconds, that <see cref="Stop"/> uses when none is given: short, and enough to avoid a click.</summary>
    public const double DefaultStopFadeSeconds = 0.01;

    // Gain changes from the control thread glide over this long, so a new gain does not click.
    private const double GainGlideSeconds = 0.005;

    // How a play's channels reach an output with a different channel count.
    private const int MapDirect = 0;
    private const int MapMonoToAll = 1;
    private const int MapDownmix = 2;
    private const int MapTruncate = 3;

    private static readonly SamplePlaybackOptions DefaultOptions = new SamplePlaybackOptions();

    private readonly WaveFormat waveFormat;

    // --- Set when a play starts (control thread), read by the audio thread. ---
    private SampleBuffer buffer;
    private float[] data;
    private int frames;
    private int sourceChannels;
    private int channelOffset;
    private int voiceChannels;
    private int outputSampleRate;
    private double sourceToOutput;
    private bool loop;
    private int loopStart;
    private int loopEnd;
    private SampleInterpolation interpolation;
    private double startOffsetSeconds;
    private int gainGlideFrames;

    // --- Audio-thread state. ---
    private double position;
    private bool wrapped;
    private long delayRemaining;
    private int fadeInFrames;
    private int fadeInDone;
    private float currentGain;
    private float glideTargetGain;
    private float gainStep;
    private int glideRemaining;
    private bool stopping;
    private int stopFrames;
    private int stopDone;
    private float stopStartLevel;
    private bool finished;

    // --- Handed from control threads to the audio thread. ---
    private double requestedRate;
    private float requestedGain;
    private int pendingStopFrames = -1;
    private volatile bool finishedFlag;

    // Pool bookkeeping: 0 free, 1 playing. Written by the pool's control side (free -> playing,
    // under its lock) and by the audio thread (playing -> free, when the play ends).
    internal int PoolState;
    internal long Generation;

    /// <summary>
    /// Starts a play of a recording, for an output running at a given sample rate.
    /// </summary>
    /// <param name="buffer">The recording. It is shared, not copied.</param>
    /// <param name="outputSampleRate">The sample rate this play's output is wanted at, in Hz.</param>
    /// <param name="options">How it plays; null for the defaults (once, as recorded, all channels).</param>
    /// <exception cref="ArgumentNullException"><paramref name="buffer"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="outputSampleRate"/> is not positive, or an option is out of range.
    /// </exception>
    /// <exception cref="ArgumentException">The loop points are inconsistent.</exception>
    /// <exception cref="InvalidOperationException">The options' variation has an inverted range.</exception>
    public SamplePlayback(SampleBuffer buffer, int outputSampleRate, SamplePlaybackOptions options = null)
    {
        Start(buffer, outputSampleRate, options);
        waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(outputSampleRate, voiceChannels);
    }

    // For the pool: a voice that is configured each time it is reused.
    internal SamplePlayback()
    {
        finished = true;
        finishedFlag = true;
    }

    /// <summary>Gets the output format: 32-bit float at the output rate, with this play's channel count.</summary>
    public WaveFormat WaveFormat => waveFormat;

    /// <summary>Gets the recording this play reads.</summary>
    public SampleBuffer Buffer => buffer;

    /// <summary>Gets how the recording is read between samples.</summary>
    public SampleInterpolation Interpolation => interpolation;

    /// <summary>Gets whether this play loops until stopped.</summary>
    public bool IsLooping => loop;

    /// <summary>Gets where in the recording the play started, in seconds, including any drawn variation.</summary>
    public double StartOffsetSeconds => startOffsetSeconds;

    /// <summary>
    /// Gets or sets the playback rate as a ratio of the recording's own speed, including any drawn
    /// variation, and not counting the sample-rate compensation (1 = recorded pitch). Setting it
    /// takes effect at the start of the next block.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a positive, finite number.</exception>
    public double Rate
    {
        get => Interlocked.CompareExchange(ref requestedRate, 0.0, 0.0);
        set
        {
            CheckRate(value, nameof(value));
            Interlocked.Exchange(ref requestedRate, value);
        }
    }

    /// <summary>
    /// Gets or sets the linear gain, including any drawn variation. A new value glides in over a few
    /// milliseconds from the start of the next block.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or not finite.</exception>
    public float Gain
    {
        get => Volatile.Read(ref requestedGain);
        set
        {
            CheckGain(value, nameof(value));
            Volatile.Write(ref requestedGain, value);
        }
    }

    /// <summary>Gets whether the play has ended: reached the end of the recording, or finished stopping.</summary>
    public bool IsFinished => finishedFlag;

    /// <summary>
    /// Stops the play with a fade-out. Safe from any thread; takes effect at the start of the next
    /// block. Stopping a play that is already fading out shortens the fade if the new one is
    /// shorter, continuing from the level it has reached.
    /// </summary>
    /// <param name="fadeSeconds">
    /// How long the fade-out takes, in seconds of output. 0 ends the play at the next block
    /// boundary without a fade, which may click.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fadeSeconds"/> is negative or not finite.</exception>
    public void Stop(double fadeSeconds = DefaultStopFadeSeconds)
    {
        if (!(fadeSeconds >= 0.0) || double.IsInfinity(fadeSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(fadeSeconds), fadeSeconds, "A fade must be zero or a positive, finite number of seconds.");
        }

        RequestStop(fadeSeconds);
    }

    /// <summary>
    /// Fills a buffer with the next samples of this play.
    /// </summary>
    /// <param name="buffer">The buffer to fill, interleaved when there is more than one channel.</param>
    /// <returns>
    /// The number of samples written: the whole buffer (rounded down to whole frames) while the play
    /// lasts, fewer in the block where it ends, and 0 after that.
    /// </returns>
    public int Read(Span<float> buffer)
    {
        int frameCount = buffer.Length / voiceChannels;
        var span = buffer.Slice(0, frameCount * voiceChannels);
        span.Clear();
        int rendered = RenderAdd(span, voiceChannels);
        return rendered * voiceChannels;
    }

    // Configures this voice for a new play. Control thread only, while the audio thread is not
    // rendering it (a fresh voice, or a pool voice that is free).
    internal void Start(SampleBuffer sampleBuffer, int sampleRate, SamplePlaybackOptions options)
    {
        if (sampleBuffer == null)
        {
            throw new ArgumentNullException(nameof(sampleBuffer));
        }
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The output sample rate must be positive.");
        }

        options ??= DefaultOptions;

        double rate = options.Rate;
        double gain = options.Gain;
        double startSeconds = options.StartOffsetSeconds;
        CheckRate(rate, nameof(options.Rate));
        CheckGain(options.Gain, nameof(options.Gain));
        CheckNonNegative(startSeconds, nameof(options.StartOffsetSeconds));
        CheckNonNegative(options.DelaySeconds, nameof(options.DelaySeconds));
        CheckNonNegative(options.FadeInSeconds, nameof(options.FadeInSeconds));

        int sourceFrames = sampleBuffer.FrameCount;
        int channels = sampleBuffer.Channels;
        int chosen = 0;
        if (options.Channel.HasValue)
        {
            chosen = options.Channel.Value;
            if (chosen < 0 || chosen >= channels)
            {
                throw new ArgumentOutOfRangeException(nameof(options.Channel), chosen,
                    $"The recording has {channels} channel(s); choose 0 to {channels - 1}, or null for all.");
            }
        }

        int firstLoopFrame = 0;
        int endLoopFrame = sourceFrames;
        if (options.Loop)
        {
            firstLoopFrame = options.LoopStartFrame;
            endLoopFrame = options.LoopEndFrame ?? sourceFrames;
            if (firstLoopFrame < 0 || endLoopFrame > sourceFrames || firstLoopFrame >= endLoopFrame)
            {
                throw new ArgumentException(
                    $"The loop must satisfy 0 <= {nameof(options.LoopStartFrame)} ({firstLoopFrame}) < " +
                    $"{nameof(options.LoopEndFrame)} ({endLoopFrame}) <= the recording's {sourceFrames} frames.",
                    nameof(options));
            }
        }

        if (options.Variation != null)
        {
            var draw = options.Variation.Draw();
            rate *= PitchRatio.FromCents(draw.PitchCents);
            gain *= PitchRatio.GainFromDecibels(draw.GainDb);
            startSeconds += draw.StartOffsetSeconds;
            CheckRate(rate, nameof(options.Rate));
        }

        buffer = sampleBuffer;
        data = sampleBuffer.Data;
        frames = sourceFrames;
        sourceChannels = channels;
        channelOffset = chosen;
        voiceChannels = options.Channel.HasValue ? 1 : channels;
        outputSampleRate = sampleRate;
        sourceToOutput = (double)sampleBuffer.SampleRate / sampleRate;
        loop = options.Loop;
        loopStart = firstLoopFrame;
        loopEnd = endLoopFrame;
        interpolation = options.Interpolation;
        startOffsetSeconds = startSeconds;
        gainGlideFrames = Math.Max(1, (int)Math.Round(GainGlideSeconds * sampleRate));

        position = startSeconds * sampleBuffer.SampleRate;
        wrapped = false;
        if (loop && position >= loopEnd)
        {
            position = loopStart + (position - loopStart) % (loopEnd - loopStart);
            wrapped = true;
        }

        delayRemaining = (long)Math.Round(options.DelaySeconds * sampleRate);
        fadeInFrames = (int)Math.Min(int.MaxValue, Math.Round(options.FadeInSeconds * sampleRate));
        fadeInDone = 0;
        currentGain = (float)gain;
        glideTargetGain = currentGain;
        gainStep = 0f;
        glideRemaining = 0;
        stopping = false;
        stopFrames = 0;
        stopDone = 0;
        stopStartLevel = 1f;
        finished = !loop && position >= frames;

        Interlocked.Exchange(ref requestedRate, rate);
        Volatile.Write(ref requestedGain, currentGain);
        Interlocked.Exchange(ref pendingStopFrames, -1);
        finishedFlag = finished;
    }

    // Asks the audio thread to fade out and end. Any thread.
    internal void RequestStop(double fadeSeconds)
    {
        int rate = Math.Max(1, outputSampleRate);
        int fadeFrames = (int)Math.Min(int.MaxValue - 1, Math.Round(fadeSeconds * rate));
        Interlocked.Exchange(ref pendingStopFrames, fadeFrames);
    }

    // Adds this play's next samples into an interleaved output of the given channel count and
    // returns the frames it covered (fewer than the output holds only in the block where it ends).
    // Audio thread. Allocates nothing.
    internal int RenderAdd(Span<float> output, int outputChannels)
    {
        if (finished)
        {
            return 0;
        }

        int frameCount = output.Length / outputChannels;
        ApplyControlChanges();
        if (finished)
        {
            finishedFlag = true;
            return 0;
        }

        double step = Interlocked.CompareExchange(ref requestedRate, 0.0, 0.0) * sourceToOutput;
        bool exactStep = step == 1.0;
        bool sinc = interpolation == SampleInterpolation.WindowedSinc;
        double cutoff = WindowedSincKernel.CutoffFor(step);
        Span<float> weights = sinc ? stackalloc float[WindowedSincKernel.MaxTaps] : Span<float>.Empty;
        var kernel = sinc ? WindowedSincKernel.Shared : null;
        int mapping = MappingFor(outputChannels);
        float downmix = 1f / voiceChannels;

        int frame = 0;
        for (; frame < frameCount; frame++)
        {
            if (delayRemaining > 0)
            {
                delayRemaining--;
                continue;
            }

            float level = currentGain;
            if (glideRemaining > 0)
            {
                currentGain += gainStep;
                if (--glideRemaining == 0)
                {
                    currentGain = glideTargetGain;
                }
            }
            if (fadeInDone < fadeInFrames)
            {
                level *= (float)(0.5 - 0.5 * Math.Cos(Math.PI * fadeInDone / fadeInFrames));
                fadeInDone++;
            }
            if (stopping)
            {
                level *= stopStartLevel * (float)(0.5 + 0.5 * Math.Cos(Math.PI * stopDone / stopFrames));
                stopDone++;
            }

            int k = (int)position;
            double t = position - k;
            int tapCount = 0;
            int firstOffset = 0;
            if (sinc && !(exactStep && t == 0.0))
            {
                tapCount = kernel.ComputeWeights(t, cutoff, weights, out firstOffset);
            }

            int outBase = frame * outputChannels;
            for (int c = 0; c < voiceChannels; c++)
            {
                float value;
                if (t == 0.0 && exactStep)
                {
                    value = Fetch(k, c);
                }
                else if (sinc)
                {
                    float sum = 0f;
                    int index = k + firstOffset;
                    for (int i = 0; i < tapCount; i++, index++)
                    {
                        float weight = weights[i];
                        if (weight != 0f)
                        {
                            sum += weight * Fetch(index, c);
                        }
                    }
                    value = sum;
                }
                else
                {
                    value = CatmullRom.Interpolate(Fetch(k - 1, c), Fetch(k, c), Fetch(k + 1, c), Fetch(k + 2, c), (float)t);
                }

                value *= level;
                switch (mapping)
                {
                    case MapDirect:
                        output[outBase + c] += value;
                        break;
                    case MapMonoToAll:
                        for (int o = 0; o < outputChannels; o++)
                        {
                            output[outBase + o] += value;
                        }
                        break;
                    case MapDownmix:
                        output[outBase] += value * downmix;
                        break;
                    default:
                        if (c < outputChannels)
                        {
                            output[outBase + c] += value;
                        }
                        break;
                }
            }

            position += step;
            if (loop)
            {
                if (position >= loopEnd)
                {
                    position = loopStart + (position - loopStart) % (loopEnd - loopStart);
                    wrapped = true;
                }
            }
            else if (position >= frames)
            {
                finished = true;
            }

            if (stopping && stopDone >= stopFrames)
            {
                finished = true;
            }

            if (finished)
            {
                frame++;
                break;
            }
        }

        if (finished)
        {
            finishedFlag = true;
        }

        return frame;
    }

    private int MappingFor(int outputChannels)
    {
        if (outputChannels == voiceChannels)
        {
            return MapDirect;
        }
        if (voiceChannels == 1)
        {
            return MapMonoToAll;
        }
        return outputChannels == 1 ? MapDownmix : MapTruncate;
    }

    // Picks up gain and stop requests from control threads, once per block.
    private void ApplyControlChanges()
    {
        float target = Volatile.Read(ref requestedGain);
        if (target != glideTargetGain)
        {
            glideTargetGain = target;
            glideRemaining = gainGlideFrames;
            gainStep = (target - currentGain) / gainGlideFrames;
        }

        int stopRequest = Interlocked.Exchange(ref pendingStopFrames, -1);
        if (stopRequest < 0)
        {
            return;
        }

        if (stopRequest == 0 || delayRemaining > 0)
        {
            // Nothing has sounded yet (still waiting), or no fade was asked for: end now.
            finished = true;
            return;
        }

        float levelNow = stopping
            ? stopStartLevel * (float)(0.5 + 0.5 * Math.Cos(Math.PI * stopDone / stopFrames))
            : 1f;
        int remaining = stopping ? stopFrames - stopDone : int.MaxValue;
        if (stopRequest < remaining)
        {
            stopping = true;
            stopFrames = stopRequest;
            stopDone = 0;
            stopStartLevel = levelNow;
        }
    }

    // One sample of one of this play's channels at a frame index of the recording, with the loop
    // region's wrap-around applied and silence outside the recording.
    private float Fetch(int index, int channel)
    {
        if (loop)
        {
            if (index >= loopEnd)
            {
                index = loopStart + (index - loopStart) % (loopEnd - loopStart);
            }
            else if (wrapped && index < loopStart)
            {
                int length = loopEnd - loopStart;
                index = loopEnd - 1 - (loopStart - 1 - index) % length;
            }
        }

        if ((uint)index >= (uint)frames)
        {
            return 0f;
        }

        return data[index * sourceChannels + channelOffset + channel];
    }

    private static void CheckRate(double rate, string name)
    {
        if (!(rate > 0.0) || double.IsInfinity(rate))
        {
            throw new ArgumentOutOfRangeException(name, rate, "The playback rate must be a positive, finite number.");
        }
    }

    private static void CheckGain(float gain, string name)
    {
        if (!(gain >= 0f) || float.IsInfinity(gain))
        {
            throw new ArgumentOutOfRangeException(name, gain, "The gain must be zero or a positive, finite number.");
        }
    }

    private static void CheckNonNegative(double value, string name)
    {
        if (!(value >= 0.0) || double.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "The value must be zero or a positive, finite number of seconds.");
        }
    }
}
