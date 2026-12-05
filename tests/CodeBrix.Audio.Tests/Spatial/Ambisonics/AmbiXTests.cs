using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Ambisonics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Ambisonics;

/// <summary>The AmbiX conventions (ACN order, SN3D normalisation) and the axis mapping, pinned.</summary>
public class AmbiXTests
{
    private static float[] Encode(Vector3 libraryDirection, int order = 3)
    {
        var c = new float[AmbiX.ChannelCount(order)];
        AmbiX.Encode(libraryDirection, order, c);
        return c;
    }

    [Fact]
    public void straight_ahead_has_the_published_SN3D_values_in_ACN_order()
    {
        //Act: library -Z is AmbiX +X (front)
        var c = Encode(new Vector3(0f, 0f, -1f));

        //Assert: W Y Z X V T R S U Q O M K L N P
        var expected = new[]
        {
            1f, 0f, 0f, 1f,
            0f, 0f, -0.5f, 0f, MathF.Sqrt(3f) / 2f,
            0f, 0f, 0f, 0f, -MathF.Sqrt(3f / 8f), 0f, MathF.Sqrt(5f / 8f),
        };
        for (int i = 0; i < 16; i++)
        {
            c[i].Should().BeApproximately(expected[i], 1e-6f, $"ACN {i}");
        }
    }

    [Fact]
    public void the_left_is_AmbiX_plus_Y_and_up_is_plus_Z()
    {
        //Act
        var left = Encode(new Vector3(-1f, 0f, 0f));
        var up = Encode(new Vector3(0f, 1f, 0f));

        //Assert
        left[1].Should().BeApproximately(1f, 1e-6f);  // Y
        left[3].Should().BeApproximately(0f, 1e-6f);  // X
        left[8].Should().BeApproximately(-MathF.Sqrt(3f) / 2f, 1e-6f); // U = (√3/2)(x² - y²)
        left[9].Should().BeApproximately(-MathF.Sqrt(5f / 8f), 1e-6f); // Q = √(5/8) y (3x² - y²)
        left[11].Should().BeApproximately(-MathF.Sqrt(3f / 8f), 1e-6f); // M = √(3/8) y (5z² - 1)
        up[2].Should().BeApproximately(1f, 1e-6f);    // Z
        up[6].Should().BeApproximately(1f, 1e-6f);    // R
        up[12].Should().BeApproximately(1f, 1e-6f);   // K
        up[1].Should().BeApproximately(0f, 1e-6f);
        AmbiX.ToAmbisonicFrame(new Vector3(1f, 2f, 3f)).Should().Be(new Vector3(-3f, -1f, 2f));
        AmbiX.FromAmbisonicFrame(AmbiX.ToAmbisonicFrame(new Vector3(1f, 2f, 3f))).Should().Be(new Vector3(1f, 2f, 3f));
    }

    [Fact]
    public void every_coefficient_matches_the_general_SN3D_formula()
    {
        //Arrange
        var random = new Random(7);
        for (int trial = 0; trial < 500; trial++)
        {
            var d = Vector3.Normalize(new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f));

            //Act
            var c = Encode(d);

            //Assert
            var a = AmbiX.ToAmbisonicFrame(d);
            double azimuth = Math.Atan2(a.Y, a.X);
            double elevation = Math.Asin(Math.Clamp(a.Z, -1f, 1f));
            for (int n = 0; n <= 3; n++)
            {
                for (int m = -n; m <= n; m++)
                {
                    double expected = Sn3d(n, m, azimuth, elevation);
                    c[AmbiX.AcnChannel(n, m)].Should().BeApproximately((float)expected, 2e-6f, $"n={n} m={m}");
                }
            }
        }
    }

    [Fact]
    public void no_SN3D_component_exceeds_the_omnidirectional_one()
    {
        var random = new Random(8);
        for (int trial = 0; trial < 2000; trial++)
        {
            var d = new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f);
            Encode(d).Should().OnlyContain(v => MathF.Abs(v) <= 1f + 1e-6f);
        }
    }

    [Fact]
    public void the_channel_helpers_follow_ACN()
    {
        //Assert
        AmbiX.ChannelCount(1).Should().Be(4);
        AmbiX.ChannelCount(3).Should().Be(16);
        AmbiX.OrderForChannelCount(9).Should().Be(2);
        AmbiX.OrderForChannelCount(6).Should().Be(-1);
        AmbiX.AcnChannel(1, -1).Should().Be(1);
        AmbiX.AcnChannel(2, 2).Should().Be(8);
        AmbiX.DegreeOfChannel(15).Should().Be(3);
        AmbiX.DegreeOfChannel(3).Should().Be(1);
        Action badOrder = () => AmbiX.ChannelCount(4);
        badOrder.Should().Throw<ArgumentOutOfRangeException>();
    }

    // The textbook definition: N(n,|m|) P(n,|m|)(sin elevation) × cos(m az) for m ≥ 0, sin(|m| az) for m < 0;
    // N = sqrt((2 - δ(m,0)) (n-|m|)! / (n+|m|)!); P without the Condon-Shortley phase.
    private static double Sn3d(int n, int m, double azimuth, double elevation)
    {
        int am = Math.Abs(m);
        double norm = Math.Sqrt((am == 0 ? 1.0 : 2.0) * Factorial(n - am) / Factorial(n + am));
        double p = AssociatedLegendre(n, am, Math.Sin(elevation));
        return norm * p * (m >= 0 ? Math.Cos(am * azimuth) : Math.Sin(am * azimuth));
    }

    private static double AssociatedLegendre(int n, int m, double x)
    {
        double pmm = 1.0;
        double s = Math.Sqrt(Math.Max(0.0, 1.0 - x * x));
        for (int i = 1; i <= m; i++)
        {
            pmm *= (2 * i - 1) * s;
        }
        if (n == m)
        {
            return pmm;
        }
        double pm1 = x * (2 * m + 1) * pmm;
        if (n == m + 1)
        {
            return pm1;
        }
        double pn = 0.0;
        for (int k = m + 2; k <= n; k++)
        {
            pn = ((2 * k - 1) * x * pm1 - (k + m - 1) * pmm) / (k - m);
            pmm = pm1;
            pm1 = pn;
        }
        return pn;
    }

    private static double Factorial(int k)
    {
        double f = 1.0;
        for (int i = 2; i <= k; i++)
        {
            f *= i;
        }
        return f;
    }
}
