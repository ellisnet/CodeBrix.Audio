using System.Numerics;
using CodeBrix.Audio.Spatial.Motion;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Motion;

public class StaticMotionTests
{
    [Fact]
    public void Evaluate_stays_put_with_zero_velocity()
    {
        //Arrange
        var motion = new StaticMotion(new Vector3(1f, -2f, 3f));

        //Act
        var sample = motion.Evaluate(123.0);

        //Assert
        sample.Position.Should().Be(new Vector3(1f, -2f, 3f));
        sample.Velocity.Should().Be(Vector3.Zero);
    }
}
