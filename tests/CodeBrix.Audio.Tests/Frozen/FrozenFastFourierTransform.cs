// FROZEN REFERENCE COPY - TEST ONLY. NEVER "TIDY" THIS FILE.
//
// This is a verbatim copy of src/CodeBrix.Audio/Dsp/FastFourierTransform.cs as it stood on 2026-12-04, BEFORE its
// transform core moved down into CodeBrix.Audio.Engine (so the shared partitioned convolution in
// CodeBrix.Audio.Engine.Acoustics could use it without a second FFT). The only edits are the
// namespace, the type name (FrozenFastFourierTransform), its visibility (internal) and this header. The
// bit-identity fences demand that the live public type still produces exactly these bits, on the same
// machine. Do not refactor, reformat, fix or "improve" anything in it.
//
// ONE DELIBERATE EXCEPTION, made 2026-12-04 together with the same change to the live transform
// (src/CodeBrix.Audio.Engine/Dsp/RadixTwoFft.cs): the twiddle recurrence (c1, c2, u1, u2, z) runs in
// double precision and the butterflies take it rounded to float (w1, w2). In single precision the
// recurrence lost all accuracy at large sizes - 1 - c1 cancels to nothing once c1 rounds to 1.0f - so
// a 65536-point transform was garbage. This copy carries the fix so the fence keeps meaning "the MOVE
// into the Engine changed nothing"; the accuracy itself is fenced by FastFourierTransformAccuracyTests.

using System;
using CodeBrix.Audio.Dsp;

namespace CodeBrix.Audio.Tests.Frozen;

/// <summary>
/// Summary description for FastFourierTransform.
/// </summary>
internal static class FrozenFastFourierTransform
{
    /// <summary>
    /// This computes an in-place complex-to-complex FFT
    /// x and y are the real and imaginary arrays of 2^m points.
    /// </summary>
    public static void FFT(bool forward, int m, Complex[] data)
        => FFT(forward, m, data.AsSpan());

    /// <summary>
    /// This computes an in-place complex-to-complex FFT over the first 2^m elements of the span.
    /// </summary>
    public static void FFT(bool forward, int m, Span<Complex> data)
    {
        int n, i, i1, j, k, i2, l, l1, l2;
        float tx, ty, t1, t2, w1, w2;
        double c1, c2, u1, u2, z;

        // Calculate the number of points
        n = 1 << m;

        // Do the bit reversal
        i2 = n >> 1;
        j = 0;
        for (i = 0; i < n - 1; i++)
        {
            if (i < j)
            {
                tx = data[i].X;
                ty = data[i].Y;
                data[i].X = data[j].X;
                data[i].Y = data[j].Y;
                data[j].X = tx;
                data[j].Y = ty;
            }
            k = i2;

            while (k <= j)
            {
                j -= k;
                k >>= 1;
            }
            j += k;
        }

        // Compute the FFT
        c1 = -1.0;
        c2 = 0.0;
        l2 = 1;
        for (l = 0; l < m; l++)
        {
            l1 = l2;
            l2 <<= 1;
            u1 = 1.0;
            u2 = 0.0;
            for (j = 0; j < l1; j++)
            {
                w1 = (float)u1;
                w2 = (float)u2;
                for (i = j; i < n; i += l2)
                {
                    i1 = i + l1;
                    t1 = w1 * data[i1].X - w2 * data[i1].Y;
                    t2 = w1 * data[i1].Y + w2 * data[i1].X;
                    data[i1].X = data[i].X - t1;
                    data[i1].Y = data[i].Y - t2;
                    data[i].X += t1;
                    data[i].Y += t2;
                }
                z = u1 * c1 - u2 * c2;
                u2 = u1 * c2 + u2 * c1;
                u1 = z;
            }
            c2 = Math.Sqrt((1.0 - c1) / 2.0);
            if (forward)
                c2 = -c2;
            c1 = Math.Sqrt((1.0 + c1) / 2.0);
        }

        // Scaling for forward transform
        if (forward)
        {
            float scale = 1.0f / n;
            for (i = 0; i < n; i++)
            {
                data[i].X *= scale;
                data[i].Y *= scale;
            }
        }
    }
    
    /// <summary>
    /// Applies a Hamming Window
    /// </summary>
    /// <param name="n">Index into frame</param>
    /// <param name="frameSize">Frame size (e.g. 1024)</param>
    /// <returns>Multiplier for Hamming window</returns>
    public static double HammingWindow(int n, int frameSize)
    {
        return 0.54 - 0.46 * Math.Cos((2 * Math.PI * n) / (frameSize - 1));
    }

    /// <summary>
    /// Applies a Hann Window
    /// </summary>
    /// <param name="n">Index into frame</param>
    /// <param name="frameSize">Frame size (e.g. 1024)</param>
    /// <returns>Multiplier for Hann window</returns>
    public static double HannWindow(int n, int frameSize)
    {
        return 0.5 * (1 - Math.Cos((2 * Math.PI * n) / (frameSize - 1)));
    }

    /// <summary>
    /// Applies a Blackman-Harris Window
    /// </summary>
    /// <param name="n">Index into frame</param>
    /// <param name="frameSize">Frame size (e.g. 1024)</param>
    /// <returns>Multiplier for Blackman-Harris window</returns>
    public static double BlackmanHarrisWindow(int n, int frameSize)
    {
        return 0.35875 - (0.48829 * Math.Cos((2 * Math.PI * n) / (frameSize - 1))) + (0.14128 * Math.Cos((4 * Math.PI * n) / (frameSize - 1))) - (0.01168 * Math.Cos((6 * Math.PI * n) / (frameSize - 1)));
    }
}
