using System.Numerics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class SofaCoordinatesTests
{
    [Theory]
    [InlineData(0, 0, 1, 0, 0, -1)]
    [InlineData(90, 0, 1, -1, 0, 0)]
    [InlineData(270, 0, 1, 1, 0, 0)]
    [InlineData(-90, 0, 1, 1, 0, 0)]
    [InlineData(180, 0, 1, 0, 0, 1)]
    [InlineData(0, 90, 1, 0, 1, 0)]
    [InlineData(0, -90, 2, 0, -2, 0)]
    public void ToWorld_maps_sofa_spherical_directions(double azimuth, double elevation, double radius, float x, float y, float z)
    {
        //Act
        Vector3 world = SofaCoordinates.ToWorld(new SofaSphericalCoordinate(azimuth, elevation, radius));

        //Assert
        world.X.Should().BeApproximately(x, 1e-6f);
        world.Y.Should().BeApproximately(y, 1e-6f);
        world.Z.Should().BeApproximately(z, 1e-6f);
    }

    [Fact]
    public void ToCartesian_puts_the_left_on_positive_y()
    {
        //Act
        SofaCartesianCoordinate left = SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(90, 0, 2));

        //Assert
        left.X.Should().BeApproximately(0, 1e-12);
        left.Y.Should().BeApproximately(2, 1e-12);
        left.Z.Should().BeApproximately(0, 1e-12);
    }

    [Theory]
    [InlineData(10, 20, 1.5)]
    [InlineData(135, -40, 0.75)]
    [InlineData(300, 5, 3)]
    [InlineData(0, 0, 1)]
    public void ToSpherical_inverts_ToCartesian(double azimuth, double elevation, double radius)
    {
        //Arrange
        SofaCartesianCoordinate cartesian = SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(azimuth, elevation, radius));

        //Act
        SofaSphericalCoordinate back = SofaCoordinates.ToSpherical(cartesian);

        //Assert
        back.Azimuth.Should().BeApproximately(azimuth, 1e-9);
        back.Elevation.Should().BeApproximately(elevation, 1e-9);
        back.Radius.Should().BeApproximately(radius, 1e-12);
    }

    [Fact]
    public void FromWorld_inverts_ToWorld()
    {
        //Arrange
        SofaCartesianCoordinate original = new SofaCartesianCoordinate(0.25, -1.5, 0.75);

        //Act
        SofaCartesianCoordinate back = SofaCoordinates.FromWorld(SofaCoordinates.ToWorld(original));

        //Assert
        back.X.Should().BeApproximately(0.25, 1e-6);
        back.Y.Should().BeApproximately(-1.5, 1e-6);
        back.Z.Should().BeApproximately(0.75, 1e-6);
    }

    [Fact]
    public void WorldToSpherical_reads_world_right_as_azimuth_270()
    {
        //Act
        SofaSphericalCoordinate right = SofaCoordinates.WorldToSpherical(new Vector3(3, 0, 0));

        //Assert
        right.Azimuth.Should().BeApproximately(270, 1e-9);
        right.Elevation.Should().BeApproximately(0, 1e-9);
        right.Radius.Should().BeApproximately(3, 1e-9);
    }

    [Fact]
    public void ToSpherical_of_the_origin_is_zero()
        => SofaCoordinates.ToSpherical(new SofaCartesianCoordinate(0, 0, 0)).Should().Be(new SofaSphericalCoordinate(0, 0, 0));
}
