using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>
/// The Ambisonic conventions this library uses - AmbiX: ACN channel order, SN3D normalisation - and the
/// spherical-harmonic encoding behind every Ambisonic feature, for orders 1 to 3.
/// </summary>
/// <remarks>
/// <para>
/// CHANNELS. An order-N sound field has (N + 1)² channels: 4, 9 or 16. Channel ACN = n² + n + m holds the
/// spherical harmonic of degree n and index m (-n ≤ m ≤ n): ACN 0 is W, 1 Y, 2 Z, 3 X, then the five
/// second-order and seven third-order components. This is the channel order of AmbiX files (and of most
/// 360-degree video soundtracks).
/// </para>
/// <para>
/// NORMALISATION. SN3D (Schmidt semi-normalised, no Condon-Shortley phase): a source of amplitude 1 puts
/// amplitude 1 in W, and no component ever exceeds 1. In terms of the unit vector (x, y, z) of the AmbiX
/// frame:
/// W = 1; Y = y; Z = z; X = x;
/// V = √3·xy; T = √3·yz; R = (3z² − 1)/2; S = √3·xz; U = (√3/2)(x² − y²);
/// Q = √(5/8)·y(3x² − y²); O = √15·xyz; M = √(3/8)·y(5z² − 1); K = z(5z² − 3)/2; L = √(3/8)·x(5z² − 1);
/// N = (√15/2)·z(x² − y²); P = √(5/8)·x(x² − 3y²).
/// </para>
/// <para>
/// AXES - READ THIS. AmbiX uses +X FRONT, +Y LEFT, +Z UP (azimuth counter-clockwise from the front). The
/// rest of this library uses OpenXR's +X RIGHT, +Y UP, -Z FORWARD. The mapping is
/// <c>x_ambix = -z_library</c>, <c>y_ambix = -x_library</c>, <c>z_ambix = y_library</c>
/// (<see cref="ToAmbisonicFrame"/>, <see cref="FromAmbisonicFrame"/>). Every public member that takes a
/// <see cref="Vector3"/> direction or a <see cref="Quaternion"/> takes it in the LIBRARY frame and converts
/// internally; only the channel data is in AmbiX's frame.
/// </para>
/// </remarks>
public static class AmbiX
{
    /// <summary>The lowest order supported (first order: 4 channels).</summary>
    public const int MinimumOrder = 1;

    /// <summary>The highest order supported (third order: 16 channels).</summary>
    public const int MaximumOrder = 3;

    private static readonly double Sqrt3 = Math.Sqrt(3.0);
    private static readonly double Sqrt15 = Math.Sqrt(15.0);
    private static readonly double Sqrt5Over8 = Math.Sqrt(5.0 / 8.0);
    private static readonly double Sqrt3Over8 = Math.Sqrt(3.0 / 8.0);

    /// <summary>The number of channels of an order-N sound field, (N + 1)².</summary>
    /// <param name="order">The order, 1 to 3.</param>
    /// <returns>4, 9 or 16.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 to 3.</exception>
    public static int ChannelCount(int order)
    {
        CheckOrder(order);
        return (order + 1) * (order + 1);
    }

    /// <summary>The order of a sound field with this many channels: 4 → 1, 9 → 2, 16 → 3; -1 for any other count.</summary>
    /// <param name="channels">The channel count.</param>
    /// <returns>The order, or -1.</returns>
    public static int OrderForChannelCount(int channels) => channels switch
    {
        4 => 1,
        9 => 2,
        16 => 3,
        _ => -1,
    };

