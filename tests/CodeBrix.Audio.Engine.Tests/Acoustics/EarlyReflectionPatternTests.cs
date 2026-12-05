using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// The box-room early reflections (<see cref="EarlyReflectionPattern"/>): image-source delays and levels
/// from the geometry, and the positions shaping them.
/// </summary>
public class EarlyReflectionPatternTests
{
    private const int Rate = 48000;

    private static AcousticLocation Box(float reflection = 0.8f) => AcousticLocation.Create("box " + Guid.NewGuid(), new AcousticLocationParameters
    {
        RoomWidth = 10f,
        RoomHeight = 4f,
        RoomDepth = 20f,
        EarlyReflectionBands = AcousticBands.All(reflection),
        SpeedOfSound = 343f,
    });

    [Fact]
    public void the_floor_reflection_arrives_when_the_image_geometry_says()
    {
        //Arrange - source and listener 1.5 m up, 4 m apart: the floor image is 1.5 m below the floor.
        var box = Box();
        var source = new Vector3(5f, 1.5f, 8f);
        var listener = new Vector3(5f, 1.5f, 12f);
        var pattern = new EarlyReflectionPattern(2);

        //Act
        pattern.Compute(box, source, listener, Quaternion.Identity, Rate, relativeToDirect: true, Rate);
        var floorPath = MathF.Sqrt(4f * 4f + 3f * 3f);
        var expected = (int)MathF.Round((floorPath - 4f) / 343f * Rate);

        //Assert - 24 images (6 first order, 18 second), one of them the floor's, with level ratio d/d'.
        pattern.Count.Should().Be(EarlyReflectionPattern.MaximumTaps);
        var tap = Array.IndexOf(pattern.Delays, expected);
        tap.Should().BeGreaterThanOrEqualTo(0);
        var power = pattern.Gains[tap * 2] * pattern.Gains[tap * 2] + pattern.Gains[tap * 2 + 1] * pattern.Gains[tap * 2 + 1];
        MathF.Sqrt(power).Should().BeApproximately(0.8f * 4f / floorPath, 2e-3f);
    }

    [Fact]
    public void a_side_wall_reflection_is_panned_to_its_side()
    {
        //Arrange - the listener 1 m from the left wall, facing -Z (ahead), as the identity does.
        var box = Box();
        var pattern = new EarlyReflectionPattern(2);

        //Act
        pattern.Compute(box, new Vector3(1f, 1.5f, 5f), new Vector3(1f, 1.5f, 10f), Quaternion.Identity, Rate, true, Rate);
        var leftImageDelay = (int)MathF.Round((MathF.Sqrt(2f * 2f + 5f * 5f) - 5f) / 343f * Rate);
        var tap = Array.IndexOf(pattern.Delays, leftImageDelay);

        //Assert
        tap.Should().BeGreaterThanOrEqualTo(0);
        pattern.Gains[tap * 2].Should().BeGreaterThan(pattern.Gains[tap * 2 + 1]);
    }

    [Fact]
    public void moving_the_source_changes_the_pattern()
    {
        //Arrange
        var box = Box();
        var a = new EarlyReflectionPattern(2);
        var b = new EarlyReflectionPattern(2);

        //Act
        a.Compute(box, new Vector3(5f, 1.5f, 8f), new Vector3(5f, 1.5f, 12f), Quaternion.Identity, Rate, true, Rate);
        b.Compute(box, new Vector3(2f, 1.5f, 3f), new Vector3(5f, 1.5f, 12f), Quaternion.Identity, Rate, true, Rate);

        //Assert
        a.Delays.Take(a.Count).Should().NotEqual(b.Delays.Take(b.Count));
    }

    [Fact]
    public void absolute_levels_fall_with_the_image_distance_and_open_sides_reflect_nothing()
    {
        //Arrange - a room open on every side but the floor.
        var open = AcousticLocation.Create("open " + Guid.NewGuid(), new AcousticLocationParameters
        {
            RoomWidth = 50f,
            RoomHeight = 20f,
            RoomDepth = 50f,
            Surfaces = new AcousticSurfaces(AcousticMaterial.Concrete, AcousticMaterial.OpenAir, AcousticMaterial.OpenAir),
        });
        var pattern = new EarlyReflectionPattern(1);

        //Act
        pattern.Compute(open, new Vector3(25f, 1.5f, 20f), new Vector3(25f, 1.5f, 25f), Quaternion.Identity, Rate, false, Rate);

        //Assert - only the floor reflects: one tap, at 1 / path length (the scene's distance law).
        pattern.Count.Should().Be(1);
        var path = MathF.Sqrt(25f + 9f);
        pattern.Gains[0].Should().BeApproximately(AcousticMaterial.Concrete.SpecularReflection.Mid / path, 1e-4f);
    }

    [Fact]
    public void no_early_reflections_at_level_zero_or_for_none()
    {
        //Arrange
        var pattern = new EarlyReflectionPattern(2);

        //Act
        pattern.Compute(Box().WithEarlyReflectionLevel(0f), Vector3.One, new Vector3(2f), Quaternion.Identity, Rate, true, Rate);
        var silent = pattern.Count;
        pattern.Compute(AcousticLocation.None, Vector3.One, new Vector3(2f), Quaternion.Identity, Rate, true, Rate);

        //Assert
        silent.Should().Be(0);
        pattern.Count.Should().Be(0);
    }
}
