using System;
using System.IO;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// A recording loaded once into memory as 32-bit float samples, never changed afterwards, and
/// shared by every <see cref="SamplePlayback"/> that plays it.
/// </summary>
/// <remarks>
/// <para>
/// Load a footstep, a call or an impact once; then start as many plays of it as you like, at once,
/// each at its own rate and gain. No play copies the samples: they all read this one array, which
/// is why it can never change after loading (the factory methods copy what they are given).
/// </para>
/// <para>
/// The buffer keeps the recording's own sample rate and channels. A play at an output running at
/// another rate folds the difference into its playback rate, so no separate conversion pass is
/// made and nothing is decoded twice.
/// </para>
/// <para>
/// Cost to be aware of: the whole recording is held in memory at four bytes per sample per channel.
/// Right for short sounds, wrong for a soundtrack.
/// </para>
/// <code>
/// var step = SampleBuffer.FromFile("footstep.wav");
/// var pool = new SamplePlaybackPool(48000, 2);
/// pool.Play(step, new SamplePlaybackOptions { Rate = PitchRatio.FromSemitones(-1) });
/// </code>
/// </remarks>
public sealed class SampleBuffer
{
    private const int ReadChunkSamples = 16384;

    private readonly float[] samples;

    private SampleBuffer(float[] samples, int sampleRate, int channels)
    {
        this.samples = samples;
        SampleRate = sampleRate;
        Channels = channels;
        FrameCount = samples.Length / channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
    }

    /// <summary>Gets the recording's sample rate, in Hz.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the recording's channel count.</summary>
    public int Channels { get; }

    /// <summary>Gets the number of sample frames (one sample per channel) in the recording.</summary>
    public int FrameCount { get; }

    /// <summary>Gets the recording's length at its own rate.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)FrameCount / SampleRate);

    /// <summary>Gets the recording's format: 32-bit IEEE float at its own rate and channel count.</summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>Gets the samples, interleaved by channel. Read-only: the buffer never changes.</summary>
    public ReadOnlyMemory<float> Samples => samples;

    // The array every play reads. Internal so plays share it without a copy and tests can prove it.
    internal float[] Data => samples;

    /// <summary>
    /// Loads a recording from a file, through the reader <see cref="AudioFileReaderRegistry"/> holds
    /// for its extension (WAV, MP3, Ogg Vorbis and FLAC out of the box).
    /// </summary>
    /// <param name="fileName">The file to load.</param>
    /// <returns>The loaded buffer, at the file's own sample rate and channel count.</returns>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is null or blank.</exception>
    /// <exception cref="NotSupportedException">No reader is registered for the extension.</exception>
    /// <exception cref="InvalidDataException">The file holds no audio.</exception>
    public static SampleBuffer FromFile(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("A file name is required.", nameof(fileName));
        }

