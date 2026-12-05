using System;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Tests.Spatial;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

/// <summary>
/// <see cref="AcousticLocationSampleProvider"/>: any sound as if in a place - the format it gives, the
/// dry sound with no location, the tail after the source ends, a location change without a level jump,
/// determinism and no allocation while it plays; a location's barrier muffling the sound, and a location
/// without one rendering as before.
/// </summary>
public class AcousticLocationSampleProviderTests
{
    private const int Rate = 48000;

    [Fact]
    public void a_mono_source_comes_out_stereo_and_a_multichannel_one_keeps_its_channels()
    {
        //Arrange + Act
        var mono = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(new float[100]), AcousticLocations.Church);
        var six = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(new float[600], channels: 6), AcousticLocations.Church);

        //Assert
        mono.WaveFormat.Channels.Should().Be(2);
        mono.WaveFormat.SampleRate.Should().Be(Rate);
        mono.WaveFormat.Encoding.Should().Be(CodeBrix.Audio.Wave.WaveFormatEncoding.IeeeFloat);
        six.WaveFormat.Channels.Should().Be(6);
        FluentActions.Invoking(() => new AcousticLocationSampleProvider(null)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void with_no_location_a_stereo_source_passes_through_unchanged()
    {
        //Arrange
        var samples = SpatialSignals.Noise(2 * 4000, 1);
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(samples, channels: 2));

        //Act
        var output = new float[samples.Length];
        var read = effect.Read(output);

        //Assert
        read.Should().Be(samples.Length);
        output.Should().Equal(samples);
        effect.Read(output).Should().Be(0);
    }

    [Fact]
    public void the_reverb_rings_on_after_the_source_ends_and_then_the_output_ends()
    {
        //Arrange - a 0.1 s burst in a medium room.
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(SpatialSignals.Noise(4800, 2)), AcousticLocations.MediumRoom);
        var block = new float[2 * 4800];

        //Act
        var total = 0;
        var tailEnergy = 0.0;
        int read;
        while ((read = effect.Read(block)) > 0 && total < 2 * Rate * 30)
        {
            if (total >= 2 * 4800)
            {
                tailEnergy += SpatialSignals.Rms(block.AsSpan(0, read)) * read;
            }

            total += read;
        }

        //Assert - more than a second of tail (the room decays in about 1.2 s), and then it ends.
        total.Should().BeGreaterThan(2 * Rate);
        total.Should().BeLessThan(2 * Rate * 30);
        tailEnergy.Should().BeGreaterThan(0.0);
    }

    [Fact]
    public void without_the_tail_the_output_ends_with_the_source()
    {
        //Arrange
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(SpatialSignals.Noise(4800, 2)), AcousticLocations.Cathedral)
        {
            PlayTail = false,
        };
        var block = new float[2 * 1000];

        //Act
        var total = 0;
        int read;
        while ((read = effect.Read(block)) > 0)
        {
            total += read;
        }

        //Assert
        total.Should().Be(2 * 4800);
    }

    [Fact]
    public void changing_the_location_while_playing_has_no_level_jump()
    {
        //Arrange - steady noise, reverb only, from a small room into a cathedral at 2 s.
        var effect = new AcousticLocationSampleProvider(
            new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 3), loop: true), AcousticLocations.SmallRoom, crossfadeSeconds: 0.5)
        {
            DryLevel = 0f,
        };
        var output = new float[2 * 5 * Rate];

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 512)
        {
            if (offset >= 2 * 2 * Rate && effect.Location != AcousticLocations.Cathedral)
            {
                effect.Location = AcousticLocations.Cathedral;
            }

            effect.Read(output.AsSpan(offset, Math.Min(2 * 512, output.Length - offset)));
        }

        //Assert - 20 ms RMS windows: no neighbour-to-neighbour step over 1.5 dB.
        var left = SpatialSignals.Channel(output, 0);
        var window = Rate / 50;
        double previous = double.NaN;
        for (var w = 25; w < left.Length / window; w++)
        {
            var level = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan(w * window, window)));
            if (!double.IsNaN(previous))
            {
                Math.Abs(level - previous).Should().BeLessThan(1.5, "window {0}", w);
            }

            previous = level;
        }
    }

    [Fact]
    public void the_same_input_renders_the_same_bits_however_it_is_read()
    {
        //Arrange
        var source = SpatialSignals.Noise(Rate, 4);
        var a = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(source), AcousticLocations.Canyon);
        var b = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(source), AcousticLocations.Canyon);

        //Act
        var whole = new float[2 * Rate];
        a.Read(whole);
        var pieces = new float[2 * Rate];
        var offset = 0;
        int[] sizes = [2, 62, 1024, 6, 4410];
        var step = 0;
        while (offset < pieces.Length)
        {
            var n = Math.Min(sizes[step++ % sizes.Length], pieces.Length - offset);
            offset += b.Read(pieces.AsSpan(offset, n));
        }

        //Assert
        pieces.Should().Equal(whole);
    }

    [Fact]
    public void reading_allocates_nothing()
    {
        //Arrange
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 5), loop: true), AcousticLocations.LargeCave);
        var block = new float[2 * 480];
        effect.Read(block);
        Action fifty = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                effect.Read(block);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(fifty);

        //Assert
        allocated.Should().Be(0);
    }

    [Fact]
    public void levels_are_checked()
    {
        //Arrange
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(new float[10]));

        //Act + Assert
        FluentActions.Invoking(() => effect.DryLevel = -1f).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => effect.WetLevel = float.PositiveInfinity).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(new float[10]), null, 0.0))
            .Should().Throw<ArgumentOutOfRangeException>();
        effect.Location.Should().BeSameAs(AcousticLocation.None);
    }

    [Fact]
    public void a_location_without_a_barrier_renders_as_before_and_one_with_a_barrier_muffles()
    {
        //Arrange - a 4 kHz tone through a room, the same room with a door's barrier added and removed,
        // and the room behind the door.
        var tone = SpatialSignals.Sine(4000.0, Rate);
        float[] Through(AcousticLocation location)
        {
            var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(tone), location) { PlayTail = false };
            var output = new float[2 * Rate];
            effect.Read(output);
            return output;
        }

        var door = AcousticLocations.ThroughClosedDoor;

        //Act
        var plain = Through(door.WithBarrier(null));
        var cleared = Through(door.WithBarrier(null).WithBarrier(door.Barrier).WithBarrier(null));
        var behindDoor = Through(door);

        //Assert - a 12 dB/octave cut from 900 Hz (about 26 dB at 4 kHz) and 16 dB less: about 42 dB down.
        cleared.Should().Equal(plain);
        var drop = SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(behindDoor, 0).AsSpan(Rate / 2))
            / SpatialSignals.Rms(SpatialSignals.Channel(plain, 0).AsSpan(Rate / 2)));
        drop.Should().BeInRange(-48.0, -36.0);
    }

    [Fact]
    public void a_barrier_location_renders_the_same_bits_however_it_is_read_and_allocates_nothing()
    {
        //Arrange
        var source = SpatialSignals.Noise(Rate, 6);
        var a = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(source), AcousticLocations.InsideClosedCar);
        var b = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(source), AcousticLocations.InsideClosedCar);
        var looping = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(source, loop: true), AcousticLocations.UnderBlankets);
        var block = new float[2 * 480];
        looping.Read(block);
        Action fifty = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                looping.Read(block);
            }
        };

        //Act
        var whole = new float[2 * Rate];
        a.Read(whole);
        var pieces = new float[2 * Rate];
        var offset = 0;
        int[] sizes = [2, 62, 1024, 6, 4410];
        var step = 0;
        while (offset < pieces.Length)
        {
            var n = Math.Min(sizes[step++ % sizes.Length], pieces.Length - offset);
            offset += b.Read(pieces.AsSpan(offset, n));
        }

        var allocated = AllocationProbe.LowestBytes(fifty);

        //Assert
        pieces.Should().Equal(whole);
        allocated.Should().Be(0);
    }
}
