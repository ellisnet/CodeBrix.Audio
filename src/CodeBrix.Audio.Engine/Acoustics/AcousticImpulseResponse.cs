namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// An impulse response - a recording of how a space answers a click - for an acoustic location's
/// CONVOLUTION mode: mono (one channel, the same response in every output) or stereo (left and right).
/// Immutable; the samples are copied in.
/// </summary>
/// <remarks>
/// <para>
/// HOW IT IS USED. The response is resampled to the running rate (linearly) and normalised to unit
/// energy, so a location's <see cref="AcousticLocationParameters.WetLevel"/> means the same thing for a
/// convolution location as for a parametric one; then it is cut into partitions and transformed once,
/// on the thread that assigns the location - never on the audio thread. Its cost while playing grows
/// with its length: a few seconds is normal; tens of seconds is expensive.
/// </para>
/// <para>
/// A recorded response usually starts with the direct sound itself. As a plain effect that is usually
/// what you want (turn the dry level down to hear the recording as it was); in a spatial scene, where
/// each emitter's direct sound is already rendered, trim it with <see cref="TrimStart"/>.
/// </para>
/// <para>
/// To load one from a file, use CodeBrix.Audio's <c>ImpulseResponseFile.Load</c> (in the
/// CodeBrix.Audio.Wave.SampleProviders namespace); <see cref="CreateSynthetic"/> makes one in code.
/// No measured impulse responses ship with the library.
/// </para>
/// </remarks>
public sealed class AcousticImpulseResponse
{
    /// <summary>The longest response accepted, seconds.</summary>
    public const double MaximumSeconds = 30.0;

    private readonly float[][] _channels;

    private AcousticImpulseResponse(float[][] channels, int sampleRate, string? sourcePath)
    {
        _channels = channels;
        SampleRate = sampleRate;
        SourcePath = sourcePath;
    }

    /// <summary>Creates a mono response from samples (copied).</summary>
    /// <param name="samples">The response.</param>
    /// <param name="sampleRate">Its sample rate, Hz.</param>
    /// <param name="sourcePath">Where it came from, if a file (kept for reference only); or null.</param>
    /// <returns>The response.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
    /// <exception cref="ArgumentException">It is empty, too long, silent or not finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sample rate is not 8000 to 384000 Hz.</exception>
    public static AcousticImpulseResponse FromSamples(float[] samples, int sampleRate, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        return Create([(float[])samples.Clone()], sampleRate, sourcePath);
    }

    /// <summary>Creates a stereo response from samples (copied); the shorter channel is padded with silence.</summary>
    /// <param name="left">The left channel.</param>
    /// <param name="right">The right channel.</param>
    /// <param name="sampleRate">Its sample rate, Hz.</param>
    /// <param name="sourcePath">Where it came from, if a file; or null.</param>
    /// <returns>The response.</returns>
    /// <exception cref="ArgumentNullException">A channel is null.</exception>
    /// <exception cref="ArgumentException">It is empty, too long, silent or not finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The sample rate is not 8000 to 384000 Hz.</exception>
    public static AcousticImpulseResponse FromSamples(float[] left, float[] right, int sampleRate, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var length = Math.Max(left.Length, right.Length);
        var l = new float[length];
        var r = new float[length];
        Array.Copy(left, l, left.Length);
        Array.Copy(right, r, right.Length);
        return Create([l, r], sampleRate, sourcePath);
    }

    /// <summary>
    /// Makes a synthetic response in code: exponentially decaying noise with its own decay time per band
    /// (and slightly different noise per channel for a stereo one), after a pre-delay, with a short
    /// fade-in. Reproducible: the same arguments give the same samples. Good for trying the convolution
    /// mode without any files.
    /// </summary>
    /// <param name="decayTimes">The decay time (T60) per band, seconds (each 0.05 to 20).</param>
    /// <param name="sampleRate">The sample rate, Hz.</param>
    /// <param name="stereo">Whether to make two decorrelated channels.</param>
    /// <param name="seed">The noise seed.</param>
    /// <param name="preDelaySeconds">Silence before the response starts, seconds (0 to 0.5).</param>
    /// <returns>The response, as long as the longest band takes to fall by 60 dB.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An argument is out of range.</exception>
    public static AcousticImpulseResponse CreateSynthetic(
        AcousticBands decayTimes, int sampleRate, bool stereo = true, ulong seed = 1, float preDelaySeconds = 0.01f)
    {
        CheckRate(sampleRate);
        if (!(decayTimes.Min >= 0.05f && decayTimes.Max <= 20f))
        {
            throw new ArgumentOutOfRangeException(nameof(decayTimes), decayTimes, "Each decay time must be 0.05 to 20 seconds.");
        }

        if (!(preDelaySeconds >= 0f && preDelaySeconds <= 0.5f))
        {
            throw new ArgumentOutOfRangeException(nameof(preDelaySeconds), preDelaySeconds, "The pre-delay must be 0 to 0.5 seconds.");
        }

        var start = (int)(preDelaySeconds * sampleRate);
        var length = start + (int)(decayTimes.Max * sampleRate);
        var channels = new float[stereo ? 2 : 1][];
        for (var c = 0; c < channels.Length; c++)
        {
            channels[c] = SyntheticChannel(decayTimes, sampleRate, start, length, seed * 2654435761UL + (ulong)c * 977UL + 1UL);
        }

        return new AcousticImpulseResponse(channels, sampleRate, null);
    }

