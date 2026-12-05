using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio;

/// <summary>
/// What the sample plays: the variable-rate pool and the spatial scene, summed. Both are read for
/// the same number of frames every time, so the pool's clock (which the scenes run on) is the
/// spatial scene's clock as well.
/// </summary>
internal sealed class MixedOutput : ISampleProvider
{
    private readonly SamplePlaybackPool pool;
    private readonly SpatialScene spatial;
    private float[] scratch = new float[4096];

    /// <summary>Mixes a pool and a scene of the same rate, both stereo.</summary>
    /// <param name="pool">The pool.</param>
    /// <param name="spatial">The spatial scene.</param>
    public MixedOutput(SamplePlaybackPool pool, SpatialScene spatial)
    {
        this.pool = pool;
        this.spatial = spatial;
    }

    /// <inheritdoc />
    public WaveFormat WaveFormat => pool.WaveFormat;

    /// <inheritdoc />
    public int Read(Span<float> buffer)
    {
        if (scratch.Length < buffer.Length)
        {
            scratch = new float[buffer.Length];
        }
        var spatialPart = scratch.AsSpan(0, buffer.Length);
        pool.Read(buffer);
        spatial.Read(spatialPart);
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] += spatialPart[i];
        }
        return buffer.Length;
    }
}
