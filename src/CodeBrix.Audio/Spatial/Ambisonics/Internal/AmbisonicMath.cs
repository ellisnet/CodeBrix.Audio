using System;
using System.Collections.Generic;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Ambisonics.Internal;

/// <summary>
/// The design maths behind the Ambisonic decoders and the rotation: Legendre polynomials, the max-rE
/// order weights, small dense linear algebra in double precision, and the point sets used as virtual
/// loudspeakers and sampling directions. Control-thread code: it allocates.
/// </summary>
internal static class AmbisonicMath
{
    /// <summary>The Legendre polynomial P_n(x), by the three-term recurrence.</summary>
    public static double Legendre(int n, double x)
    {
        if (n == 0)
        {
            return 1.0;
        }
        double p0 = 1.0, p1 = x;
        for (int k = 2; k <= n; k++)
        {
            double p2 = ((2 * k - 1) * x * p1 - (k - 1) * p0) / k;
            p0 = p1;
            p1 = p2;
        }
        return p1;
    }

    /// <summary>
    /// The max-rE weight of each degree 0..order: P_n(r), where r is the largest zero of P_(order+1) -
    /// the weighting that concentrates a decoded source's energy most tightly round its direction (it
    /// maximises the length of the energy vector).
    /// </summary>
    public static double[] MaxReWeights(int order)
    {
        // The largest zero of P_(N+1), by bisection between the last sign change and 1.
        int degree = order + 1;
        double lo = 0.0, hi = 1.0;
        double step = 1e-3;
        for (double x = 1.0 - step; x > 0.0; x -= step)
        {
            if (Math.Sign(Legendre(degree, x)) != Math.Sign(Legendre(degree, 1.0)))
            {
                lo = x;
                hi = x + step;
                break;
            }
        }
        for (int i = 0; i < 100; i++)
        {
            double mid = 0.5 * (lo + hi);
            if (Math.Sign(Legendre(degree, mid)) == Math.Sign(Legendre(degree, lo)))
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }
        double r = 0.5 * (lo + hi);
        var weights = new double[order + 1];
        for (int n = 0; n <= order; n++)
        {
            weights[n] = Legendre(n, r);
        }
        return weights;
    }

    /// <summary>The weight for every ACN channel of an order: the per-degree weight repeated over each degree's channels.</summary>
    public static double[] ChannelWeights(int order, bool maxRe)
    {
        int count = (order + 1) * (order + 1);
        var weights = new double[count];
        double[] perDegree = maxRe ? MaxReWeights(order) : null;
        for (int acn = 0; acn < count; acn++)
        {
            weights[acn] = maxRe ? perDegree[AmbiX.DegreeOfChannel(acn)] : 1.0;
        }
        return weights;
    }

