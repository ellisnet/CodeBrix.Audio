using System;
using System.Globalization;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// A position in SOFA cartesian coordinates, in metres: +X to the front, +Y to the left,
/// +Z up (a right-handed system). Use <see cref="SofaCoordinates.ToWorld(SofaCartesianCoordinate)"/>
/// for the library's world convention.
/// </summary>
public readonly struct SofaCartesianCoordinate : IEquatable<SofaCartesianCoordinate>
{
    /// <summary>Creates a cartesian coordinate.</summary>
    /// <param name="x">Metres to the front.</param>
    /// <param name="y">Metres to the left.</param>
    /// <param name="z">Metres up.</param>
    public SofaCartesianCoordinate(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>Metres to the front.</summary>
    public double X { get; }

    /// <summary>Metres to the left.</summary>
    public double Y { get; }

    /// <summary>Metres up.</summary>
    public double Z { get; }

    /// <summary>Distance from the origin in metres.</summary>
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    /// <inheritdoc />
    public bool Equals(SofaCartesianCoordinate other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

    /// <inheritdoc />
    public override bool Equals(object obj) => obj is SofaCartesianCoordinate other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);

    /// <summary>Compares two coordinates for exact equality.</summary>
    /// <param name="left">The first coordinate.</param>
    /// <param name="right">The second coordinate.</param>
    /// <returns>True when all three components are equal.</returns>
    public static bool operator ==(SofaCartesianCoordinate left, SofaCartesianCoordinate right) => left.Equals(right);

    /// <summary>Compares two coordinates for inequality.</summary>
    /// <param name="left">The first coordinate.</param>
    /// <param name="right">The second coordinate.</param>
    /// <returns>True when any component differs.</returns>
    public static bool operator !=(SofaCartesianCoordinate left, SofaCartesianCoordinate right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "(x {0:0.####}, y {1:0.####}, z {2:0.####})", X, Y, Z);
}