        using var reader = AudioFileReaderRegistry.OpenFile(fileName);
        return FromWaveStream(reader, fileName);
    }

    /// <summary>
    /// Loads a recording from a stream, through the reader <see cref="AudioFileReaderRegistry"/>
    /// holds for the given file name or extension. The stream is read but not disposed, and is not
    /// referenced after this returns.
    /// </summary>
    /// <param name="stream">A readable stream positioned at the start of an audio file.</param>
    /// <param name="fileNameOrExtension">The file's name or extension (".wav", "step.ogg"), which chooses the reader.</param>
    /// <returns>The loaded buffer, at the recording's own sample rate and channel count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="fileNameOrExtension"/> is null or blank.</exception>
    /// <exception cref="NotSupportedException">No reader is registered for the extension.</exception>
    /// <exception cref="InvalidDataException">The stream holds no audio.</exception>
    public static SampleBuffer FromStream(Stream stream, string fileNameOrExtension)
    {
        if (stream == null)
        {
            throw new ArgumentNullException(nameof(stream));
        }
        if (string.IsNullOrWhiteSpace(fileNameOrExtension))
        {
            throw new ArgumentException("A file name or extension is required to choose the reader.", nameof(fileNameOrExtension));
        }

        var factory = AudioFileReaderRegistry.GetFactory(fileNameOrExtension);
        using var reader = factory(stream);
        return FromWaveStream(reader, fileNameOrExtension);
    }

    /// <summary>
    /// Creates a buffer from samples already in memory. The samples are copied, so changing the
    /// array afterwards does not change the buffer.
    /// </summary>
    /// <param name="interleavedSamples">The samples, interleaved by channel when there is more than one.</param>
    /// <param name="sampleRate">Their sample rate, in Hz.</param>
    /// <param name="channels">Their channel count.</param>
    /// <returns>The buffer.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="sampleRate"/> or <paramref name="channels"/> is not positive.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The sample count is not a whole number of frames, or there are no samples.
    /// </exception>
    public static SampleBuffer FromSamples(ReadOnlySpan<float> interleavedSamples, int sampleRate, int channels = 1)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        }
        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
        }
        if (interleavedSamples.Length == 0)
        {
            throw new ArgumentException("A buffer needs at least one sample frame.", nameof(interleavedSamples));
        }
        if (interleavedSamples.Length % channels != 0)
        {
            throw new ArgumentException(
                $"{interleavedSamples.Length} samples are not a whole number of {channels}-channel frames.",
                nameof(interleavedSamples));
        }

        return new SampleBuffer(interleavedSamples.ToArray(), sampleRate, channels);
    }

    /// <summary>
    /// Creates a buffer from samples already in memory, taking the rate and channel count from a
    /// format. The samples are copied.
    /// </summary>
    /// <param name="interleavedSamples">The samples, interleaved by channel when there is more than one.</param>
    /// <param name="format">The format whose sample rate and channel count describe the samples.</param>
    /// <returns>The buffer.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="format"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The sample count is not a whole number of frames, or there are no samples.
    /// </exception>
    public static SampleBuffer FromSamples(ReadOnlySpan<float> interleavedSamples, WaveFormat format)
    {
        if (format == null)
        {
            throw new ArgumentNullException(nameof(format));
        }

        return FromSamples(interleavedSamples, format.SampleRate, format.Channels);
    }

    /// <summary>
    /// Reads a sample provider to its end into a new buffer. Only for a provider that ends: one
    /// that never returns 0 from Read never finishes loading.
    /// </summary>
    /// <param name="source">The provider to read.</param>
    /// <returns>The buffer, at the provider's sample rate and channel count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="InvalidDataException">The provider produced no audio.</exception>
    public static SampleBuffer FromSampleProvider(ISampleProvider source)
    {
        if (source == null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        return ReadAll(source, 0, "the sample provider");
    }

    private static SampleBuffer FromWaveStream(WaveStream reader, string what)
    {
        var format = reader.WaveFormat;
        long expected = 0;
        if (format.BlockAlign > 0 && reader.Length > 0)
        {
            expected = reader.Length / format.BlockAlign * format.Channels;
        }

        return ReadAll(reader.ToSampleProvider(), expected, what);
    }

    private static SampleBuffer ReadAll(ISampleProvider source, long expectedSamples, string what)
    {
        var format = source.WaveFormat;
        int channels = format.Channels;
        if (channels <= 0 || format.SampleRate <= 0)
        {
            throw new InvalidDataException($"{what} reports no usable format ({format.SampleRate} Hz, {channels} channels).");
        }

        int capacity = (int)Math.Clamp(expectedSamples, ReadChunkSamples, Array.MaxLength);
        var data = new float[capacity];
        int count = 0;
        int chunk = Math.Max(channels, ReadChunkSamples / channels * channels);

        while (true)
        {
            if (data.Length - count < chunk)
            {
                Array.Resize(ref data, (int)Math.Min(Array.MaxLength, (long)data.Length * 2 + chunk));
            }

            int read = source.Read(data.AsSpan(count, chunk));
            if (read <= 0)
            {
                break;
            }

            count += read;
        }

        count -= count % channels;
        if (count == 0)
        {
            throw new InvalidDataException($"{what} holds no audio.");
        }

        if (count != data.Length)
        {
            Array.Resize(ref data, count);
        }

        return new SampleBuffer(data, format.SampleRate, channels);
    }
}
