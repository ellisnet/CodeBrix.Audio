using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Tests.Fixtures;

/// <summary>
/// A head-like synthetic HRIR set for the renderer tests: every response is a band-limited pulse
/// whose arrival time and level depend on how far the source is to the side (the near ear earlier
/// and louder), measured on a grid of azimuths at a few elevations, plus straight up and down.
/// Generated in memory; nothing is stored.
/// </summary>
internal static class SyntheticHead
{
    /// <summary>The arrival time of a source straight ahead, samples.</summary>
    internal const double BaseDelay = 20.0;

    /// <summary>The largest interaural half-difference, samples (at 90 degrees).</summary>
    internal const double HalfItd = 6.0;

    /// <summary>The grid's source positions: azimuths every <paramref name="azimuthStep"/> degrees at elevations 0, +/-30, +/-60, plus the poles.</summary>
    internal static (double Azimuth, double Elevation, double Radius)[] Grid(double azimuthStep, double radius = 1.5, bool elevations = true)
    {
        List<(double, double, double)> list = new List<(double, double, double)>();
        double[] rings = elevations ? new[] { 0.0, 30.0, -30.0, 60.0, -60.0 } : new[] { 0.0 };
        foreach (double elevation in rings)
        {
            for (double azimuth = 0; azimuth < 360 - 1e-9; azimuth += azimuthStep)
            {
                list.Add((azimuth, elevation, radius));
            }
        }
        if (elevations)
        {
            list.Add((0, 90, radius));
            list.Add((0, -90, radius));
        }
        return list.ToArray();
    }

    /// <summary>The lateral position of a source: +1 fully left (SOFA azimuth 90), -1 fully right.</summary>
    internal static double Lateral(double azimuth, double elevation) =>
        Math.Sin(azimuth * Math.PI / 180.0) * Math.Cos(elevation * Math.PI / 180.0);

    /// <summary>A Hann-windowed sinc pulse centred at <paramref name="centre"/>, band-limited to 0.45 of the rate.</summary>
    internal static double Pulse(double k, double centre)
    {
        double u = k - centre;
        if (Math.Abs(u) >= 12.0)
        {
            return 0.0;
        }
        double window = 0.5 + 0.5 * Math.Cos(Math.PI * u / 12.0);
        double x = 0.9 * Math.PI * u;
        double sinc = Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(x) / x;
        return 0.9 * sinc * window;
    }

    /// <summary>The fixture: the near ear earlier (by up to 2 x HalfItd) and up to 9.5 dB louder.</summary>
    internal static SofaFixture Fixture(double azimuthStep = 10.0, double rate = 48000, int samples = 64, double radius = 1.5, bool elevations = true)
    {
        (double Azimuth, double Elevation, double Radius)[] sources = Grid(azimuthStep, radius, elevations);
        return new SofaFixture
        {
            Sources = sources,
            SamplingRate = rate,
            Samples = samples,
            OmitDelay = true,
            IrFunction = (m, r, k) => Value(sources[m].Azimuth, sources[m].Elevation, r, k),
        };
    }

    internal static double Value(double azimuth, double elevation, int receiver, int k)
    {
        double lateral = Lateral(azimuth, elevation);
        double side = receiver == SofaFile.LeftReceiver ? lateral : -lateral;
        double delay = BaseDelay - HalfItd * side;
        double gain = 1.0 + 0.5 * side;
        return gain * Pulse(k, delay);
    }
}
