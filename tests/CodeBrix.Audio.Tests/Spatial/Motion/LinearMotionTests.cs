using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Motion;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Motion;

public class LinearMotionTests
{
    [Fact]
    public void Evaluate_moves_at_constant_speed_along_the_direction()
    {
        //Arrange
        var motion = new LinearMotion(new Vector3(1f, 2f, 3f), new Vector3(0f, 0f, -2f), 4f);

        //Act
        var at0 = motion.Evaluate(0.0);
        var at2 = motion.Evaluate(2.5);

        //Assert
        at0.Position.Should().Be(new Vector3(1f, 2f, 3f));
        at2.Position.Z.Should().BeApproximately(3f - 10f, 1e-5f);
        at2.Velocity.Should().Be(new Vector3(0f, 0f, -4f));
    }

    [Fact]
    public void Evaluate_stops_at_the_end_of_its_length()
    {
        //Arrange
        var motion = new LinearMotion(Vector3.Zero, Vector3.UnitX, 2f, length: 5f);

        //Act
        var before = motion.Evaluate(2.0);
        var after = motion.Evaluate(10.0);

        //Assert
        before.Position.X.Should().BeApproximately(4f, 1e-5f);
        before.Velocity.X.Should().Be(2f);
        after.Position.X.Should().BeApproximately(5f, 1e-5f);
        after.Velocity.Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Evaluate_bounces_back_and_forth()
    {
        //Arrange
        var motion = new LinearMotion(Vector3.Zero, Vector3.UnitX, 1f, length: 4f, end: LinearMotionEnd.Bounce);

        //Act
        var outward = motion.Evaluate(3.0);
        var back = motion.Evaluate(5.0);
        var again = motion.Evaluate(9.0);

        //Assert
        outward.Position.X.Should().BeApproximately(3f, 1e-5f);
        outward.Velocity.X.Should().Be(1f);
        back.Position.X.Should().BeApproximately(3f, 1e-5f);
        back.Velocity.X.Should().Be(-1f);
        again.Position.X.Should().BeApproximately(1f, 1e-5f);
    }

    [Fact]
    public void Evaluate_loops_back_to_the_start()
    {
        //Arrange
        var motion = new LinearMotion(Vector3.Zero, Vector3.UnitY, 2f, length: 3f, end: LinearMotionEnd.Loop);

        //Act
        var sample = motion.Evaluate(2.0);

        //Assert
        sample.Position.Y.Should().BeApproximately(1f, 1e-5f);
        sample.Velocity.Y.Should().Be(2f);
    }

    [Fact]
    public void Outward_starts_at_the_start_distance_and_stops_at_the_stop_distance()
    {
        //Arrange
        var motion = LinearMotion.Outward(new Vector3(0f, 1f, 0f), new Vector3(3f, 0f, 4f), 5f, startDistance: 2f, stopDistance: 12f);

        //Act
        var start = motion.Evaluate(0.0);
        var end = motion.Evaluate(100.0);

        //Assert
        start.Position.X.Should().BeApproximately(1.2f, 1e-5f);
        start.Position.Z.Should().BeApproximately(1.6f, 1e-5f);
        start.Velocity.Length().Should().BeApproximately(5f, 1e-5f);
        Vector3.Distance(end.Position, new Vector3(0f, 1f, 0f)).Should().BeApproximately(12f, 1e-4f);
        end.Velocity.Should().Be(Vector3.Zero);
    }

    [Fact]
    public void Inward_approaches_the_origin_and_stops_short_of_it()
    {
        //Arrange
        var motion = LinearMotion.Inward(Vector3.Zero, -Vector3.UnitZ, 10f, startDistance: 50f, stopDistance: 2f, relativeToListener: true);

        //Act
        var start = motion.Evaluate(0.0);
        var middle = motion.Evaluate(2.0);
        var end = motion.Evaluate(60.0);

        //Assert
        motion.RelativeToListener.Should().BeTrue();
        start.Position.Z.Should().BeApproximately(-50f, 1e-4f);
        middle.Position.Z.Should().BeApproximately(-30f, 1e-4f);
        middle.Velocity.Z.Should().BeApproximately(10f, 1e-5f);
        end.Position.Z.Should().BeApproximately(-2f, 1e-4f);
    }

    [Fact]
    public void constructor_rejects_a_zero_direction()
    {
        //Act
        Action act = () => _ = new LinearMotion(Vector3.Zero, Vector3.Zero, 1f);

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }
}
