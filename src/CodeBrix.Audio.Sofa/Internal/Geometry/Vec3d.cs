using System;

namespace CodeBrix.Audio.Sofa.Internal.Geometry;

/// <summary>A double-precision 3-vector for the direction-lookup geometry.</summary>
internal readonly struct Vec3d
{
    internal Vec3d(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    internal double X { get; }

    internal double Y { get; }

    internal double Z { get; }

    internal double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    internal Vec3d Normalized()
    {
        double length = Length;
        return length > 0 ? new Vec3d(X / length, Y / length, Z / length) : this;
    }

    public static Vec3d operator +(Vec3d a, Vec3d b) => new Vec3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3d operator -(Vec3d a, Vec3d b) => new Vec3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vec3d operator *(Vec3d a, double s) => new Vec3d(a.X * s, a.Y * s, a.Z * s);

    internal static double Dot(Vec3d a, Vec3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    internal static Vec3d Cross(Vec3d a, Vec3d b) => new Vec3d(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>The scalar triple product a . (b x c).</summary>
    internal static double Triple(Vec3d a, Vec3d b, Vec3d c) => Dot(a, Cross(b, c));

    /// <summary>The angle between two unit vectors, in radians (robust near 0 and pi).</summary>
    internal static double Angle(Vec3d a, Vec3d b) => Math.Atan2(Cross(a, b).Length, Dot(a, b));
}
