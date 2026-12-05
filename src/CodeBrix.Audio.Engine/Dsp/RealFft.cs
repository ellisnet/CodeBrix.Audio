namespace CodeBrix.Audio.Engine.Dsp; //was previously: NAudio.Dsp;

/// <summary>
/// The fixed-size real-input FFT behind CodeBrix.Audio's public <c>FftProcessor</c>, and the transform
/// the shared partitioned convolution runs on: an N/2-point complex FFT (<see cref="RadixTwoFft"/>) plus
/// an unpack pass, giving an N/2 + 1 bin half-spectrum.
/// </summary>
/// <remarks>
/// Moved here verbatim from CodeBrix.Audio's <c>Dsp/FftProcessor.cs</c> when the reverb and the
/// convolution became one shared implementation in the Engine. The public type keeps its argument
/// checks and its window functions and hands the window table in; this class trusts its callers (the
/// sizes are always its own). Same bits as before the move - FftProcessorFrozenCopyTests fences it.
/// Scaling: <see cref="Forward"/> applies 1/N, <see cref="Inverse"/> is un-scaled.
/// </remarks>
internal sealed class RealFft
{
    private readonly int fftSize;
    private readonly int halfSize;
    private readonly int mHalf;                 // log2(halfSize) — the m parameter for the inner N/2-point FFT
    private readonly float[]? windowTable;      // null if no window
    private readonly float[] realTwiddleCos;    // cos(-2πk/N) for k = 0..halfSize
    private readonly float[] realTwiddleSin;    // sin(-2πk/N) for k = 0..halfSize
    private readonly FloatComplex[] halfSpectrum;    // reusable scratch for the N/2-point complex FFT

    /// <summary>Creates a transform for a power-of-two size of at least 2.</summary>
    /// <param name="fftSize">The size in samples. The caller has checked it.</param>
    /// <param name="windowTable">A window applied by <see cref="Forward"/>, <paramref name="fftSize"/> long, or null.</param>
    public RealFft(int fftSize, float[]? windowTable = null)
    {
        this.fftSize = fftSize;
        halfSize = fftSize / 2;
        mHalf = Log2(halfSize);
        this.windowTable = windowTable;

        realTwiddleCos = new float[halfSize + 1];
        realTwiddleSin = new float[halfSize + 1];
        for (int k = 0; k <= halfSize; k++)
        {
            double angle = -2.0 * Math.PI * k / fftSize;
            realTwiddleCos[k] = (float)Math.Cos(angle);
            realTwiddleSin[k] = (float)Math.Sin(angle);
        }

        halfSpectrum = new FloatComplex[halfSize];
    }

    /// <summary>The size in samples.</summary>
    public int FftSize => fftSize;

    /// <summary>The half-spectrum length, <c>FftSize / 2 + 1</c>.</summary>
    public int SpectrumLength => halfSize + 1;

    /// <summary>The base-2 logarithm of half the size.</summary>
    public int HalfSizeLog2 => mHalf;