    /// <summary>How many channels: 1 (mono) or 2 (stereo).</summary>
    public int ChannelCount => _channels.Length;

    /// <summary>The length, in samples at <see cref="SampleRate"/>.</summary>
    public int Length => _channels[0].Length;

    /// <summary>The sample rate it was recorded (or made) at, Hz.</summary>
    public int SampleRate { get; }

    /// <summary>The length, seconds.</summary>
    public double DurationSeconds => (double)Length / SampleRate;

    /// <summary>The file it was loaded from, when it was (for reference only); otherwise null.</summary>
    public string? SourcePath { get; }

    /// <summary>A copy of one channel's samples.</summary>
    /// <param name="channel">0, or 1 for a stereo response's right channel.</param>
    /// <returns>The samples.</returns>
    public float[] CopyChannel(int channel) => (float[])_channels[channel].Clone();

    /// <summary>
    /// A copy without its first part - typically the direct sound, which a spatial scene renders
    /// separately - faded in over a millisecond so the cut does not click.
    /// </summary>
    /// <param name="seconds">How much to remove, seconds.</param>
    /// <returns>The trimmed response.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or leaves nothing.</exception>
    public AcousticImpulseResponse TrimStart(double seconds)
    {
        var cut = (int)Math.Round(seconds * SampleRate);
        if (cut < 0 || cut >= Length)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The trim must be zero or more and leave some of the response.");
        }

        var fade = Math.Max(1, SampleRate / 1000);
        var channels = new float[_channels.Length][];
        for (var c = 0; c < channels.Length; c++)
        {
            var trimmed = new float[Length - cut];
            Array.Copy(_channels[c], cut, trimmed, 0, trimmed.Length);
            for (var i = 0; i < Math.Min(fade, trimmed.Length); i++)
            {
                trimmed[i] *= (i + 1f) / fade;
            }

            channels[c] = trimmed;
        }

        return new AcousticImpulseResponse(channels, SampleRate, SourcePath);
    }

    // The channels, shared - never handed out.
    internal float[][] Channels => _channels;

    private static AcousticImpulseResponse Create(float[][] channels, int sampleRate, string? sourcePath)
    {
        CheckRate(sampleRate);
        if (channels[0].Length == 0)
        {
            throw new ArgumentException("An impulse response cannot be empty.", nameof(channels));
        }

        if (channels[0].Length > MaximumSeconds * sampleRate)
        {
            throw new ArgumentException($"An impulse response may be at most {MaximumSeconds} seconds long.", nameof(channels));
        }

        double energy = 0;
        foreach (var channel in channels)
        {
            foreach (var v in channel)
            {
                if (!float.IsFinite(v))
                {
                    throw new ArgumentException("An impulse response must contain only finite samples.", nameof(channels));
                }

                energy += (double)v * v;
            }
        }

        if (!(energy > 0))
        {
            throw new ArgumentException("An impulse response cannot be silent.", nameof(channels));
        }

        return new AcousticImpulseResponse(channels, sampleRate, sourcePath);
    }

    private static float[] SyntheticChannel(AcousticBands decay, int rate, int start, int length, ulong seed)
    {
        // Three noise bands - split at 500 Hz and 4 kHz by four cascaded one-pole low-passes each, so the
        // bands overlap little, yet always sum back to the noise - each with its own exponential
        // envelope, summed.
        var samples = new float[length];
        var state = seed | 1UL;
        var lowA = MathF.Exp(-2f * MathF.PI * 500f / rate);
        var highA = MathF.Exp(-2f * MathF.PI * 4000f / rate);
        Span<float> lowState = stackalloc float[4];
        Span<float> highState = stackalloc float[4];
        var k = new AcousticBands(6.9078f / decay.Low, 6.9078f / decay.Mid, 6.9078f / decay.High);
        var fadeIn = Math.Max(1, rate / 500);

        for (var i = start; i < length; i++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            var noise = (state >> 40) / (float)(1UL << 24) * 2f - 1f;

            var low = noise;
            var belowHigh = noise;
            for (var stage = 0; stage < 4; stage++)
            {
                low = lowState[stage] = low + lowA * (lowState[stage] - low);
                belowHigh = highState[stage] = belowHigh + highA * (highState[stage] - belowHigh);
            }

            var mid = belowHigh - low;
            var high = noise - belowHigh;

            var t = (i - start) / (float)rate;
            var value = low * MathF.Exp(-k.Low * t) + mid * MathF.Exp(-k.Mid * t) + high * MathF.Exp(-k.High * t);
            if (i - start < fadeIn)
            {
                value *= (i - start + 1f) / fadeIn;
            }

            samples[i] = value;
        }

        return samples;
    }

    private static void CheckRate(int sampleRate)
    {
        if (sampleRate < 8000 || sampleRate > 384000)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be 8000 to 384000 Hz.");
        }
    }
}
