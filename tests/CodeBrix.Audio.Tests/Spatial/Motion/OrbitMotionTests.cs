using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Motion;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Motion;

public class OrbitMotionTests
{
    [Fact]
    public void Evaluate_starts_ahead_and_turns_clockwise_to_the_right()
    {
        //Arrange
        var motion = new OrbitMotion(Vector3.Zero, 2f, 90f);

        //Act
        var start = motion.Evaluate(0.0);
        var quarter = motion.Evaluate(1.0);
        var half = motion.Evaluate(2.0);

        //Assert
        AssertNear(start.Position, new Vector3(0f, 0f, -2f));
        AssertNear(quarter.Position, new Vector3(2f, 0f, 0f));
        AssertNear(half.Position, new Vector3(0f, 0f, 2f));
    }

    [Fact]
    public void Evaluate_counter_clockwise_goes_to_the_left_first()
    {
        //Arrange
        var motion = new OrbitMotion(new Vector3(1f, 1f, 1f), 3f, 45f, OrbitDirection.CounterClockwise);

        //Act
        var quarter = motion.Evaluate(2.0);

        //Assert
        AssertNear(quarter.Position, new Vector3(1f - 3f, 1f, 1f));
    }

    [Fact]
    public void Evaluate_velocity_is_tangential_with_speed_radius_times_angular_speed()
    {
        //Arrange
        var motion = new OrbitMotion(Vector3.Zero, 2f, 120f, startAngleDegrees: 30f, axis: new Vector3(1f, 1f, 0f));
        const double t = 0.37;
        const double h = 1e-4;

        //Act
        var sample = motion.Evaluate(t);
        var numeric = (motion.Evaluate(t + h).Position - motion.Evaluate(t - h).Position) / (float)(2 * h);

        //Assert
        sample.Velocity.Length().Should().BeApproximately(2f * 120f * MathF.PI / 180f, 1e-3f);
        AssertNear(sample.Velocity, numeric, 0.02f);
        Vector3.Dot(sample.Velocity, sample.Position).Should().BeApproximately(0f, 1e-3f);
        sample.Position.Length().Should().BeApproximately(2f, 1e-5f);
    }

    [Fact]
    public void AroundListener_is_relative_to_the_listener_with_the_given_period()
    {
        //Arrange
        var motion = OrbitMotion.AroundListener(radius: 1.5f, secondsPerTurn: 4f, height: 0.5f);

        //Act
        var full = motion.Evaluate(4.0);

        //Assert
        motion.RelativeToListener.Should().BeTrue();
        motion.DegreesPerSecond.Should().Be(90f);
        AssertNear(full.Position, new Vector3(0f, 0.5f, -1.5f));
    }

    private static void AssertNear(Vector3 actual, Vector3 expected, float tolerance = 1e-4f)
    {
        actual.X.Should().BeApproximately(expected.X, tolerance);
        actual.Y.Should().BeApproximately(expected.Y, tolerance);
        actual.Z.Should().BeApproximately(expected.Z, tolerance);
    }
}
