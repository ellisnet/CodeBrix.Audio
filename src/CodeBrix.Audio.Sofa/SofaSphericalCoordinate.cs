using System;
using System.Globalization;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// A position in SOFA spherical coordinates: azimuth in degrees counter-clockwise from the front
/// (90 = left, -90 or 270 = right), elevation in degrees up from the horizontal plane (90 =
/// straight up), and radius in metres.
/// </summary>
public readonly struct SofaSphericalCoordinate : IEquatable<SofaSphericalCoordinate>
{
    /// <summary>Creates a spherical coordinate.</summary>
    /// <param name="azimuth">Degrees counter-clockwise from the front.</param>
    /// <param name="elevation">Degrees up from the horizontal plane.</param>
    /// <param name="radius">Distance in metres.</param>
    public SofaSphericalCoordinate(double azimuth, double elevation, double radius)
    {
        Azimuth = azimuth;
        Elevation = elevation;
        Radius = radius;
    }

    /// <summary>Degrees counter-clockwise from the front (90 = left).</summary>
    public double Azimuth { get; }

    /// <summary>Degrees up from the horizontal plane (90 = straight up).</summary>
    public double Elevation { get; }

    /// <summary>Distance in metres.</summary>
    public double Radius { get; }

    /// <inheritdoc />
    public bool Equals(SofaSphericalCoordinate other) => Azimuth.Equals(other.Azimuth) && Elevation.Equals(other.Elevation) && Radius.Equals(other.Radius);

    /// <inheritdoc />
    public override bool Equals(object obj) => obj is SofaSphericalCoordinate other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Azimuth, Elevation, Radius);

    /// <summary>Compares two coordinates for exact equality.</summary>
    /// <param name="left">The first coordinate.</param>
    /// <param name="right">The second coordinate.</param>
    /// <returns>True when all three components are equal.</returns>
    public static bool operator ==(SofaSphericalCoordinate left, SofaSphericalCoordinate right) => left.Equals(right);

    /// <summary>Compares two coordinates for inequality.</summary>
    /// <param name="left">The first coordinate.</param>
    /// <param name="right">The second coordinate.</param>
    /// <returns>True when any component differs.</returns>
    public static bool operator !=(SofaSphericalCoordinate left, SofaSphericalCoordinate right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "(az {0:0.###} deg, el {1:0.###} deg, r {2:0.###} m)", Azimuth, Elevation, Radius);
}
