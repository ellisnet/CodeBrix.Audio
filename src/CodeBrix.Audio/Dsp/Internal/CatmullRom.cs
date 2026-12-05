using System.Runtime.CompilerServices;

namespace CodeBrix.Audio.Dsp.Internal;

/// <summary>
/// Cubic (Catmull-Rom) interpolation between equally spaced samples: four neighbours, no table,
/// no state.
/// </summary>
/// <remarks>
/// <para>
/// It passes exactly through the samples (at <c>t = 0</c> the result IS <c>y1</c>, bit for bit, for
/// finite input) and reproduces straight lines exactly, which is what lets a player at an integer
/// read position copy its source unchanged. It does not band-limit, so reading faster than the
/// source rate (transposing up) lets content above the output's Nyquist frequency fold back;
/// <see cref="WindowedSincKernel"/> is the alternative that does not.
/// </para>
/// <para>
/// Callers fetch the four neighbours themselves, from whatever storage they keep (a flat buffer, a
/// looped region, a circular delay line), so one kernel serves them all.
/// </para>
/// </remarks>
internal static class CatmullRom
{
    /// <summary>
    /// Interpolates between <paramref name="y1"/> and <paramref name="y2"/>.
    /// </summary>
    /// <param name="y0">The sample before <paramref name="y1"/>.</param>
    /// <param name="y1">The sample at the integer position.</param>
    /// <param name="y2">The sample after <paramref name="y1"/>.</param>
    /// <param name="y3">The sample after <paramref name="y2"/>.</param>
    /// <param name="t">The fraction between <paramref name="y1"/> (0) and <paramref name="y2"/> (1).</param>
    /// <returns>The interpolated value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Interpolate(float y0, float y1, float y2, float y3, float t)
    {
        float c1 = 0.5f * (y2 - y0);
        float c2 = y0 - 2.5f * y1 + 2f * y2 - 0.5f * y3;
        float c3 = 0.5f * (y3 - y0) + 1.5f * (y1 - y2);
        return ((c3 * t + c2) * t + c1) * t + y1;
    }
}
