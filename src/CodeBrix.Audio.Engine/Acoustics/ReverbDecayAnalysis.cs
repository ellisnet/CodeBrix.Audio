namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// Measures decay times from impulse responses the standard way: band-filter the response, integrate
/// its energy backwards (Schroeder's energy decay curve), fit a straight line to the curve between -5
/// and -25 dB (or -5 and -15 dB when the response does not fall that far) and extend it to 60 dB. Used
/// to give a hybrid location's parametric tail the decay of its impulse response, and by the tests.
/// </summary>
internal static class ReverbDecayAnalysis
{
    /// <summary>The band centres a location's decay times are measured at: half the low crossover, their geometric middle, twice the high crossover.</summary>
    public static (float Low, float Mid, float High) BandCentres(float lowCrossoverHz, float highCrossoverHz, int sampleRate) =>
        (lowCrossoverHz / 2f, MathF.Sqrt(lowCrossoverHz * highCrossoverHz), MathF.Min(2f * highCrossoverHz, 0.42f * sampleRate));

    /// <summary>The decay time per band of a response.</summary>
    public static AcousticBands DecayTimes(float[] response, int sampleRate, float lowCrossoverHz = 500f, float highCrossoverHz = 4000f)
    {
        var (low, mid, high) = BandCentres(lowCrossoverHz, highCrossoverHz, sampleRate);
        return new AcousticBands(
            DecayTime(BandPass(response, low, sampleRate), sampleRate),
            DecayTime(BandPass(response, mid, sampleRate), sampleRate),
            DecayTime(BandPass(response, high, sampleRate), sampleRate));
    }

    /// <summary>The broadband decay time of a response, seconds (NaN when it does not decay 15 dB).</summary>
    public static float DecayTime(float[] response, int sampleRate)
    {
        var curve = EnergyDecayCurve(response);
        var fit = Fit(curve, sampleRate, -5.0, -25.0) ?? Fit(curve, sampleRate, -5.0, -15.0);
        return fit is { } slope && slope < 0 ? (float)(-60.0 / slope) : float.NaN;
    }

    /// <summary>Schroeder's backward-integrated energy, in dB relative to the total.</summary>
    public static double[] EnergyDecayCurve(float[] response)
    {
        var curve = new double[response.Length];
        double sum = 0;
        for (var i = response.Length - 1; i >= 0; i--)
        {
            sum += (double)response[i] * response[i];
            curve[i] = sum;
        }

        var total = Math.Max(curve.Length > 0 ? curve[0] : 0, 1e-300);
        for (var i = 0; i < curve.Length; i++)
        {
            curve[i] = 10.0 * Math.Log10(Math.Max(curve[i] / total, 1e-30));
        }

        return curve;
    }

    /// <summary>A band of a signal about two-thirds of an octave wide: two cascaded constant-peak band-passes, Q 2.</summary>
    public static float[] BandPass(float[] signal, float centreHz, int sampleRate)
    {
        var first = ReverbBiquad.BandPass(centreHz, 2f, sampleRate);
        var second = ReverbBiquad.BandPass(centreHz, 2f, sampleRate);
        var output = new float[signal.Length];
        for (var i = 0; i < signal.Length; i++)
        {
            output[i] = second.Process(first.Process(signal[i]));
        }

        return output;
    }

    // Least-squares slope in dB a second of the curve between two levels; null when it never gets there.
    private static double? Fit(double[] curve, int sampleRate, double upper, double lower)
    {
        int start = -1, end = -1;
        for (var i = 0; i < curve.Length; i++)
        {
            if (start < 0 && curve[i] <= upper)
            {
                start = i;
            }

            if (curve[i] <= lower)
            {
                end = i;
                break;
            }
        }

        if (start < 0 || end <= start + 4)
        {
            return null;
        }

        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        var n = end - start + 1;
        for (var i = start; i <= end; i++)
        {
            var x = (double)i / sampleRate;
            sx += x;
            sy += curve[i];
            sxx += x * x;
            sxy += x * curve[i];
        }

        return (n * sxy - sx * sy) / (n * sxx - sx * sx);
    }
}
