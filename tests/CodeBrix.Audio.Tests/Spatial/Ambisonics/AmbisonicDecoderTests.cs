using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Ambisonics.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Ambisonics;

/// <summary>
/// Encode, then decode: the decoded energy must come from the source's direction. Measured with the
/// energy vector rE = Σ g² u / Σ g² (u the speaker directions), the standard measure of where a decoded
/// source is localised.
/// </summary>
public class AmbisonicDecoderTests
{
    private static double AngleDegrees(Vector3 a, Vector3 b) =>
        Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180.0 / Math.PI;

    private static Vector3 EnergyVector(float[] matrix, Vector3[] speakers, int order, Vector3 source, out double energy)
    {
        int k = AmbiX.ChannelCount(order);
        var c = new float[k];
        AmbiX.Encode(source, order, c);
        var sum = Vector3.Zero;
        energy = 0.0;
        for (int s = 0; s < speakers.Length; s++)
        {
            float g = 0f;
            for (int i = 0; i < k; i++)
            {
                g += matrix[s * k + i] * c[i];
            }
            sum += g * g * speakers[s];
            energy += g * g;
        }
        return sum / (float)energy;
    }

    [Theory]
    [InlineData(1, AmbisonicDecoderWeighting.MaxRE, 4.0)]
    [InlineData(2, AmbisonicDecoderWeighting.MaxRE, 2.0)]
    [InlineData(3, AmbisonicDecoderWeighting.MaxRE, 2.0)]
    [InlineData(3, AmbisonicDecoderWeighting.Basic, 2.0)]
    public void the_headphone_decode_puts_the_energy_at_the_source_for_every_order(int order, AmbisonicDecoderWeighting weighting, double toleranceDegrees)
    {
        //Arrange
        var speakers = AmbisonicMath.VirtualLayout(order);
        var matrix = AmbisonicDecoderDesign.Sampling(speakers, AmbisonicMath.VirtualLayoutWeights(order), order, weighting);
        var random = new Random(order);
        double meanEnergy = 0.0;
        const int trials = 500;

        for (int t = 0; t < trials; t++)
        {
            var source = Vector3.Normalize(new Vector3((float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f, (float)random.NextDouble() * 2f - 1f));

            //Act
            var rE = EnergyVector(matrix, speakers, order, source, out double energy);
            meanEnergy += energy / trials;

            //Assert
            AngleDegrees(rE, source).Should().BeLessThan(toleranceDegrees);
        }

        meanEnergy.Should().BeApproximately(1.0, 0.05); // energy-normalised
    }

    [Fact]
    public void max_rE_concentrates_the_energy_more_as_the_order_rises()
    {
        //Arrange
        var source = Vector3.Normalize(new Vector3(0.3f, 0.2f, -1f));
        var lengths = new double[4];

        //Act
        for (int order = 1; order <= 3; order++)
        {
            var speakers = AmbisonicMath.VirtualLayout(order);
            var matrix = AmbisonicDecoderDesign.Sampling(speakers, AmbisonicMath.VirtualLayoutWeights(order), order, AmbisonicDecoderWeighting.MaxRE);
            lengths[order] = EnergyVector(matrix, speakers, order, source, out _).Length();
        }

        //Assert
        // The theoretical max-rE lengths: the largest zero of P(N+1) - 0.577, 0.775, 0.861.
        lengths[1].Should().BeApproximately(Math.Sqrt(1.0 / 3.0), 0.01);
        lengths[2].Should().BeApproximately(Math.Sqrt(3.0 / 5.0), 0.01);
        lengths[3].Should().BeApproximately(0.8611, 0.01);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void the_speaker_decode_onto_a_height_layout_points_at_the_source(int order)
    {
        //Arrange
        var layout = SpeakerLayout.Surround714;
        var decoder = new AmbisonicSpeakerDecoder(order, layout);
        int k = decoder.InputChannels;
        var matrix = new float[layout.ChannelCount * k];
        for (int s = 0; s < layout.ChannelCount; s++)
        {
            for (int i = 0; i < k; i++)
            {
                matrix[s * k + i] = decoder.GetGain(s, i);
            }
        }
        var speakers = layout.Speakers.Select(sp => sp.Direction).ToArray();

        foreach (var (azimuth, elevation) in new[] { (0f, 0f), (-30f, 0f), (90f, 10f), (150f, 20f), (-60f, 40f), (45f, 45f), (180f, 30f) })
        {
            //Act
            var source = SpeakerDirection.FromAngles(azimuth, elevation);
            var rE = EnergyVector(matrix, speakers, order, source, out _);

            //Assert
            AngleDegrees(rE, source).Should().BeLessThan(order == 1 ? 25.0 : 15.0, $"({azimuth}, {elevation}) at order {order}");
        }
        for (int i = 0; i < k; i++)
        {
            decoder.GetGain(3, i).Should().Be(0f); // never the LFE
        }
    }

    [Fact]
    public void the_speaker_decode_onto_5_1_follows_a_source_round_the_front()
    {
        //Arrange
        var layout = SpeakerLayout.Surround51;
        var decoder = new AmbisonicSpeakerDecoder(3, layout);
        var field = new float[16];
        var output = new float[6];

        foreach (var (azimuth, loudest) in new[] { (-30f, 0), (30f, 1), (0f, 2), (-110f, 4), (110f, 5) })
        {
            //Act
            AmbiX.Encode(SpeakerDirection.FromAngles(azimuth, 0f), 3, field);
            decoder.Decode(field, output, 1);

            //Assert
            Array.IndexOf(output, output.Max()).Should().Be(loudest, $"a source at {azimuth}");
        }
    }

    [Fact]
    public void the_speaker_decoder_validates_its_arguments()
    {
        //Act
        Action badOrder = () => _ = new AmbisonicSpeakerDecoder(4, SpeakerLayout.Stereo);
        Action noLayout = () => _ = new AmbisonicSpeakerDecoder(1, null);

        //Assert
        badOrder.Should().Throw<ArgumentOutOfRangeException>();
        noLayout.Should().Throw<ArgumentNullException>();
        new AmbisonicSpeakerDecoder(2, SpeakerLayout.Quad).OutputChannels.Should().Be(4);
    }
}
