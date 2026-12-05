using System;
using System.Numerics;
using CodeBrix.Audio.Dsp.Internal;

namespace CodeBrix.Audio.Spatial;

/// <summary>
/// Estimates how much of a sound source an obstacle hides from the listener, treating the source
/// as a sphere rather than a point - so a source partly behind a corner is partly occluded, and
/// the occlusion changes smoothly as it moves - using the application's own ray test. The library
/// owns no geometry.
/// </summary>
/// <remarks>
/// <para>
/// It casts <c>rayCount</c> segments from the listener to points spread through the source's
/// sphere (seeded, so the same call gives the same answer) and returns the fraction blocked, ready
/// for <see cref="SpatialEmitter.Occlusion"/>. The scene smooths the value, so calling it a few
/// times a second is enough.
/// </para>
/// <para>
/// Call it on a game or worker thread, NEVER the audio thread: the callback is the application's
/// physics query and may take any time. It allocates nothing itself.
/// </para>
/// </remarks>
public static class VolumetricOcclusion
{
    /// <summary>Estimates the occluded fraction of a spherical source.</summary>
    /// <param name="listenerPosition">The listener's position (where the segments start), metres.</param>
    /// <param name="sourceCentre">The centre of the source, metres.</param>
    /// <param name="sourceRadius">The source's radius, metres (0 = a point: every segment goes to the centre).</param>
    /// <param name="rayCount">How many segments to test, 1 to 4096 (16 to 64 is typical).</param>
    /// <param name="isSegmentBlocked">The application's test: true when anything lies on the segment from the first point to the second.</param>
    /// <param name="seed">The seed for the sample points (default 0); the same seed gives the same points.</param>
    /// <returns>The blocked fraction, 0 (clear) to 1 (fully blocked).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isSegmentBlocked"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The radius or ray count is out of range.</exception>
    public static float Estimate(Vector3 listenerPosition, Vector3 sourceCentre, float sourceRadius, int rayCount,
        Func<Vector3, Vector3, bool> isSegmentBlocked, ulong seed = 0)
    {
        if (isSegmentBlocked == null)
        {
            throw new ArgumentNullException(nameof(isSegmentBlocked));
        }
        if (!(sourceRadius >= 0f) || float.IsInfinity(sourceRadius))
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRadius), sourceRadius, "The radius must be zero or a positive, finite number.");
        }
        if (rayCount < 1 || rayCount > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(rayCount), rayCount, "The ray count must be 1 to 4096.");
        }

        var random = new SplitMix64(seed);
        int blocked = 0;
        for (int i = 0; i < rayCount; i++)
        {
            Vector3 target = sourceCentre;
            if (sourceRadius > 0f)
            {
                // A uniform point in the unit ball by rejection, scaled to the source.
                Vector3 point;
                do
                {
                    point = new Vector3(random.NextBipolar(), random.NextBipolar(), random.NextBipolar());
                }
                while (point.LengthSquared() > 1f);
                target += point * sourceRadius;
            }
            if (isSegmentBlocked(listenerPosition, target))
            {
                blocked++;
            }
        }
        return blocked / (float)rayCount;
    }
}
