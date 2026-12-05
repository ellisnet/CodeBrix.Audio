using System;
using System.Threading;
using CodeBrix.Audio.Wave;

namespace SpatialAudio;

/// <summary>
/// Passes a source through and counts the frames read from it: the clock a live scene runs on, whatever
/// it plays (the pool, a speaker scene, an Ambisonic playback...).
/// </summary>
internal sealed class ClockedOutput : ISampleProvider
{
    private readonly ISampleProvider source;
    private long frames;

    /// <summary>Wraps a source.</summary>
    /// <param name="source">The source.</param>
    public ClockedOutput(ISampleProvider source)
    {
        this.source = source;
    }

    /// <inheritdoc />
    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>The frames read so far, in seconds.</summary>
    public double Seconds => Interlocked.Read(ref frames) / (double)WaveFormat.SampleRate;

    /// <inheritdoc />
    public int Read(Span<float> buffer)
    {
        int channels = WaveFormat.Channels;
        int read = source.Read(buffer);
        // A live output never ends: silence after a finite source.
        buffer.Slice(read).Clear();
        Interlocked.Add(ref frames, buffer.Length / channels);
        return buffer.Length;
    }
}
