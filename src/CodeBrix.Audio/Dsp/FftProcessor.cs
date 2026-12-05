using System;
using System.Runtime.InteropServices;
using CodeBrix.Audio.Engine.Dsp;

namespace CodeBrix.Audio.Dsp; //was previously: NAudio.Dsp;

/// <summary>
/// Window function to apply to time-domain samples before a forward real FFT.
/// </summary>
public enum FftWindowType
{
    /// <summary>No window (rectangular).</summary>
    None,
    /// <summary>Hann window — good general-purpose choice for spectrum analysis.</summary>
    Hann,
    /// <summary>Hamming window — classic analysis window with slightly better side-lobe suppression than Hann.</summary>
    Hamming,
    /// <summary>Blackman-Harris 4-term window — best side-lobe rejection but wider main lobe.</summary>
    BlackmanHarris
}

/// <summary>
/// A reusable FFT processor specialised for fixed-size real-input audio work. Compared to
/// calling <see cref="FastFourierTransform.FFT(bool, int, Complex[])"/> directly, this class:
/// <list type="bullet">
///   <item>Uses an N/2-point complex FFT plus an unpack pass to compute an N-point real FFT,
///     returning an <c>N/2 + 1</c>-bin half-spectrum. Roughly half the work of the full
///     complex FFT for the same N.</item>
///   <item>Precomputes the window coefficients (if configured) so the time-domain window is
///     applied with one multiply per sample instead of a fresh <c>cos</c> evaluation.</item>
///   <item>Exposes <see cref="Span{T}"/> APIs so callers can pass stack-allocated or
///     pooled buffers.</item>
/// </list>
/// </summary>
/// <remarks>
/// Scaling matches <see cref="FastFourierTransform.FFT(bool, int, Complex[])"/>:
/// <see cref="RealForward"/> applies a <c>1/N</c> scale (so a DC signal of magnitude 1
/// yields <c>spectrum[0].Real = 1</c>). <see cref="RealInverse"/> is un-scaled, so
/// <c>RealInverse(RealForward(x))</c> recovers <c>x</c>.
/// </remarks>
public sealed class FftProcessor
{
    private readonly int fftSize;
    private readonly int halfSize;
    private readonly int mHalf;                 // log2(halfSize) — the m parameter for the inner N/2-point FFT
    private readonly RealFft core;              // the transform itself, shared with the Engine's convolution

    /// <summary>
    /// Creates an FFT processor for a fixed power-of-two size, optionally baking in a
    /// time-domain window.
    /// </summary>
    /// <param name="fftSize">FFT size in samples. Must be a power of two and at least 2.</param>
    /// <param name="window">Window function applied to input samples by <see cref="RealForward"/>.
    /// Use <see cref="FftWindowType.None"/> to skip windowing.</param>
    public FftProcessor(int fftSize, FftWindowType window = FftWindowType.None)
    {
        if (fftSize < 2 || (fftSize & (fftSize - 1)) != 0)
            throw new ArgumentException("FftSize must be a power of two and at least 2.", nameof(fftSize));

        this.fftSize = fftSize;
        halfSize = fftSize / 2;
        mHalf = Log2(halfSize);

        float[] windowTable = null;
        if (window != FftWindowType.None)
        {
            windowTable = new float[fftSize];
            for (int i = 0; i < fftSize; i++)
            {
                windowTable[i] = window switch
                {
                    FftWindowType.Hann => (float)FastFourierTransform.HannWindow(i, fftSize),
                    FftWindowType.Hamming => (float)FastFourierTransform.HammingWindow(i, fftSize),
                    FftWindowType.BlackmanHarris => (float)FastFourierTransform.BlackmanHarrisWindow(i, fftSize),
                    _ => 1f
                };
            }
        }

        core = new RealFft(fftSize, windowTable);
    }

    /// <summary>FFT size in samples (time-domain length).</summary>
    public int FftSize => fftSize;

    /// <summary>Length of the complex half-spectrum produced by <see cref="RealForward"/>: <c>FftSize/2 + 1</c>.</summary>
    public int SpectrumLength => halfSize + 1;

    /// <summary>
    /// Forward real FFT. Applies the configured window (if any), then computes the complex
    /// spectrum for positive frequencies <c>k = 0 .. N/2</c>. Negative frequencies are the
    /// complex conjugate of the positive ones and are not emitted.
    /// </summary>
    /// <param name="samples">Time-domain samples. Must be <see cref="FftSize"/> long.</param>
    /// <param name="spectrum">Output complex half-spectrum. Must be <see cref="SpectrumLength"/> long.
    /// <c>spectrum[0].Imaginary</c> and <c>spectrum[FftSize/2].Imaginary</c> are both zero by construction.</param>
    public void RealForward(ReadOnlySpan<float> samples, Span<Complex> spectrum)
    {
        if (samples.Length != fftSize)
            throw new ArgumentException($"samples must be length {fftSize}", nameof(samples));
        if (spectrum.Length != halfSize + 1)
            throw new ArgumentException($"spectrum must be length {halfSize + 1}", nameof(spectrum));

        core.Forward(samples, MemoryMarshal.Cast<Complex, FloatComplex>(spectrum));
    }

    /// <summary>
    /// Inverse real FFT. Given the complex half-spectrum (<see cref="SpectrumLength"/> bins)
    /// produced by <see cref="RealForward"/>, reconstructs the <see cref="FftSize"/> time-domain
    /// samples. No window is applied on the inverse path — if the consumer applied a window on
    /// the forward path they must undo it themselves.
    /// </summary>
    /// <param name="spectrum">Complex half-spectrum. Must be <see cref="SpectrumLength"/> long.</param>
    /// <param name="samples">Output time-domain samples. Must be <see cref="FftSize"/> long.</param>
    public void RealInverse(ReadOnlySpan<Complex> spectrum, Span<float> samples)
    {
        if (spectrum.Length != halfSize + 1)
            throw new ArgumentException($"spectrum must be length {halfSize + 1}", nameof(spectrum));
        if (samples.Length != fftSize)
            throw new ArgumentException($"samples must be length {fftSize}", nameof(samples));

        core.Inverse(MemoryMarshal.Cast<Complex, FloatComplex>(spectrum), samples);
    }

    /// <summary>
    /// In-place complex forward FFT. Thin forwarder to
    /// <see cref="FastFourierTransform.FFT(bool, int, Span{Complex})"/> for consumers that hold
    /// an <see cref="FftProcessor"/> instance and want symmetrical method names.
    /// </summary>
    public void ComplexForward(Span<Complex> data)
    {
        if (data.Length != fftSize)
            throw new ArgumentException($"data must be length {fftSize}", nameof(data));
        FastFourierTransform.FFT(true, mHalf + 1, data);
    }

    /// <summary>
    /// In-place complex inverse FFT. Thin forwarder to
    /// <see cref="FastFourierTransform.FFT(bool, int, Span{Complex})"/>.
    /// </summary>
    public void ComplexInverse(Span<Complex> data)
    {
        if (data.Length != fftSize)
            throw new ArgumentException($"data must be length {fftSize}", nameof(data));
        FastFourierTransform.FFT(false, mHalf + 1, data);
    }

    private static int Log2(int value)
    {
        int log = 0;
        while (value > 1) { value >>= 1; log++; }
        return log;
    }
}
