using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

public class SpeakerPannerTests
{
    public static IEnumerable<object[]> Layouts() =>
        new[] { "Mono", "Stereo", "Quad", "5.1", "7.1", "5.1.2", "5.1.4", "7.1.4", "Hemisphere" }.Select(n => new object[] { n });

    internal static SpeakerLayout Layout(string name) => name switch
    {
        "Mono" => SpeakerLayout.Mono,
        "Stereo" => SpeakerLayout.Stereo,
        "Quad" => SpeakerLayout.Quad,
        "5.1" => SpeakerLayout.Surround51,
        "7.1" => SpeakerLayout.Surround71,
        "5.1.2" => SpeakerLayout.Surround512,
        "5.1.4" => SpeakerLayout.Surround514,
        "7.1.4" => SpeakerLayout.Surround714,
        // A custom dome: a ring of six, a ring of four at 40 degrees, one overhead and one below.
        "Hemisphere" => new SpeakerLayout("Dome",
            new SpeakerDirection("1", 0f), new SpeakerDirection("2", 60f), new SpeakerDirection("3", 120f),
            new SpeakerDirection("4", 180f), new SpeakerDirection("5", -120f), new SpeakerDirection("6", -60f),
            new SpeakerDirection("7", 45f, 40f), new SpeakerDirection("8", 135f, 40f), new SpeakerDirection("9", -135f, 40f),
            new SpeakerDirection("10", -45f, 40f), new SpeakerDirection("Top", 0f, 90f), new SpeakerDirection("Bottom", 0f, -90f)),
        _ => throw new ArgumentException(name),
    };