    /// <summary>Inverts a square matrix (row-major, n×n) by Gauss-Jordan elimination with partial pivoting.</summary>
    public static double[] Invert(double[] a, int n)
    {
        var m = (double[])a.Clone();
        var inv = new double[n * n];
        for (int i = 0; i < n; i++)
        {
            inv[i * n + i] = 1.0;
        }
        for (int col = 0; col < n; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < n; r++)
            {
                if (Math.Abs(m[r * n + col]) > Math.Abs(m[pivot * n + col]))
                {
                    pivot = r;
                }
            }
            if (Math.Abs(m[pivot * n + col]) < 1e-14)
            {
                throw new InvalidOperationException("The matrix is singular.");
            }
            if (pivot != col)
            {
                for (int k = 0; k < n; k++)
                {
                    (m[col * n + k], m[pivot * n + k]) = (m[pivot * n + k], m[col * n + k]);
                    (inv[col * n + k], inv[pivot * n + k]) = (inv[pivot * n + k], inv[col * n + k]);
                }
            }
            double d = m[col * n + col];
            for (int k = 0; k < n; k++)
            {
                m[col * n + k] /= d;
                inv[col * n + k] /= d;
            }
            for (int r = 0; r < n; r++)
            {
                if (r == col)
                {
                    continue;
                }
                double f = m[r * n + col];
                if (f == 0.0)
                {
                    continue;
                }
                for (int k = 0; k < n; k++)
                {
                    m[r * n + k] -= f * m[col * n + k];
                    inv[r * n + k] -= f * inv[col * n + k];
                }
            }
        }
        return inv;
    }

    /// <summary>
    /// The minimum-norm right pseudo-inverse of a wide matrix Y (rows × cols, rows ≤ cols, full row rank):
    /// Yᵀ (Y Yᵀ)⁻¹, cols × rows, row-major.
    /// </summary>
    public static double[] PseudoInverse(double[] y, int rows, int cols)
    {
        var yyt = new double[rows * rows];
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < rows; j++)
            {
                double sum = 0.0;
                for (int k = 0; k < cols; k++)
                {
                    sum += y[i * cols + k] * y[j * cols + k];
                }
                yyt[i * rows + j] = sum;
            }
        }
        var inv = Invert(yyt, rows);
        var result = new double[cols * rows];
        for (int k = 0; k < cols; k++)
        {
            for (int j = 0; j < rows; j++)
            {
                double sum = 0.0;
                for (int i = 0; i < rows; i++)
                {
                    sum += y[i * cols + k] * inv[i * rows + j];
                }
                result[k * rows + j] = sum;
            }
        }
        return result;
    }

    /// <summary>
    /// The SN3D encoding matrix of a set of directions (library frame): (order+1)² rows, one column per
    /// direction.
    /// </summary>
    public static double[] EncodingMatrix(IReadOnlyList<Vector3> directions, int order)
    {
        int count = (order + 1) * (order + 1);
        var y = new double[count * directions.Count];
        Span<double> c = stackalloc double[16];
        for (int j = 0; j < directions.Count; j++)
        {
            AmbiX.EncodeDouble(directions[j], order, c);
            for (int i = 0; i < count; i++)
            {
                y[i * directions.Count + j] = c[i];
            }
        }
        return y;
    }

    /// <summary>
    /// The virtual loudspeakers a binaural decode of this order renders through (library frame): the
    /// eight corners of a cube for first order, the twelve vertices of an icosahedron for second, and
    /// for third the thirty-two vertices of the icosahedron and the dodecahedron together.
    /// </summary>
    public static Vector3[] VirtualLayout(int order) => order switch
    {
        1 => Cube(),
        2 => Icosahedron(),
        _ => IcosahedronAndDodecahedron(),
    };

    /// <summary>
    /// The quadrature weight of each virtual loudspeaker of <see cref="VirtualLayout"/> (summing to 1): equal
    /// for the cube (exact for polynomials of degree 3) and the icosahedron (degree 5); for the 32-point set,
    /// the two orbits weighted so that the degree-6 terms - the only ones below degree 10 that icosahedral
    /// symmetry leaves - cancel, which makes it exact to degree 9. A sampling decode on such a set
    /// reproduces the energy vector of the order exactly (it needs degree 2N + 1).
    /// </summary>
    public static double[] VirtualLayoutWeights(int order)
    {
        var points = VirtualLayout(order);
        var weights = new double[points.Length];
        if (order < 3)
        {
            Array.Fill(weights, 1.0 / points.Length);
            return weights;
        }

        // Icosahedron vertices first (12), then the dodecahedron's (20). Solve 12a + 20b = 1 and
        // a Σico P6(u·d) + b Σdod P6(u·d) = 0 for a direction d that is not special.
        var d = Vector3.Normalize(new Vector3(0.3127f, 0.7281f, -0.5491f));
        double ico = 0.0, dod = 0.0;
        for (int i = 0; i < points.Length; i++)
        {
            double p6 = Legendre(6, Vector3.Dot(points[i], d));
            if (i < 12)
            {
                ico += p6;
            }
            else
            {
                dod += p6;
            }
        }
        // a = -b dod / ico; 12a + 20b = 1  =>  b (20 - 12 dod / ico) = 1.
        double bWeight = 1.0 / (20.0 - 12.0 * dod / ico);
        double aWeight = -bWeight * dod / ico;
        for (int i = 0; i < points.Length; i++)
        {
            weights[i] = i < 12 ? aWeight : bWeight;
        }
        return weights;
    }

    /// <summary>The 32 directions the rotation matrices are fitted on (any well-spread set of at least 16 works).</summary>
    public static Vector3[] SamplingDirections() => IcosahedronAndDodecahedron();

    /// <summary>A nearly uniform spiral of directions over the whole sphere (golden-angle spacing).</summary>
    public static Vector3[] Spiral(int count)
    {
        var points = new Vector3[count];
        double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
        for (int i = 0; i < count; i++)
        {
            double y = 1.0 - (i + 0.5) * 2.0 / count;
            double r = Math.Sqrt(1.0 - y * y);
            double phi = golden * i;
            points[i] = new Vector3((float)(r * Math.Cos(phi)), (float)y, (float)(r * Math.Sin(phi)));
        }
        return points;
    }

    private static Vector3[] Cube()
    {
        var points = new List<Vector3>();
        foreach (int x in new[] { -1, 1 })
        {
            foreach (int y in new[] { -1, 1 })
            {
                foreach (int z in new[] { -1, 1 })
                {
                    points.Add(Vector3.Normalize(new Vector3(x, y, z)));
                }
            }
        }
        return points.ToArray();
    }

    private static Vector3[] Icosahedron()
    {
        double phi = (1.0 + Math.Sqrt(5.0)) / 2.0;
        var points = new List<Vector3>();
        foreach (int a in new[] { -1, 1 })
        {
            foreach (int b in new[] { -1, 1 })
            {
                points.Add(Unit(0, a, b * phi));
                points.Add(Unit(a, b * phi, 0));
                points.Add(Unit(b * phi, 0, a));
            }
        }
        return points.ToArray();
    }

    private static Vector3[] IcosahedronAndDodecahedron()
    {
        double phi = (1.0 + Math.Sqrt(5.0)) / 2.0;
        var points = new List<Vector3>(Icosahedron());
        points.AddRange(Cube());
        foreach (int a in new[] { -1, 1 })
        {
            foreach (int b in new[] { -1, 1 })
            {
                // The dodecahedron DUAL to the icosahedron above (its vertices are the icosahedron's face
                // centres), so the two share one symmetry group.
                points.Add(Unit(0, a * phi, b / phi));
                points.Add(Unit(a / phi, 0, b * phi));
                points.Add(Unit(b * phi, a / phi, 0));
            }
        }
        return points.ToArray();
    }

    private static Vector3 Unit(double x, double y, double z)
    {
        double length = Math.Sqrt(x * x + y * y + z * z);
        return new Vector3((float)(x / length), (float)(y / length), (float)(z / length));
    }
}
