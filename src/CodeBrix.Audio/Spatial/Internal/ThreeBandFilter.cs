namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// Splits a signal into three complementary bands with two one-pole low-passes and weights each
/// band: <c>y = gLow·L + gMid·(LP2 - L) + gHigh·(x - LP2)</c>, where <c>L</c> is the low-pass at
/// the low crossover and <c>LP2</c> the one at the high crossover. The three bands always sum to
/// the input, so equal gains of 1 pass the signal (to rounding) and equal gains g scale it by g.
/// </summary>
/// <remarks>
/// It is the one filter behind air absorption, directivity dulling and occlusion transmission:
/// their band gains multiply and are applied together, gliding per sample.
/// </remarks>
internal struct ThreeBandFilter
{
    private OnePoleLowPass low;
    private OnePoleLowPass high;

    /// <summary>Sets the crossover frequencies.</summary>
    /// <param name="lowHz">Between the low and mid bands.</param>
    /// <param name="highHz">Between the mid and high bands.</param>
    /// <param name="sampleRate">The sample rate.</param>
    public void Configure(float lowHz, float highHz, int sampleRate)
    {
        low.A = OnePoleLowPass.Coefficient(lowHz, sampleRate);
        high.A = OnePoleLowPass.Coefficient(highHz, sampleRate);
    }

    /// <summary>Filters one sample with the given band gains.</summary>
    /// <param name="x">The input.</param>
    /// <param name="gainLow">Low band gain.</param>
    /// <param name="gainMid">Mid band gain.</param>
    /// <param name="gainHigh">High band gain.</param>
    /// <returns>The output.</returns>
    public float Process(float x, float gainLow, float gainMid, float gainHigh)
    {
        float l = low.Process(x);
        float lm = high.Process(x);
        return gainLow * l + gainMid * (lm - l) + gainHigh * (x - lm);
    }

    /// <summary>Forgets the history.</summary>
    public void Clear()
    {
        low.Clear();
        high.Clear();
    }
}
