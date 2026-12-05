using System;
using System.Runtime.InteropServices;
using CodeBrix.Audio.Engine.Dsp;

namespace CodeBrix.Audio.Dsp; //was previously: NAudio.Dsp;

/// <summary>
/// Summary description for FastFourierTransform.
/// </summary>
public static class FastFourierTransform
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
    /// <remarks>
    /// The transform itself lives in the bundled CodeBrix.Audio.Engine, where the shared partitioned
    /// convolution uses it too, so the family has one FFT; this method hands the span straight to it
    /// (same layout, no copy). Its twiddle factors are computed in double precision, so the transform
    /// is accurate to single precision at every size (earlier versions used a single-precision
    /// recurrence that made large transforms inaccurate - an 8192-point transform's largest false peak
    /// was -42 dB).
    /// </remarks>
    public static void FFT(bool forward, int m, Span<Complex> data)
    {
        RadixTwoFft.Transform(forward, m, MemoryMarshal.Cast<Complex, FloatComplex>(data));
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
