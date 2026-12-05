using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Ambisonics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Ambisonics;

public class AmbisonicRotationTests
{
    private static Quaternion RandomRotation(Random random) => Quaternion.Normalize(new Quaternion(
        (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f,
        (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void rotating_an_encoded_source_equals_encoding_it_at_the_rotated_direction(int order)
    {
        //Arrange
        var random = new Random(order);
        int k = AmbiX.ChannelCount(order);
        var matrix = new float[k * k];
        var encoded = new float[k];
        var expected = new float[k];

        for (int trial = 0; trial < 200; trial++)
        {
            var q = RandomRotation(random);
            var d = Vector3.Normalize(new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f));

            //Act
            AmbisonicRotation.ComputeMatrix(q, order, matrix);
            AmbiX.Encode(d, order, encoded);
            AmbiX.Encode(Vector3.Transform(d, q), order, expected);

            //Assert
            for (int row = 0; row < k; row++)
            {
                float sum = 0f;
                for (int col = 0; col < k; col++)
                {
                    sum += matrix[row * k + col] * encoded[col];
                }
                sum.Should().BeApproximately(expected[row], 2e-5f);
            }
        }
    }

    [Fact]
    public void the_matrix_is_orthogonal_block_diagonal_and_leaves_W_alone()
    {
        //Arrange
        var matrix = new float[256];

        //Act
        AmbisonicRotation.ComputeMatrix(Quaternion.CreateFromYawPitchRoll(0.7f, -0.3f, 1.1f), 3, matrix);

        //Assert
        for (int a = 0; a < 16; a++)
        {
            for (int b = 0; b < 16; b++)
            {
                float dot = 0f;
                for (int c = 0; c < 16; c++)
                {
                    dot += matrix[a * 16 + c] * matrix[b * 16 + c];
                }
                dot.Should().BeApproximately(a == b ? 1f : 0f, 1e-5f);
                if (AmbiX.DegreeOfChannel(a) != AmbiX.DegreeOfChannel(b))
                {
                    matrix[a * 16 + b].Should().Be(0f);
                }
            }
        }
        matrix[0].Should().Be(1f);
    }

    [Fact]
    public void the_identity_rotation_is_the_identity_matrix()
    {
        //Arrange
        var matrix = new float[81];

        //Act
        AmbisonicRotation.ComputeMatrix(Quaternion.Identity, 2, matrix);

        //Assert
        for (int a = 0; a < 9; a++)
        {
            for (int b = 0; b < 9; b++)
            {
                matrix[a * 9 + b].Should().BeApproximately(a == b ? 1f : 0f, 1e-6f);
            }
        }
    }
}
