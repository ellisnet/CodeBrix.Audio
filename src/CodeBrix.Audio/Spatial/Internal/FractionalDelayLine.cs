using System;
using System.Numerics;
using CodeBrix.Audio.Dsp.Internal;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// A short circular delay line read at fractional delays with Catmull-Rom interpolation (the
/// player's own interpolator), for the head model's interaural delay and pinna notch.
/// </summary>
/// <remarks>
/// <see cref="Push"/> writes the newest sample; <see cref="Read"/> then returns the signal
/// <c>delay</c> samples ago, where 1 is the sample before the newest. Delays below 1 read as 1
/// (the interpolator needs one newer neighbour). The capacity must exceed the largest delay by 3.
/// </remarks>
internal sealed class FractionalDelayLine
{
    private readonly float[] buffer;
    private readonly int mask;
    private int position;

    /// <summary>Creates a line holding at least <paramref name="capacity"/> samples.</summary>
    /// <param name="capacity">Samples (rounded up to a power of two, at least 4).</param>
    public FractionalDelayLine(int capacity)
    {
        int length = Math.Max((int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(capacity, 4)), 4);
        buffer = new float[length];
        mask = length - 1;
    }

    /// <summary>Gets the number of samples the line holds.</summary>
    public int Capacity => buffer.Length;

    /// <summary>Writes the next sample.</summary>
    /// <param name="x">The sample.</param>
    public void Push(float x)
    {
        position = (position + 1) & mask;
        buffer[position] = x;
    }

    /// <summary>The sample written <paramref name="delay"/> samples ago (0 = the newest).</summary>
    /// <param name="delay">Samples.</param>
    /// <returns>The sample.</returns>
    public float Tap(int delay) => buffer[(position - delay) & mask];

    /// <summary>The signal <paramref name="delay"/> samples ago, interpolated.</summary>
    /// <param name="delay">Samples (at least 1).</param>
    /// <returns>The interpolated sample.</returns>
    public float Read(float delay)
    {
        float d = MathF.Max(delay, 1f);
        float whole = MathF.Floor(d);
        float t = d - whole;
        int i = (int)whole;
        return CatmullRom.Interpolate(Tap(i - 1), Tap(i), Tap(i + 1), Tap(i + 2), t);
    }

    /// <summary>Clears the content.</summary>
    public void Clear() => Array.Clear(buffer);
}
