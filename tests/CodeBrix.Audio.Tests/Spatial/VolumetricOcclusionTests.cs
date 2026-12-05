using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

public class VolumetricOcclusionTests
{
    // A wall in the plane z = -5, covering x < 0 only.
    private static bool HalfWall(Vector3 from, Vector3 to)
    {
        if ((from.Z + 5f) * (to.Z + 5f) > 0f)
        {
            return false;
        }
        float t = (-5f - from.Z) / (to.Z - from.Z);
        return from.X + (to.X - from.X) * t < 0f;
    }

    [Fact]
    public void a_source_straddling_the_edge_of_a_wall_is_about_half_occluded()
    {
        //Act
        float occlusion = VolumetricOcclusion.Estimate(Vector3.Zero, new Vector3(0f, 0f, -10f), 1f, 2000, HalfWall, seed: 3);

        //Assert
        occlusion.Should().BeApproximately(0.5f, 0.05f);
    }

    [Fact]
    public void the_estimate_is_reproducible_and_reaches_both_ends()
    {
        //Act
        float first = VolumetricOcclusion.Estimate(Vector3.Zero, new Vector3(0.3f, 0f, -10f), 1f, 64, HalfWall, seed: 9);
        float second = VolumetricOcclusion.Estimate(Vector3.Zero, new Vector3(0.3f, 0f, -10f), 1f, 64, HalfWall, seed: 9);
        float hidden = VolumetricOcclusion.Estimate(Vector3.Zero, new Vector3(-5f, 0f, -10f), 1f, 64, HalfWall);
        float clear = VolumetricOcclusion.Estimate(Vector3.Zero, new Vector3(5f, 0f, -10f), 1f, 64, HalfWall);

        //Assert
        second.Should().Be(first);
        hidden.Should().Be(1f);
        clear.Should().Be(0f);
    }

    [Fact]
    public void Estimate_validates_its_arguments()
    {
        //Act
        Action noCallback = () => VolumetricOcclusion.Estimate(Vector3.Zero, Vector3.One, 1f, 8, null);
        Action noRays = () => VolumetricOcclusion.Estimate(Vector3.Zero, Vector3.One, 1f, 0, HalfWall);

        //Assert
        noCallback.Should().Throw<ArgumentNullException>();
        noRays.Should().Throw<ArgumentOutOfRangeException>();
    }
}
