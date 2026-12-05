using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Motion;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Motion;

public class WaypointPathMotionTests
{
    private static readonly Waypoint[] Square =
    {
        new Waypoint(0.0, new Vector3(0f, 0f, 0f)),
        new Waypoint(1.0, new Vector3(4f, 0f, 0f)),
        new Waypoint(3.0, new Vector3(4f, 0f, -4f)),
        new Waypoint(4.0, new Vector3(0f, 0f, -4f)),
        new Waypoint(6.0, new Vector3(0f, 0f, 0f)),
    };

    [Theory]
    [InlineData(WaypointInterpolation.Linear)]
    [InlineData(WaypointInterpolation.Smooth)]
    public void Evaluate_passes_through_every_waypoint_at_its_time(WaypointInterpolation interpolation)
    {
        //Arrange
        var motion = new WaypointPathMotion(Square, interpolation);

        //Act & Assert
        foreach (var waypoint in Square)
        {
            Vector3.Distance(motion.Evaluate(waypoint.TimeSeconds).Position, waypoint.Position).Should().BeLessThan(1e-4f);
        }
    }

    [Fact]
    public void Evaluate_linear_moves_at_each_segments_constant_velocity()
    {
        //Arrange
        var motion = new WaypointPathMotion(Square);

        //Act
        var first = motion.Evaluate(0.5);
        var second = motion.Evaluate(2.0);

        //Assert
        first.Position.X.Should().BeApproximately(2f, 1e-5f);
        first.Velocity.Should().Be(new Vector3(4f, 0f, 0f));
        second.Position.Z.Should().BeApproximately(-2f, 1e-5f);
        second.Velocity.Should().Be(new Vector3(0f, 0f, -2f));
    }

    [Fact]
    public void Evaluate_smooth_velocity_matches_the_derivative_and_is_continuous_at_waypoints()
    {
        //Arrange
        var motion = new WaypointPathMotion(Square, WaypointInterpolation.Smooth);
        const double h = 1e-3;

        //Act
        var inside = motion.Evaluate(2.3);
        var numeric = (motion.Evaluate(2.3 + h).Position - motion.Evaluate(2.3 - h).Position) / (float)(2 * h);
        var justBefore = motion.Evaluate(3.0 - 1e-7).Velocity;
        var justAfter = motion.Evaluate(3.0 + 1e-7).Velocity;

        //Assert
        Vector3.Distance(inside.Velocity, numeric).Should().BeLessThan(0.01f);
        Vector3.Distance(justBefore, justAfter).Should().BeLessThan(1e-3f);
    }

    [Fact]
    public void Evaluate_holds_the_ends_when_not_looping_and_wraps_when_looping()
    {
        //Arrange
        var once = new WaypointPathMotion(Square);
        var looping = new WaypointPathMotion(Square, WaypointInterpolation.Linear, loop: true);

        //Act
        var after = once.Evaluate(100.0);
        var wrapped = looping.Evaluate(6.5);

        //Assert
        after.Position.Should().Be(Vector3.Zero);
        after.Velocity.Should().Be(Vector3.Zero);
        wrapped.Position.X.Should().BeApproximately(2f, 1e-4f);
    }

    [Fact]
    public void constructor_rejects_times_that_do_not_increase()
    {
        //Act
        Action act = () => _ = new WaypointPathMotion(new[] { new Waypoint(1.0, Vector3.Zero), new Waypoint(1.0, Vector3.One) });

        //Assert
        act.Should().Throw<ArgumentException>();
    }
}
