using System;
using System.Text;
using CodeBrix.Audio.Sofa.Internal.Hdf5;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class Hdf5ChecksumTests
{
    [Fact]
    public void Lookup3_of_nothing_is_the_initial_constant()
        => Hdf5Checksum.Lookup3(ReadOnlySpan<byte>.Empty).Should().Be(0xDEADBEEFu);

    [Fact]
    public void Lookup3_matches_the_published_reference_values()
    {
        //Arrange
        byte[] text = Encoding.ASCII.GetBytes("Four score and seven years ago");

        //Act
        uint zero = Hdf5Checksum.Lookup3(text, 0);
        uint one = Hdf5Checksum.Lookup3(text, 1);

        //Assert
        zero.Should().Be(0x17770551u);
        one.Should().Be(0xCD628161u);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(719)]
    [InlineData(720)]
    [InlineData(721)]
    [InlineData(5000)]
    [InlineData(65537)]
    public void Fletcher32_matches_a_plain_modulo_implementation(int length)
    {
        //Arrange
        byte[] data = new byte[length];
        new Random(length).NextBytes(data);
        if (length > 4)
        {
            Array.Fill(data, (byte)0xFF, 0, length / 4);
        }
        byte[] reference = Hdf5TestWriter.AppendFletcher32(data);
        uint expected = BitConverter.ToUInt32(reference, length);

        //Act
        uint actual = Hdf5Checksum.Fletcher32(data);

        //Assert
        actual.Should().Be(expected);
    }
}
