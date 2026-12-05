using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

public class PerspectiveCorrectionTests
{
    private const int Rate = SpatialSignals.Rate;

    [Theory]
    [InlineData(90f, 30f)]
    [InlineData(100f, 25f)]
    [InlineData(60f, 40f)]
    public void the_edge_of_the_picture_is_heard_at_the_edge_of_the_screen(float fieldOfView, float screenHalfAngle)
    {
        //Arrange
        var correction = new PerspectiveCorrection(fieldOfView, 1f, screenHalfAngle);

        //Act
        float right = correction.MapAzimuthDegrees(fieldOfView / 2f);
        float left = correction.MapAzimuthDegrees(-fieldOfView / 2f);

        //Assert
        right.Should().BeApproximately(screenHalfAngle, 1e-3f);
        left.Should().BeApproximately(-screenHalfAngle, 1e-3f);
    }

    [Fact]
    public void the_mapping_is_tan_beta_equals_k_tan_alpha_and_keeps_front_sides_and_back()
    {
        //Arrange
        var correction = new PerspectiveCorrection(90f, 1f, 30f);
        double k = Math.Tan(30.0 * Math.PI / 180.0) / Math.Tan(45.0 * Math.PI / 180.0);

        //Assert
        correction.HorizontalScale.Should().BeApproximately((float)k, 1e-6f);
        correction.VerticalScale.Should().BeApproximately((float)k, 1e-6f);
        foreach (var alpha in new[] { 5f, 20f, 40f, 70f })
        {
            double expected = Math.Atan(k * Math.Tan(alpha * Math.PI / 180.0)) * 180.0 / Math.PI;
            correction.MapAzimuthDegrees(alpha).Should().BeApproximately((float)expected, 1e-3f);
        }
        correction.MapAzimuthDegrees(0f).Should().BeApproximately(0f, 1e-4f);
        correction.MapAzimuthDegrees(90f).Should().BeApproximately(90f, 1e-3f);
        correction.MapAzimuthDegrees(-90f).Should().BeApproximately(-90f, 1e-3f);
        MathF.Abs(correction.MapAzimuthDegrees(180f)).Should().BeApproximately(180f, 1e-3f);
        correction.MapAzimuthDegrees(135f).Should().BeGreaterThan(135f); // behind, the same continuous mapping
    }

    [Fact]
    public void strength_blends_the_factor_and_zero_is_no_correction()
    {
        //Arrange
        var none = new PerspectiveCorrection(90f, 0f, 30f);
        var half = new PerspectiveCorrection(90f, 0.5f, 30f);
        var d = Vector3.Normalize(new Vector3(0.6f, 0.2f, -0.7f));

        //Assert
        none.HorizontalScale.Should().Be(1f);
        none.Apply(d).X.Should().BeApproximately(d.X, 1e-6f);
        half.HorizontalScale.Should().BeApproximately(1f + 0.5f * (MathF.Tan(MathF.PI / 6f) - 1f), 1e-6f);
        half.Apply(d).Length().Should().BeApproximately(d.Length(), 1e-6f);
    }

    [Fact]
    public void a_separate_vertical_geometry_sets_its_own_factor()
    {
        //Arrange
        var correction = new PerspectiveCorrection(90f, 1f, 30f, verticalFieldOfViewDegrees: 60f, screenVerticalHalfAngleDegrees: 20f);

        //Assert
        correction.VerticalScale.Should().BeApproximately((float)(Math.Tan(20.0 * Math.PI / 180.0) / Math.Tan(30.0 * Math.PI / 180.0)), 1e-6f);
        Action bad = () => _ = new PerspectiveCorrection(200f);
        bad.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void in_a_scene_a_source_at_the_picture_edge_sounds_like_one_at_the_screen_edge()
    {
        //Arrange: camera 90 degrees wide, screen 30 degrees each side
        var noise = SpatialSignals.Noise(Rate, 3);
        var corrected = new SpatialScene(Rate);
        corrected.Listener.PerspectiveCorrection = new PerspectiveCorrection(90f, 1f, 30f);
        corrected.AddEmitter(new SpatialSignals.ArraySource(noise), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, -2f) }); // 45 degrees right
        var plain = new SpatialScene(Rate);
        float r = MathF.Sqrt(8f);
        plain.AddEmitter(new SpatialSignals.ArraySource(noise), new SpatialEmitterOptions
        {
            Position = new Vector3(r * MathF.Sin(MathF.PI / 6f), 0f, -r * MathF.Cos(MathF.PI / 6f)), // 30 degrees right, same distance
        });

        //Act
        var a = SpatialSignals.Render(corrected, Rate / 2);
        var b = SpatialSignals.Render(plain, Rate / 2);

        //Assert
        for (int i = 0; i < a.Length; i++)
        {
            a[i].Should().BeApproximately(b[i], 1e-4f);
        }
    }

    [Fact]
    public void with_no_correction_set_the_scene_renders_exactly_as_before()
    {
        //Arrange
        var withNull = SpatialSceneTests.BuildBusyScene();
        withNull.Listener.PerspectiveCorrection = new PerspectiveCorrection(90f);
        withNull.Listener.PerspectiveCorrection = null;

        //Act
        var reference = SpatialSignals.Render(SpatialSceneTests.BuildBusyScene(), Rate);
        var cleared = SpatialSignals.Render(withNull, Rate);

        //Assert
        cleared.Should().Equal(reference);
        withNull.Listener.PerspectiveCorrection.Should().BeNull();
    }
}