    /// <summary>
    /// Forward real FFT, 1/N scaled, window applied if one was given. <paramref name="samples"/> is
    /// <see cref="FftSize"/> long, <paramref name="spectrum"/> <see cref="SpectrumLength"/>.
    /// </summary>
    public void Forward(ReadOnlySpan<float> samples, Span<FloatComplex> spectrum)
    {
        // Pack even-indexed samples into the real part and odd-indexed samples into the imaginary
        // part of an N/2-point complex sequence, optionally applying the window at the same time.
        if (windowTable != null)
        {
            var win = windowTable;
            for (int i = 0; i < halfSize; i++)
            {
                int e = 2 * i;
                halfSpectrum[i].X = samples[e] * win[e];
                halfSpectrum[i].Y = samples[e + 1] * win[e + 1];
            }
        }
        else
        {
            for (int i = 0; i < halfSize; i++)
            {
                halfSpectrum[i].X = samples[2 * i];
                halfSpectrum[i].Y = samples[2 * i + 1];
            }
        }

        // N/2-point complex forward FFT. The existing FFT applies a 1/(N/2) scale, i.e. 2/N —
        // we compensate with a 0.5 multiplier in the unpack pass so the final output matches
        // the 1/N scaling of the full-size FastFourierTransform.FFT.
        RadixTwoFft.Transform(true, mHalf, halfSpectrum);

        // Unpack the N/2-point complex FFT of the packed sequence into the N-point real FFT result.
        // DC and Nyquist are derived from halfSpectrum[0], whose real part holds Y[0] (FFT of
        // even samples) and imaginary part holds Z[0] (FFT of odd samples), both already scaled
        // by the inner FFT's 2/N normalisation. The extra 0.5 multiplier brings the total to
        // 1/N so the output matches FastFourierTransform.FFT's scaling convention.
        spectrum[0].X = (halfSpectrum[0].X + halfSpectrum[0].Y) * 0.5f;
        spectrum[0].Y = 0f;
        spectrum[halfSize].X = (halfSpectrum[0].X - halfSpectrum[0].Y) * 0.5f;
        spectrum[halfSize].Y = 0f;

        // For k = 1..N/2-1: combine halfSpectrum[k] with halfSpectrum[N/2-k] using the real-FFT
        // trick. Derivation: if Y = FFT of evens, Z = FFT of odds, then X[k] = Y[k] + W^k * Z[k]
        // where W = e^(-j 2π/N). Recovering Y and Z from halfSpectrum (which is FFT(y + jz))
        // gives the formulas below.
        for (int k = 1; k < halfSize; k++)
        {
            float a = halfSpectrum[k].X;
            float b = halfSpectrum[k].Y;
            float c = halfSpectrum[halfSize - k].X;
            float d = halfSpectrum[halfSize - k].Y;

            // Y[k] = (halfSpectrum[k] + halfSpectrum[N/2-k]*) / 2  →  FFT of even samples
            float yR = (a + c) * 0.5f;
            float yI = (b - d) * 0.5f;

            // Z[k] = -j * (halfSpectrum[k] - halfSpectrum[N/2-k]*) / 2  →  FFT of odd samples
            float zR = (b + d) * 0.5f;
            float zI = (c - a) * 0.5f;

            // Apply twiddle W^k = cos - j sin (forward FFT sign convention)
            float tc = realTwiddleCos[k];
            float ts = realTwiddleSin[k];
            // (zR + j zI) * (tc + j ts) where ts is already negative (sin of a negative angle).
            float zTwR = zR * tc - zI * ts;
            float zTwI = zR * ts + zI * tc;

            // X[k] = Y[k] + W^k * Z[k], multiplied by an additional 0.5 to match the 1/N
            // normalisation convention of FastFourierTransform.FFT.
            spectrum[k].X = (yR + zTwR) * 0.5f;
            spectrum[k].Y = (yI + zTwI) * 0.5f;
        }
    }

    /// <summary>
    /// Inverse real FFT, un-scaled, no window. <paramref name="spectrum"/> is
    /// <see cref="SpectrumLength"/> long, <paramref name="samples"/> <see cref="FftSize"/>.
    /// </summary>
    public void Inverse(ReadOnlySpan<FloatComplex> spectrum, Span<float> samples)
    {
        // Invert the unpack pass: from the full N-bin real FFT result, derive the N/2-point
        // complex FFT of the packed sequence, then do an N/2-point inverse complex FFT, then
        // unpack the real/imag interleave back into sequential real samples.

        // Pack halfSpectrum[0] from X[0] and X[N/2]
        halfSpectrum[0].X = spectrum[0].X + spectrum[halfSize].X;
        halfSpectrum[0].Y = spectrum[0].X - spectrum[halfSize].X;

        for (int k = 1; k < halfSize; k++)
        {
            float xR = spectrum[k].X;
            float xI = spectrum[k].Y;
            float xRsym = spectrum[halfSize - k].X;
            float xIsym = spectrum[halfSize - k].Y;

            // Y[k] = (X[k] + X[N/2-k]*)
            float yR = xR + xRsym;
            float yI = xI - xIsym;

            // Z[k] * W^k = (X[k] - X[N/2-k]*)
            // Multiply by W^-k (conjugate of the forward twiddle) to recover Z[k]
            float tc = realTwiddleCos[k];
            float ts = realTwiddleSin[k];
            float dR = xR - xRsym;
            float dI = xI + xIsym;
            // Z[k] = (dR + j dI) * conj(W^k) = (dR + j dI) * (tc - j ts)
            //      = (dR*tc + dI*ts) + j(dI*tc - dR*ts)
            float zR = dR * tc + dI * ts;
            float zI = dI * tc - dR * ts;

            // halfSpectrum[k] = Y[k] + j * Z[k]
            halfSpectrum[k].X = yR - zI;
            halfSpectrum[k].Y = yI + zR;
        }

        // Inverse N/2-point complex FFT (un-scaled in the existing FastFourierTransform.FFT
        // implementation, which is what we want here).
        RadixTwoFft.Transform(false, mHalf, halfSpectrum);

        // Unpack: even samples from real parts, odd samples from imaginary parts.
        for (int i = 0; i < halfSize; i++)
        {
            samples[2 * i] = halfSpectrum[i].X;
            samples[2 * i + 1] = halfSpectrum[i].Y;
        }
    }

    private static int Log2(int value)
    {
        int log = 0;
        while (value > 1) { value >>= 1; log++; }
        return log;
    }
}
