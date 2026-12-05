using System;

namespace CodeBrix.Audio.Sofa.Internal.Rendering;

/// <summary>
/// A Kaiser-windowed sinc, <c>g(v) = sinc(v) * I0(beta * sqrt(1 - (v/Z)^2)) / I0(beta)</c> for
/// <c>|v| &lt;= Z</c> (zero outside), tabulated finely and read with linear interpolation. The
/// table is exact at every integer <c>v</c> (1 at zero, 0 elsewhere), so a kernel read at a
/// whole-sample offset is a unit impulse. Immutable; shared freely between threads.
/// </summary>
internal sealed class WindowedSinc
{
    private readonly double[] _table;
    private readonly int _resolution;

    /// <summary>Builds the table.</summary>
    /// <param name="zeroCrossings">Z: the half-width in zero crossings of the sinc.</param>
    /// <param name="beta">The Kaiser window's shape parameter.</param>
    /// <param name="resolution">Table points per zero crossing.</param>
    internal WindowedSinc(int zeroCrossings, double beta, int resolution)
    {
        ZeroCrossings = zeroCrossings;
        _resolution = resolution;
        int count = zeroCrossings * resolution + 2;
        _table = new double[count];
        double i0Beta = BesselI0(beta);
        for (int i = 0; i < count; i++)
        {
            double v = i / (double)resolution;
            if (v >= zeroCrossings)
            {
                _table[i] = 0.0;
                continue;
            }
            if (i % resolution == 0)
            {
                _table[i] = i == 0 ? 1.0 : 0.0;
                continue;
            }
            double ratio = v / zeroCrossings;
            double window = BesselI0(beta * Math.Sqrt(1.0 - ratio * ratio)) / i0Beta;
            double x = Math.PI * v;
            _table[i] = Math.Sin(x) / x * window;
        }
    }

    /// <summary>The half-width in zero crossings.</summary>
    internal int ZeroCrossings { get; }

    /// <summary>The value at <paramref name="v"/> (zero crossings; either sign).</summary>
    internal double Evaluate(double v)
    {
        v = Math.Abs(v);
        if (v >= ZeroCrossings)
        {
            return 0.0;
        }
        double position = v * _resolution;
        int index = (int)position;
        double fraction = position - index;
        return _table[index] + (_table[index + 1] - _table[index]) * fraction;
    }

    /// <summary>The modified Bessel function of the first kind, order zero (power series).</summary>
    internal static double BesselI0(double x)
    {
        double sum = 1.0;
        double term = 1.0;
        double quarter = x * x / 4.0;
        for (int k = 1; k < 200; k++)
        {
            term *= quarter / ((double)k * k);
            sum += term;
            if (term < sum * 1e-17)
            {
                break;
            }
        }
        return sum;
    }
}