    /// <summary>The ACN channel index of the spherical harmonic of degree n and index m: n² + n + m.</summary>
    /// <param name="degree">The degree n (0 to 3).</param>
    /// <param name="index">The index m (-n to n).</param>
    /// <returns>The channel index.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The degree or index is out of range.</exception>
    public static int AcnChannel(int degree, int index)
    {
        if (degree < 0 || degree > MaximumOrder)
        {
            throw new ArgumentOutOfRangeException(nameof(degree), degree, "The degree must be 0 to 3.");
        }
        if (index < -degree || index > degree)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "The index must be between -degree and degree.");
        }
        return degree * degree + degree + index;
    }

    /// <summary>The degree n of an ACN channel (0 for W, 1 for Y/Z/X, ...).</summary>
    /// <param name="acn">The channel index (0 to 15).</param>
    /// <returns>The degree.</returns>
    public static int DegreeOfChannel(int acn) => (int)Math.Floor(Math.Sqrt(acn) + 1e-9);

    /// <summary>A direction in the library's frame (+X right, +Y up, -Z forward) expressed in AmbiX's frame (+X front, +Y left, +Z up).</summary>
    /// <param name="libraryDirection">The direction in the library's frame.</param>
    /// <returns>The same direction in AmbiX's frame.</returns>
    public static Vector3 ToAmbisonicFrame(Vector3 libraryDirection) =>
        new Vector3(-libraryDirection.Z, -libraryDirection.X, libraryDirection.Y);

    /// <summary>A direction in AmbiX's frame (+X front, +Y left, +Z up) expressed in the library's frame (+X right, +Y up, -Z forward).</summary>
    /// <param name="ambisonicDirection">The direction in AmbiX's frame.</param>
    /// <returns>The same direction in the library's frame.</returns>
    public static Vector3 FromAmbisonicFrame(Vector3 ambisonicDirection) =>
        new Vector3(-ambisonicDirection.Y, ambisonicDirection.Z, -ambisonicDirection.X);

    /// <summary>
    /// The SN3D spherical-harmonic coefficients (ACN order) of a unit source in a direction: what a mono
    /// sample of amplitude 1 contributes to each channel.
    /// </summary>
    /// <param name="direction">The direction in the LIBRARY's frame (+X right, +Y up, -Z forward); normalised here (zero or not finite means straight ahead).</param>
    /// <param name="order">The order, 1 to 3.</param>
    /// <param name="coefficients">Receives (order + 1)² coefficients.</param>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 to 3.</exception>
    /// <exception cref="ArgumentException">The span is too short.</exception>
    public static void Encode(Vector3 direction, int order, Span<float> coefficients)
    {
        int count = ChannelCount(order);
        if (coefficients.Length < count)
        {
            throw new ArgumentException($"An order-{order} field needs {count} coefficients.", nameof(coefficients));
        }
        EncodeUnchecked(direction, order, coefficients);
    }

    internal static void EncodeUnchecked(Vector3 direction, int order, Span<float> c)
    {
        double lx = direction.X, ly = direction.Y, lz = direction.Z;
        double length = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        double x, y, z;
        if (length > 1e-12 && double.IsFinite(length))
        {
            x = -lz / length;
            y = -lx / length;
            z = ly / length;
        }
        else
        {
            x = 1.0;
            y = 0.0;
            z = 0.0;
        }

        c[0] = 1f;
        c[1] = (float)y;
        c[2] = (float)z;
        c[3] = (float)x;
        if (order < 2)
        {
            return;
        }
        double x2 = x * x, y2 = y * y, z2 = z * z;
        c[4] = (float)(Sqrt3 * x * y);
        c[5] = (float)(Sqrt3 * y * z);
        c[6] = (float)((3.0 * z2 - 1.0) * 0.5);
        c[7] = (float)(Sqrt3 * x * z);
        c[8] = (float)(Sqrt3 * 0.5 * (x2 - y2));
        if (order < 3)
        {
            return;
        }
        c[9] = (float)(Sqrt5Over8 * y * (3.0 * x2 - y2));
        c[10] = (float)(Sqrt15 * x * y * z);
        c[11] = (float)(Sqrt3Over8 * y * (5.0 * z2 - 1.0));
        c[12] = (float)(z * (5.0 * z2 - 3.0) * 0.5);
        c[13] = (float)(Sqrt3Over8 * x * (5.0 * z2 - 1.0));
        c[14] = (float)(Sqrt15 * 0.5 * z * (x2 - y2));
        c[15] = (float)(Sqrt5Over8 * x * (x2 - 3.0 * y2));
    }

    // The same in double precision (decoder design and rotation matrices).
    internal static void EncodeDouble(Vector3 direction, int order, Span<double> c)
    {
        double lx = direction.X, ly = direction.Y, lz = direction.Z;
        double length = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        double x = -lz / length, y = -lx / length, z = ly / length;
        c[0] = 1.0;
        c[1] = y;
        c[2] = z;
        c[3] = x;
        if (order >= 2)
        {
            double x2 = x * x, y2 = y * y, z2 = z * z;
            c[4] = Sqrt3 * x * y;
            c[5] = Sqrt3 * y * z;
            c[6] = (3.0 * z2 - 1.0) * 0.5;
            c[7] = Sqrt3 * x * z;
            c[8] = Sqrt3 * 0.5 * (x2 - y2);
            if (order >= 3)
            {
                c[9] = Sqrt5Over8 * y * (3.0 * x2 - y2);
                c[10] = Sqrt15 * x * y * z;
                c[11] = Sqrt3Over8 * y * (5.0 * z2 - 1.0);
                c[12] = z * (5.0 * z2 - 3.0) * 0.5;
                c[13] = Sqrt3Over8 * x * (5.0 * z2 - 1.0);
                c[14] = Sqrt15 * 0.5 * z * (x2 - y2);
                c[15] = Sqrt5Over8 * x * (x2 - 3.0 * y2);
            }
        }
    }

    internal static void CheckOrder(int order)
    {
        if (order < MinimumOrder || order > MaximumOrder)
        {
            throw new ArgumentOutOfRangeException(nameof(order), order, "The Ambisonic order must be 1 to 3.");
        }
    }
}
