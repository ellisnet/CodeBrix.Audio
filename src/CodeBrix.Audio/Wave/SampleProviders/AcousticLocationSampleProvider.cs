using System;
using CodeBrix.Audio.Engine.Acoustics;

namespace CodeBrix.Audio.Wave.SampleProviders;

/// <summary>
/// Plays any sound AS IF IN A PLACE: an <see cref="ISampleProvider"/> that puts its source in an
/// <see cref="AcousticLocation"/> - a cathedral, a tiled bathroom, a canyon, a car - with the location's
/// early reflections, reverberant tail, echoes and resonances, or its impulse response.
/// </summary>
/// <remarks>
/// <para>
/// <code>
/// var inCathedral = new AcousticLocationSampleProvider(reader, AcousticLocations.Cathedral);
/// </code>
/// </para>
/// <para>
/// FORMAT. The output is 32-bit float at the source's rate. A mono source comes out STEREO (the reverb
/// is decorrelated across the two sides); a source with 2 to 16 channels keeps its channel count, the
/// reverb decorrelated across all of them. The dry sound passes through the location's direct-sound
/// filter (only the underwater location has one) at <see cref="DryLevel"/>; the reverb of the channels'
/// mean is added at the location's own wet level times <see cref="WetLevel"/>.
/// </para>
/// <para>
/// CHANGING THE LOCATION while it plays crossfades (over the crossfade time given to the constructor):
/// the new location's reverb is built on the thread that sets <see cref="Location"/> - for a
/// convolution location, that is where its impulse response is prepared - and the old one's tail rings
/// on and dies away. When the source ends, <see cref="Read"/> keeps going until the tail has died away
/// (unless <see cref="PlayTail"/> is false), then ends.
/// </para>
/// <para>
/// THREADING. <see cref="Read"/> is the audio thread: it takes no lock and allocates nothing.
/// <see cref="Location"/>, <see cref="DryLevel"/> and <see cref="WetLevel"/> may be set from any thread
/// while it plays; gain changes glide over one block.
/// </para>
/// </remarks>
public sealed class AcousticLocationSampleProvider : ISampleProvider
{
    private readonly ISampleProvider source;
    private readonly AcousticLocationProcessor processor;
    private readonly int sourceChannels;
    private readonly int channels;
    private readonly float[] monoScratch;
    private bool sourceEnded;

    /// <summary>Creates the effect.</summary>
    /// <param name="source">The sound, 32-bit float, 1 to 16 channels.</param>
    /// <param name="location">The place; null for none (the dry sound, until a location is set).</param>
    /// <param name="crossfadeSeconds">How long a change of location crossfades, seconds (0.01 to 10; default 0.5).</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException">The source has more than 16 channels.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The crossfade time is out of range.</exception>
    public AcousticLocationSampleProvider(ISampleProvider source, AcousticLocation location = null, double crossfadeSeconds = 0.5)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        sourceChannels = source.WaveFormat.Channels;
        if (sourceChannels < 1 || sourceChannels > 16)
        {
            throw new ArgumentException("The source must have 1 to 16 channels.", nameof(source));
        }

        if (!(crossfadeSeconds >= 0.01 && crossfadeSeconds <= 10.0))
        {
            throw new ArgumentOutOfRangeException(nameof(crossfadeSeconds), crossfadeSeconds, "The crossfade must be 0.01 to 10 seconds.");
        }

        channels = sourceChannels == 1 ? 2 : sourceChannels;
        int rate = source.WaveFormat.SampleRate;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        processor = new AcousticLocationProcessor(rate, channels, crossfadeSeconds);
        monoScratch = sourceChannels == 1 ? new float[4096] : null;
        if (location != null)
        {
            processor.SetLocation(location);
        }
    }

    /// <summary>Gets the output format: 32-bit float at the source's rate; stereo for a mono source, otherwise the source's channels.</summary>
    public WaveFormat WaveFormat { get; }

    /// <summary>Gets the source.</summary>
    public ISampleProvider Source => source;

    /// <summary>
    /// Gets or sets the location (null or <see cref="AcousticLocation.None"/> for none). Setting it
    /// builds the new location's reverb on the calling thread and crossfades to it while playing.
    /// </summary>
    public AcousticLocation Location
    {
        get => processor.Location;
        set => processor.SetLocation(value);
    }

    /// <summary>Gets or sets the level of the dry sound (default 1; 0 for the reverb alone).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The level is negative or not finite.</exception>
    public float DryLevel
    {
        get => processor.DryGain;
        set => processor.DryGain = CheckLevel(value);
    }

    /// <summary>Gets or sets a factor on the location's own wet level (default 1; 0 for the dry sound alone).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The level is negative or not finite.</exception>
    public float WetLevel
    {
        get => processor.WetGain;
        set => processor.WetGain = CheckLevel(value);
    }

    /// <summary>
    /// Gets or sets whether, once the source has ended, the output carries on until the reverb's tail
    /// has died away (default true). False ends the output with the source.
    /// </summary>
    public bool PlayTail { get; set; } = true;

    /// <summary>Fills the buffer with the sound in its location.</summary>
    /// <param name="buffer">The buffer, interleaved.</param>
    /// <returns>The samples written; 0 once the source has ended and the tail has died away.</returns>
    public int Read(Span<float> buffer)
    {
        int frames = buffer.Length / channels;
        int done = 0;
        while (done < frames)
        {
            int want = frames - done;
            Span<float> target = buffer.Slice(done * channels, want * channels);
            int got = sourceEnded ? 0 : ReadSource(target, want);
            if (got < want)
            {
                sourceEnded = true;
                if (!PlayTail || !processor.IsRinging)
                {
                    if (got > 0)
                    {
                        processor.Process(target.Slice(0, got * channels), channels);
                    }

                    done += got;
                    break;
                }

                // The tail: silence in, the reverb out.
                target.Slice(got * channels).Clear();
                got = want;
            }

            processor.Process(target.Slice(0, got * channels), channels);
            done += got;
        }

        return done * channels;
    }

    // Reads up to `frames` frames of the source into `target` in the output layout; returns frames read.
    private int ReadSource(Span<float> target, int frames)
    {
        if (sourceChannels != 1)
        {
            int filled = 0;
            int wanted = frames * channels;
            while (filled < wanted)
            {
                int read = source.Read(target.Slice(filled, wanted - filled));
                if (read <= 0)
                {
                    break;
                }

                filled += read;
            }

            return filled / channels;
        }

        int total = 0;
        while (total < frames)
        {
            int chunk = Math.Min(frames - total, monoScratch.Length);
            int got = 0;
            while (got < chunk)
            {
                int read = source.Read(monoScratch.AsSpan(got, chunk - got));
                if (read <= 0)
                {
                    break;
                }

                got += read;
            }

            for (int i = 0; i < got; i++)
            {
                float v = monoScratch[i];
                target[(total + i) * 2] = v;
                target[(total + i) * 2 + 1] = v;
            }

            total += got;
            if (got < chunk)
            {
                break;
            }
        }

        return total;
    }

    private static float CheckLevel(float value)
    {
        if (!(value >= 0f) || float.IsInfinity(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A level must be zero or a positive, finite number.");
        }

        return value;
    }
}
