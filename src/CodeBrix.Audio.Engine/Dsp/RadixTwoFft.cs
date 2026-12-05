// Adapted from NAudio (MIT; see THIRD-PARTY-NOTICES.txt) by way of CodeBrix.Audio's Dsp/FastFourierTransform.cs.

namespace CodeBrix.Audio.Engine.Dsp; //was previously: NAudio.Dsp;

/// <summary>
/// The in-place radix-2 complex FFT behind CodeBrix.Audio's public <c>FastFourierTransform.FFT</c> and
/// <c>FftProcessor</c>, and behind the shared partitioned convolution in
/// <see cref="CodeBrix.Audio.Engine.Acoustics.PartitionedConvolver"/>. ONE transform for the whole
/// family: a fix made here reaches every caller.
/// </summary>
/// <remarks>
/// Moved here verbatim from CodeBrix.Audio's <c>Dsp/FastFourierTransform.cs</c> when the reverb and the
/// convolution became one shared implementation in the Engine; the public type is now a front over this one and produces the same
/// bits (fenced by FftProcessorFrozenCopyTests). The forward transform is scaled by 1/n, the inverse is
/// not.
/// <para>
/// ONE DIVERGENCE FROM THE ORIGINAL: the twiddle recurrence (c1, c2, u1, u2, z) runs in DOUBLE
/// precision, and each butterfly column takes the twiddle rounded to float (w1, w2); the butterflies
/// themselves are unchanged single precision. The original carried the recurrence in float, and it lost
/// all accuracy at large sizes: <c>sqrt((1 - c1) / 2)</c> cancels to nothing once c1 rounds to 1.0f, and the
/// rotation accumulated error over thousands of steps - a 1024-point transform's largest false peak was
/// -77 dB, an 8192-point one's -42 dB, and a 65536-point transform was garbage. Now every size measures
/// at single precision's own limit (about 1.3e-7 relative error, false peaks near -150 dB;
/// FastFourierTransformAccuracyTests). Only square roots, multiplies and adds are used - all exactly
/// specified by IEEE 754 - so the result is still the same bits on every platform.
/// </para>
/// </remarks>
internal static class RadixTwoFft
{
    /// <summary>
    /// Computes an in-place complex-to-complex FFT over the first 2^m elements of the span.
    /// </summary>
    /// <param name="forward">True for the forward (1/n scaled) transform, false for the inverse.</param>
    /// <param name="m">The base-2 logarithm of the transform length.</param>
    /// <param name="data">The data, transformed in place.</param>
    public static void Transform(bool forward, int m, Span<FloatComplex> data)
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

        // Compute the FFT. The twiddle recurrence is carried in double precision (see the remarks).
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
}
