using System;
using System.Numerics;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// Conversions between the SOFA coordinate conventions and the library's world convention.
/// <list type="bullet">
/// <item>SOFA spherical: azimuth counter-clockwise from the front, elevation up, radius in metres.</item>
/// <item>SOFA cartesian: +X front, +Y left, +Z up, metres.</item>
/// <item>World (CodeBrix.Audio, OpenXR-style): +X right, +Y up, -Z forward.</item>
/// </list>
/// </summary>
public static class SofaCoordinates
{
    private const double DegreesToRadians = Math.PI / 180.0;
    private const double RadiansToDegrees = 180.0 / Math.PI;

    /// <summary>Converts SOFA spherical coordinates to SOFA cartesian coordinates.</summary>
    /// <param name="spherical">Azimuth and elevation in degrees, radius in metres.</param>
    /// <returns>The same position as x (front), y (left), z (up) in metres.</returns>
    public static SofaCartesianCoordinate ToCartesian(SofaSphericalCoordinate spherical)
    {
        double azimuth = spherical.Azimuth * DegreesToRadians;
        double elevation = spherical.Elevation * DegreesToRadians;
        double horizontal = spherical.Radius * Math.Cos(elevation);
        return new SofaCartesianCoordinate(horizontal * Math.Cos(azimuth), horizontal * Math.Sin(azimuth), spherical.Radius * Math.Sin(elevation));
    }

    /// <summary>Converts SOFA cartesian coordinates to SOFA spherical coordinates.</summary>
    /// <param name="cartesian">x (front), y (left), z (up) in metres.</param>
    /// <returns>Azimuth in [0, 360), elevation in [-90, 90] degrees, radius in metres. The origin gives all zeros.</returns>
    public static SofaSphericalCoordinate ToSpherical(SofaCartesianCoordinate cartesian)
    {
        double radius = cartesian.Length;
        if (radius == 0)
        {
            return new SofaSphericalCoordinate(0, 0, 0);
        }
        double azimuth = Math.Atan2(cartesian.Y, cartesian.X) * RadiansToDegrees;
        if (azimuth < 0)
        {
            azimuth += 360.0;
        }
        if (azimuth >= 360.0)
        {
            azimuth -= 360.0;
        }
        double elevation = Math.Asin(Math.Clamp(cartesian.Z / radius, -1.0, 1.0)) * RadiansToDegrees;
        return new SofaSphericalCoordinate(azimuth, elevation, radius);
    }

    /// <summary>Converts SOFA cartesian coordinates to the world convention (+X right, +Y up, -Z forward).</summary>
    /// <param name="cartesian">x (front), y (left), z (up) in metres.</param>
    /// <returns>The same position in world axes.</returns>
    public static Vector3 ToWorld(SofaCartesianCoordinate cartesian) => new Vector3((float)-cartesian.Y, (float)cartesian.Z, (float)-cartesian.X);

    /// <summary>Converts SOFA spherical coordinates to the world convention (+X right, +Y up, -Z forward).</summary>
    /// <param name="spherical">Azimuth and elevation in degrees, radius in metres.</param>
    /// <returns>The same position in world axes.</returns>
    public static Vector3 ToWorld(SofaSphericalCoordinate spherical) => ToWorld(ToCartesian(spherical));

    /// <summary>Converts a world-convention vector (+X right, +Y up, -Z forward) to SOFA cartesian coordinates.</summary>
    /// <param name="world">A position or direction in world axes.</param>
    /// <returns>The same vector as x (front), y (left), z (up).</returns>
    public static SofaCartesianCoordinate FromWorld(Vector3 world) => new SofaCartesianCoordinate(-world.Z, -world.X, world.Y);

    /// <summary>Converts a world-convention vector to SOFA spherical coordinates (its length becomes the radius).</summary>
    /// <param name="world">A position or direction in world axes.</param>
    /// <returns>Azimuth and elevation in degrees, radius in the vector's units.</returns>
    public static SofaSphericalCoordinate WorldToSpherical(Vector3 world) => ToSpherical(FromWorld(world));
}
