using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Ambisonics.Internal;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>
/// Rotation of an Ambisonic sound field: the full spherical-harmonic rotation matrix, for orders 1 to 3,
/// of any rotation given as a quaternion in the LIBRARY's frame (+X right, +Y up, -Z forward).
/// </summary>
/// <remarks>
/// <para>
/// The matrix M satisfies <c>Encode(rotation · d) = M · Encode(d)</c> for every direction d: applied to a
/// field's channels it moves every source in the field by the rotation. It is block diagonal - W is
/// untouched and each degree's channels mix only among themselves - so a channel's normalisation (SN3D or
/// any other per-degree one) does not change it.
/// </para>
/// <para>
/// HOW IT IS COMPUTED. Each degree's block is obtained by projection rather than by a recursion: the
/// spherical harmonics of degree n, evaluated at a fixed set of well-spread directions dⱼ and at the same
/// directions rotated, satisfy <c>Yₙ(R dⱼ) = Mₙ Yₙ(dⱼ)</c> exactly, so <c>Mₙ = Yₙ(R dⱼ) · pinv(Yₙ(dⱼ))</c>.
/// The pseudo-inverse is computed once; each matrix then costs about 2,700 multiply-adds, little enough to
/// recompute every sub-block from a moving head's quaternion. Being built from the encoding formulas
/// themselves, it cannot disagree with them about axes, signs or normalisation.
/// </para>
/// <para>
/// To render a WORLD-fixed field for a listener whose head has orientation q (head to world), rotate the
/// field by the inverse, <c>Quaternion.Conjugate(q)</c>: a source that is in front in the world is then to
/// the right of a head turned to the left. <see cref="AmbisonicPlayback"/> does exactly that.
/// </para>
/// </remarks>
public static class AmbisonicRotation
{
    private static readonly Vector3[] Directions = AmbisonicMath.SamplingDirections();
    private static readonly double[][] Projections = BuildProjections();

    /// <summary>
    /// Computes the rotation matrix of an order-N field: (N+1)² × (N+1)², row-major (output channel by
    /// input channel), ACN order.
    /// </summary>
    /// <param name="rotation">The rotation, library frame (normalised here; zero means none).</param>
    /// <param name="order">The order, 1 to 3.</param>
    /// <param name="matrix">Receives the matrix; at least (N+1)⁴ elements.</param>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 to 3.</exception>
    /// <exception cref="ArgumentException">The span is too short.</exception>
    public static void ComputeMatrix(Quaternion rotation, int order, Span<float> matrix)
    {
        int count = AmbiX.ChannelCount(order);
        if (matrix.Length < count * count)
        {
            throw new ArgumentException($"An order-{order} rotation matrix has {count * count} elements.", nameof(matrix));
        }
        matrix.Slice(0, count * count).Clear();
        Span<float> blocks = stackalloc float[84];
        ComputeBlocks(rotation, order, blocks);
        matrix[0] = 1f;
        int offset = 0;
        for (int n = 1; n <= order; n++)
        {
            int size = 2 * n + 1;
            int first = n * n;
            for (int a = 0; a < size; a++)
            {
                for (int b = 0; b < size; b++)
                {
                    matrix[(first + a) * count + first + b] = blocks[offset + a * size + b];
                }
            }
            offset += size * size;
        }
    }

    // The diagonal blocks for degrees 1..order, each row-major, one after another (3² + 5² + 7² = 83 at most).
    // No allocation.
    internal static void ComputeBlocks(Quaternion rotation, int order, Span<float> blocks)
    {
        float length = rotation.Length();
        Quaternion q = length > 1e-6f && float.IsFinite(length) ? Quaternion.Multiply(rotation, 1f / length) : Quaternion.Identity;
        int points = Directions.Length;
        Span<double> rotated = stackalloc double[16 * 32];
        Span<double> c = stackalloc double[16];
        for (int j = 0; j < points; j++)
        {
            AmbiX.EncodeDouble(Vector3.Transform(Directions[j], q), order, c);
            for (int i = 0; i < 16; i++)
            {
                rotated[i * points + j] = i < (order + 1) * (order + 1) ? c[i] : 0.0;
            }
        }
        int offset = 0;
        for (int n = 1; n <= order; n++)
        {
            int size = 2 * n + 1;
            int first = n * n;
            double[] projection = Projections[n];
            for (int a = 0; a < size; a++)
            {
                for (int b = 0; b < size; b++)
                {
                    double sum = 0.0;
                    for (int j = 0; j < points; j++)
                    {
                        sum += rotated[(first + a) * points + j] * projection[j * size + b];
                    }
                    blocks[offset + a * size + b] = (float)sum;
                }
            }
            offset += size * size;
        }
    }

    private static double[][] BuildProjections()
    {
        var y = AmbisonicMath.EncodingMatrix(Directions, AmbiX.MaximumOrder);
        int points = Directions.Length;
        var result = new double[AmbiX.MaximumOrder + 1][];
        for (int n = 1; n <= AmbiX.MaximumOrder; n++)
        {
            int size = 2 * n + 1;
            int first = n * n;
            var block = new double[size * points];
            Array.Copy(y, first * points, block, 0, size * points);
            result[n] = AmbisonicMath.PseudoInverse(block, size, points);
        }
        return result;
    }
}
