using System;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>Small numeric helpers shared by the spatial code.</summary>
internal static class SpatialDsp
{
    /// <summary>
    /// A tiny constant (-400 dB) added to the input of every recursive filter so that its state
    /// never decays into subnormal numbers (which are very slow on most CPUs).
    /// </summary>
    public const float DenormalGuard = 1e-20f;

    /// <summary>Decibels to a linear gain factor.</summary>
    /// <param name="db">Decibels.</param>
    /// <returns>10^(db/20).</returns>
    public static float DbToGain(float db) => MathF.Pow(10f, db / 20f);

    /// <summary>
    /// The fraction of the way a one-pole smoother moves towards its target in one step of
    /// <paramref name="frames"/> samples with time constant <paramref name="seconds"/>.
    /// </summary>
    /// <param name="frames">Samples per step.</param>
    /// <param name="seconds">The time constant; 0 or less means "jump".</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>0 to 1.</returns>
    public static float SmoothingStep(int frames, double seconds, int sampleRate) =>
        seconds <= 0.0 ? 1f : (float)(1.0 - Math.Exp(-frames / (seconds * sampleRate)));

    /// <summary>Replaces NaN, infinities and negatives by zero.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or 0.</returns>
    public static float NonNegative(float value) => value >= 0f && value < float.PositiveInfinity ? value : 0f;
}

/// <summary>One-pole low-pass filter: y += (x - y)(1 - a).</summary>
internal struct OnePoleLowPass
{
    /// <summary>Feedback coefficient (0 = no filtering).</summary>
    public float A;

    private float z;

    /// <summary>The feedback coefficient for a corner frequency: exp(-2 pi fc / fs).</summary>
    /// <param name="cutoffHz">Corner frequency, hertz.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The coefficient.</returns>
    public static float Coefficient(float cutoffHz, int sampleRate) =>
        MathF.Exp(-MathF.Tau * Math.Clamp(cutoffHz, 1f, sampleRate * 0.49f) / sampleRate);

    /// <summary>Filters one sample.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The output.</returns>
    public float Process(float x)
    {
        x += SpatialDsp.DenormalGuard;
        z = x + A * (z - x);
        return z;
    }

    /// <summary>Forgets the history.</summary>
    public void Clear() => z = 0f;
}

/// <summary>The response a <see cref="BiquadSection"/> is designed for.</summary>
internal enum BiquadKind
{
    /// <summary>Peaking equaliser (gain in dB at the centre).</summary>
    Peak,

    /// <summary>High shelf (gain in dB above the corner; shelf slope 1).</summary>
    HighShelf,
}

/// <summary>A biquad's five normalised coefficients.</summary>
internal readonly record struct BiquadCoefficients(float B0, float B1, float B2, float A1, float A2)
{
    /// <summary>The coefficients that pass everything unchanged.</summary>
    public static BiquadCoefficients Identity => new BiquadCoefficients(1f, 0f, 0f, 0f, 0f);

    /// <summary>Each coefficient interpolated: from + (to - from) t.</summary>
    /// <param name="from">At t = 0.</param>
    /// <param name="to">At t = 1.</param>
    /// <param name="t">The position.</param>
    /// <returns>The interpolated coefficients.</returns>
    public static BiquadCoefficients Lerp(in BiquadCoefficients from, in BiquadCoefficients to, float t) => new BiquadCoefficients(
        from.B0 + (to.B0 - from.B0) * t,
        from.B1 + (to.B1 - from.B1) * t,
        from.B2 + (to.B2 - from.B2) * t,
        from.A1 + (to.A1 - from.A1) * t,
        from.A2 + (to.A2 - from.A2) * t);

    /// <summary>
    /// Designs a peak or high shelf with Robert Bristow-Johnson's cookbook formulas.
    /// </summary>
    /// <param name="kind">Peak or high shelf.</param>
    /// <param name="gainDb">The gain, dB.</param>
    /// <param name="freqHz">Centre or corner frequency, hertz.</param>
    /// <param name="q">Quality (peaks).</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The coefficients.</returns>
    public static BiquadCoefficients Design(BiquadKind kind, float gainDb, float freqHz, float q, int sampleRate)
    {
        float f = Math.Clamp(freqHz, 10f, sampleRate * 0.45f);
        float w0 = MathF.Tau * f / sampleRate;
        float sn = MathF.Sin(w0);
        float cs = MathF.Cos(w0);
        q = MathF.Max(q, 0.05f);
        float alpha = sn / (2f * q);
        float a = MathF.Pow(10f, gainDb / 40f);
        float b0, b1, b2, a0, a1, a2;
        if (kind == BiquadKind.Peak)
        {
            b0 = 1f + alpha * a;
            b1 = -2f * cs;
            b2 = 1f - alpha * a;
            a0 = 1f + alpha / a;
            a1 = -2f * cs;
            a2 = 1f - alpha / a;
        }
        else
        {
            float shelfAlpha = sn / 2f * 1.41421356237309504880168872420969808f;
            float sq = 2f * MathF.Sqrt(a) * shelfAlpha;
            b0 = a * ((a + 1f) + (a - 1f) * cs + sq);
            b1 = -2f * a * ((a - 1f) + (a + 1f) * cs);
            b2 = a * ((a + 1f) + (a - 1f) * cs - sq);
            a0 = (a + 1f) - (a - 1f) * cs + sq;
            a1 = 2f * ((a - 1f) - (a + 1f) * cs);
            a2 = (a + 1f) - (a - 1f) * cs - sq;
        }
        float inv = 1f / a0;
        return new BiquadCoefficients(b0 * inv, b1 * inv, b2 * inv, a1 * inv, a2 * inv);
    }
}

/// <summary>Second-order filter section, transposed direct form II.</summary>
internal struct BiquadSection
{
    private float b0, b1, b2, a1, a2, z1, z2;

    /// <summary>Sets the coefficients, keeping the state.</summary>
    /// <param name="c">The coefficients.</param>
    public void SetCoefficients(in BiquadCoefficients c)
    {
        b0 = c.B0;
        b1 = c.B1;
        b2 = c.B2;
        a1 = c.A1;
        a2 = c.A2;
    }

    /// <summary>Filters one sample.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The output.</returns>
    public float Process(float x)
    {
        x += SpatialDsp.DenormalGuard;
        float y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }

    /// <summary>Forgets the history.</summary>
    public void Clear()
    {
        z1 = 0f;
        z2 = 0f;
    }
}

/// <summary>A first-order filter section y = b0 x + b1 x[-1] - a1 y[-1].</summary>
internal struct FirstOrderSection
{
    /// <summary>Feed-forward coefficient of the current input.</summary>
    public float B0;

    /// <summary>Feed-forward coefficient of the previous input.</summary>
    public float B1;

    /// <summary>Feedback coefficient.</summary>
    public float A1;

    private float x1;
    private float y1;

    /// <summary>Filters one sample.</summary>
    /// <param name="x">The input.</param>
    /// <returns>The output.</returns>
    public float Process(float x)
    {
        x += SpatialDsp.DenormalGuard;
        float y = B0 * x + B1 * x1 - A1 * y1;
        x1 = x;
        y1 = y;
        return y;
    }

    /// <summary>Forgets the history.</summary>
    public void Clear()
    {
        x1 = 0f;
        y1 = 0f;
    }
}