    private static IEnumerable<Vector3> RandomDirections(int count, int seed)
    {
        var random = new Random(seed);
        for (var i = 0; i < count; i++)
        {
            var z = random.NextDouble() * 2.0 - 1.0;
            var phi = random.NextDouble() * 2.0 * Math.PI;
            var r = Math.Sqrt(1.0 - z * z);
            yield return new Vector3((float)(r * Math.Cos(phi)), (float)z, (float)(r * Math.Sin(phi)));
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void the_gains_are_power_normalised_non_negative_and_never_reach_an_LFE_channel(string name)
    {
        //Arrange
        var layout = Layout(name);
        var panner = new SpeakerPanner(layout);
        var gains = new float[panner.ChannelCount];

        foreach (var direction in RandomDirections(2000, 1))
        {
            //Act
            panner.ComputeGains(direction, gains);

            //Assert
            gains.Sum(g => (double)g * g).Should().BeApproximately(1.0, 1e-5);
            gains.Should().OnlyContain(g => g >= 0f && float.IsFinite(g));
            for (var ch = 0; ch < layout.ChannelCount; ch++)
            {
                if (layout.Speakers[ch].IsLfe)
                {
                    gains[ch].Should().Be(0f);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void a_sound_exactly_at_a_speaker_comes_from_that_speaker_alone(string name)
    {
        //Arrange
        var layout = Layout(name);
        var panner = new SpeakerPanner(layout);

        for (var ch = 0; ch < layout.ChannelCount; ch++)
        {
            if (layout.Speakers[ch].IsLfe)
            {
                continue;
            }

            //Act
            var gains = panner.ComputeGains(layout.Speakers[ch].Direction);

            //Assert
            for (var other = 0; other < gains.Length; other++)
            {
                gains[other].Should().Be(other == ch ? 1f : 0f, $"{layout.Speakers[ch]} in {layout}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void a_sweep_round_the_listener_moves_the_gains_smoothly(string name)
    {
        //Arrange
        var panner = new SpeakerPanner(Layout(name));
        var previous = new float[panner.ChannelCount];
        var gains = new float[panner.ChannelCount];

        foreach (var elevation in new[] { 0f, 20f, 45f, -30f, 80f })
        {
            panner.ComputeGains(SpeakerDirection.FromAngles(-180f, elevation), previous);
            var largest = 0f;

            //Act
            for (var step = 1; step <= 3600; step++)
            {
                panner.ComputeGains(SpeakerDirection.FromAngles(-180f + step * 0.1f, elevation), gains);
                for (var ch = 0; ch < gains.Length; ch++)
                {
                    largest = MathF.Max(largest, MathF.Abs(gains[ch] - previous[ch]));
                }

                gains.CopyTo(previous, 0);
            }

            //Assert
            largest.Should().BeLessThan(0.03f, $"elevation {elevation}");
        }
    }

    [Theory]
    [InlineData("5.1.2")]
    [InlineData("5.1.4")]
    [InlineData("7.1.4")]
    [InlineData("Hemisphere")]
    public void inside_the_speakers_the_gains_point_exactly_at_the_source(string name)
    {
        //Arrange
        var layout = Layout(name);
        var panner = new SpeakerPanner(layout);

        foreach (var direction in RandomDirections(500, 2).Where(d => d.Y > 0.05f))
        {
            //Act
            var gains = panner.ComputeGains(direction);
            var sum = Vector3.Zero;
            for (var ch = 0; ch < gains.Length; ch++)
            {
                sum += gains[ch] * layout.Speakers[ch].Direction;
            }

            //Assert
            // Vector-base panning reproduces the direction exactly: the gain-weighted speaker vectors
            // add up along it.
            Vector3.Dot(Vector3.Normalize(sum), direction).Should().BeGreaterThan(0.99999f);
        }
    }

    [Fact]
    public void the_height_layouts_are_three_dimensional_and_close_the_sphere_below_with_an_imaginary_speaker()
    {
        //Act
        var bed = new SpeakerPanner(SpeakerLayout.Surround71);
        var heights = new SpeakerPanner(SpeakerLayout.Surround714);
        var dome = new SpeakerPanner(Layout("Hemisphere"));

        //Assert
        bed.IsThreeDimensional.Should().BeFalse();
        heights.IsThreeDimensional.Should().BeTrue();
        heights.ImaginarySpeakerCount.Should().Be(1);
        dome.ImaginarySpeakerCount.Should().Be(0);
    }

    [Fact]
    public void a_sound_below_a_height_layout_comes_from_its_horizontal_ring_only()
    {
        //Arrange
        var layout = SpeakerLayout.Surround514;
        var panner = new SpeakerPanner(layout);

        //Act
        var gains = panner.ComputeGains(SpeakerDirection.FromAngles(70f, -50f));

        //Assert
        for (var ch = 0; ch < layout.ChannelCount; ch++)
        {
            if (layout.Speakers[ch].ElevationDegrees > 0f)
            {
                gains[ch].Should().Be(0f);
            }
        }
        gains[1].Should().BeGreaterThan(0.3f); // R at +30
        gains[5].Should().BeGreaterThan(0.3f); // Rs at +110
    }

    [Fact]
    public void elevation_on_a_flat_layout_turns_into_spread()
    {
        //Arrange
        var panner = new SpeakerPanner(SpeakerLayout.Surround51);

        //Act
        var overhead = panner.ComputeGains(Vector3.UnitY);
        var level = panner.ComputeGains(SpeakerDirection.FromAngles(-30f, 0f));
        var raised = panner.ComputeGains(SpeakerDirection.FromAngles(-30f, 60f));

        //Assert
        overhead[3].Should().Be(0f);
        new[] { 0, 1, 2, 4, 5 }.Select(ch => overhead[ch]).Should().OnlyContain(g => MathF.Abs(g - MathF.Sqrt(0.2f)) < 1e-6f);
        level[0].Should().Be(1f);
        raised[0].Should().BeLessThan(1f).And.BeGreaterThan(raised[1]);
        raised[1].Should().BeGreaterThan(0f);
    }

    [Fact]
    public void behind_a_stereo_pair_a_sound_moves_smoothly_from_one_speaker_to_the_other()
    {
        //Arrange
        var panner = new SpeakerPanner(SpeakerLayout.Stereo);

        //Act
        var behind = panner.ComputeGains(SpeakerDirection.FromAngles(180f, 0f));
        var right = panner.ComputeGains(SpeakerDirection.FromAngles(90f, 0f));
        var front = panner.ComputeGains(SpeakerDirection.FromAngles(0f, 0f));

        //Assert
        behind[0].Should().BeApproximately(behind[1], 1e-5f);
        right[1].Should().BeGreaterThan(right[0]);
        front[0].Should().BeApproximately(MathF.Sqrt(0.5f), 1e-5f);
        front[1].Should().BeApproximately(MathF.Sqrt(0.5f), 1e-5f);
    }

    [Fact]
    public void ComputeGains_allocates_nothing()
    {
        //Arrange
        var panner = new SpeakerPanner(SpeakerLayout.Surround714);
        var gains = new float[panner.ChannelCount];
        var directions = RandomDirections(200, 3).ToArray();
        panner.ComputeGains(directions[0], gains);
        Action work = () =>
        {
            foreach (var d in directions)
            {
                panner.ComputeGains(d, gains);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(work);

        //Assert
        allocated.Should().Be(0);
    }

    [Fact]
    public void the_standard_layouts_have_the_documented_channels_in_wave_order()
    {
        //Assert
        SpeakerLayout.Surround51.Speakers.Select(s => s.Label).Should().Equal("L", "R", "C", "LFE", "Ls", "Rs");
        SpeakerLayout.Surround71.Speakers.Select(s => s.AzimuthDegrees).Should().Equal(-30f, 30f, 0f, 0f, -150f, 150f, -90f, 90f);
        SpeakerLayout.Surround714.ChannelCount.Should().Be(12);
        SpeakerLayout.Surround714.HasHeight.Should().BeTrue();
        SpeakerLayout.Surround71.HasHeight.Should().BeFalse();
        SpeakerLayout.Surround51.LfeCount.Should().Be(1);
        SpeakerLayout.ForChannelCount(6).Should().BeSameAs(SpeakerLayout.Surround51);
        SpeakerLayout.ForChannelCount(3).Should().BeNull();
        SpeakerDirection.FromAngles(90f, 0f).X.Should().BeApproximately(1f, 1e-6f);
        SpeakerDirection.FromAngles(0f, 0f).Z.Should().BeApproximately(-1f, 1e-6f);
        SpeakerDirection.FromAngles(0f, 90f).Y.Should().BeApproximately(1f, 1e-6f);
    }
}
