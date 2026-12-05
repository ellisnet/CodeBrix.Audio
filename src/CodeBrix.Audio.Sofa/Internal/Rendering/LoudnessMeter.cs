using System;
using System.Numerics;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// The loudness gain used for normalisation: the power gain of an impulse response for pink
/// noise heard through a loudness meter's frequency weighting - the K-weighting of broadcast
/// loudness meters (a high shelf of about +4 dB above 2 kHz and a high-pass that is -3 dB near
/// 60 Hz and -13 dB at 20 Hz). It is computed as the weighted mean of <c>|H(f)|^2</c> over
/// frequencies a sixth of an octave apart from 20 Hz to 20 kHz (or to 0.45 times the sampling
/// rate if lower), each weighted by the K-weighting's power response (equal weight per octave
/// before weighting is what pink noise has). 1 means the response leaves the loudness of pink
/// noise unchanged. One meter serves every response of one length and rate; it is immutable
/// and thread-safe.
/// </summary>
internal sealed class LoudnessMeter
{
    internal const double LowHz = 20.0;
    internal const double HighHz = 20000.0;
    internal const int PointsPerOctave = 6;

    // The two K-weighting biquads as loudness meters define them for 48 kHz: a high shelf, then
    // a second-order high-pass. Evaluated as a weighting function of frequency in Hz.
    private static readonly double[] ShelfB = { 1.53512485958697, -2.69169618940638, 1.19839281085285 };
    private static readonly double[] ShelfA = { 1.0, -1.69065929318241, 0.73248077421585 };
    private static readonly double[] HighPassB = { 1.0, -2.0, 1.0 };
    private static readonly double[] HighPassA = { 1.0, -1.99004745483398, 0.99007225036621 };

    private readonly int _length;
    private readonly int _points;
    private readonly double[] _weights;
    private readonly double _weightSum;
    private readonly double[] _cos;
    private readonly double[] _sin;

    internal LoudnessMeter(int length, double sampleRate)
    {
        _length = length;
        double high = Math.Min(HighHz, 0.45 * sampleRate);
        if (high <= LowHz)
        {
            high = LowHz * 1.5;
        }
        double octaves = Math.Log2(high / LowHz);
        _points = Math.Max(2, (int)Math.Floor(octaves * PointsPerOctave) + 1);
        _weights = new double[_points];
        _cos = new double[_points * length];
        _sin = new double[_points * length];
        for (int j = 0; j < _points; j++)
        {
            double f = LowHz * Math.Pow(2.0, j / (double)PointsPerOctave);
            _weights[j] = KWeightingPower(f);
            _weightSum += _weights[j];
            double w = 2.0 * Math.PI * f / sampleRate;
            for (int n = 0; n < length; n++)
            {
                _cos[j * length + n] = Math.Cos(w * n);
                _sin[j * length + n] = Math.Sin(w * n);
            }
        }
    }

    /// <summary>The K-weighting's power response at <paramref name="hertz"/>.</summary>
    internal static double KWeightingPower(double hertz)
    {
        Complex z = Complex.FromPolarCoordinates(1.0, -2.0 * Math.PI * hertz / 48000.0);
        Complex z2 = z * z;
        Complex shelf = (ShelfB[0] + ShelfB[1] * z + ShelfB[2] * z2) / (ShelfA[0] + ShelfA[1] * z + ShelfA[2] * z2);
        Complex highPass = (HighPassB[0] + HighPassB[1] * z + HighPassB[2] * z2) / (HighPassA[0] + HighPassA[1] * z + HighPassA[2] * z2);
        double magnitude = (shelf * highPass).Magnitude;
        return magnitude * magnitude;
    }

    /// <summary>The loudness gain (a power ratio) of <paramref name="ir"/>, which must be the meter's length.</summary>
    internal double Measure(ReadOnlySpan<float> ir)
    {
        if (ir.Length != _length)
        {
            throw new ArgumentException("The impulse response must be the meter's length.", nameof(ir));
        }
        double total = 0.0;
        for (int j = 0; j < _points; j++)
        {
            ReadOnlySpan<double> c = new ReadOnlySpan<double>(_cos, j * _length, _length);
            ReadOnlySpan<double> s = new ReadOnlySpan<double>(_sin, j * _length, _length);
            double re = 0.0;
            double im = 0.0;
            for (int n = 0; n < ir.Length; n++)
            {
                re += ir[n] * c[n];
                im -= ir[n] * s[n];
            }
            total += _weights[j] * (re * re + im * im);
        }
        return total / _weightSum;
    }
}
