using System;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;
using static CodeBrix.Audio.Engine.Tests.Acoustics.AcousticTestSignals;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// The plain location effect behind the Core front and the modifier (<see cref="AcousticLocationProcessor"/>):
/// dry passthrough with no location, a location change crossfading without a level jump, the
/// direct-sound filter, and no allocation while it plays; a location's BARRIER muffling both the direct
/// sound and the reverb's input, crossfading in and out without a click, and leaving a location
/// without one bit-identical.
/// </summary>
public class AcousticLocationProcessorTests
{
    [Fact]
    public void with_no_location_the_sound_passes_through_unchanged()
    {
        //Arrange
        var processor = new AcousticLocationProcessor(Rate, 2);
        var input = Noise(2 * 9000, 1);
        var buffer = (float[])input.Clone();

        //Act
        processor.Process(buffer, 2);

        //Assert
        buffer.Should().Equal(input);
    }

    [Fact]
    public void changing_location_crossfades_without_a_level_jump()
    {
        //Arrange - steady noise through a small room, then into a large hall at 2 s.
        var processor = new AcousticLocationProcessor(Rate, 2, crossfadeSeconds: 0.5);
        processor.SetLocation(AcousticLocations.SmallRoom);
        processor.DryGain = 0f;
        var input = Noise(2 * 5 * Rate, 2);
        var output = (float[])input.Clone();

        //Act
        var block = 2 * 480;
        for (var offset = 0; offset < output.Length; offset += block)
        {
            if (offset == 2 * 2 * Rate)
            {
                processor.SetLocation(AcousticLocations.LargeHall);
            }

            processor.Process(output.AsSpan(offset, block), 2);
        }

        //Assert - 20 ms windows (RMS, never peaks): no step between neighbours larger than 1.5 dB.
        var left = new float[output.Length / 2];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = output[2 * i];
        }

        var levels = WindowLevels(left, Rate / 50);
        for (var w = 25; w < levels.Length; w++)
        {
            Math.Abs(levels[w] - levels[w - 1]).Should().BeLessThan(1.5, "window {0}", w);
        }
    }

    [Fact]
    public void the_direct_sound_filter_glides_to_the_underwater_muffle()
    {
        //Arrange
        var processor = new AcousticLocationProcessor(Rate, 1, crossfadeSeconds: 0.2);
        processor.WetGain = 0f;
        var tone = new float[Rate];
        for (var i = 0; i < tone.Length; i++)
        {
            tone[i] = 0.5f * MathF.Sin(2f * MathF.PI * 8000f * i / Rate);
        }

        //Act
        processor.SetLocation(AcousticLocations.Underwater);
        processor.Process(tone, 1);

        //Assert - the 8 kHz tone ends up far down (the bands are gentle one-pole splits, so it sits
        // between the mid and high gains).
        Rms(tone.AsSpan(Rate / 2)).Should().BeLessThan(0.5 / Math.Sqrt(2) * 0.2);
    }

    [Fact]
    public void playing_allocates_nothing()
    {
        //Arrange
        var processor = new AcousticLocationProcessor(Rate, 2);
        processor.SetLocation(AcousticLocations.ConcertHall);
        var buffer = Noise(2 * 960, 5);
        processor.Process(buffer, 2);
        Action work = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                processor.Process(buffer, 2);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(work);

        //Assert
        allocated.Should().Be(0);
    }

    [Fact]
    public void the_tail_rings_after_the_input_stops_and_then_it_is_quiet()
    {
        //Arrange
        var processor = new AcousticLocationProcessor(Rate, 2);
        processor.SetLocation(AcousticLocations.MediumRoom);
        var buffer = Noise(2 * 4800, 6);
        processor.Process(buffer, 2);

        //Act
        var silence = new float[2 * 4800];
        var ringingAfterInput = processor.IsRinging;
        for (var i = 0; i < 200 && processor.IsRinging; i++)
        {
            Array.Clear(silence);
            processor.Process(silence, 2);
        }

        //Assert
        ringingAfterInput.Should().BeTrue();
        processor.IsRinging.Should().BeFalse();
    }

    [Fact]
    public void a_location_without_a_barrier_renders_exactly_as_it_did()
    {
        //Arrange - the same room three ways: as built in, with a barrier added and then removed, and
        // (to show the comparison can fail) with the barrier kept.
        var input = Noise(2 * Rate, 13);
        float[] Run(AcousticLocation location)
        {
            var processor = new AcousticLocationProcessor(Rate, 2);
            processor.SetLocation(location);
            var buffer = (float[])input.Clone();
            for (var offset = 0; offset < buffer.Length; offset += 2 * 480)
            {
                processor.Process(buffer.AsSpan(offset, 2 * 480), 2);
            }

            return buffer;
        }

        var barrier = new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave24, 12f);

        //Act
        var plain = Run(AcousticLocations.MediumRoom);
        var cleared = Run(AcousticLocations.MediumRoom.WithBarrier(barrier).WithBarrier(null));
        var walled = Run(AcousticLocations.MediumRoom.WithBarrier(barrier));

        //Assert
        cleared.Should().Equal(plain);
        walled.Should().NotEqual(plain);
    }

    [Fact]
    public void the_barrier_muffles_the_reverbs_input_as_well_as_the_direct_sound()
    {
        //Arrange - the wet signal alone (dry gain 0) of a large hall, with and without a steep barrier.
        var input = Noise(4 * Rate, 14);
        float[] Wet(AcousticLocation location, float dry, float wet)
        {
            var processor = new AcousticLocationProcessor(Rate, 1) { DryGain = dry, WetGain = wet };
            processor.SetLocation(location);
            var buffer = (float[])input.Clone();
            processor.Process(buffer, 1);
            return buffer;
        }

        var hall = AcousticLocations.LargeHall;
        var walled = hall.WithBarrier(new AcousticBarrier(300f, AcousticBarrierSlope.DecibelsPerOctave24, 0f));

        //Act - the 4 kHz band relative to the 125 Hz band, wet only and dry only.
        double Tilt(float[] x) => ThirdOctaveDb(x, 4000.0) - ThirdOctaveDb(x, 125.0);
        var openWet = Tilt(Wet(hall, 0f, 1f));
        var walledWet = Tilt(Wet(walled, 0f, 1f));
        var walledDry = Tilt(Wet(walled, 1f, 0f));
        var inputTilt = Tilt(input);

        //Assert - a 24 dB/octave cut from 300 Hz is about 90 dB down at 4 kHz; both paths show most of it
        // (the hall's own tail colours the wet one).
        (openWet - walledWet).Should().BeGreaterThan(60.0);
        (inputTilt - walledDry).Should().BeGreaterThan(80.0);
    }

    [Fact]
    public void crossfading_into_and_out_of_a_barrier_location_does_not_click()
    {
        //Arrange - two low tones (which the wall lets through, so their level can be followed window by
        // window) in a living room; at 2 s into the next room through a wall, at 4 s back. The wall takes
        // some 20 dB, so the crossfade is a second (a spatial scene's default) to keep that fade within
        // the 1.5 dB-per-window bound; the click check below does not depend on it.
        var processor = new AcousticLocationProcessor(Rate, 2, crossfadeSeconds: 1.0);
        processor.SetLocation(AcousticLocations.LivingRoom);
        var output = new float[2 * 6 * Rate];
        for (var i = 0; i < output.Length / 2; i++)
        {
            var x = 0.25f * MathF.Sin(2f * MathF.PI * 110f * i / Rate) + 0.25f * MathF.Sin(2f * MathF.PI * 165f * i / Rate);
            output[2 * i] = x;
            output[2 * i + 1] = x;
        }

        //Act
        var block = 2 * 480;
        for (var offset = 0; offset < output.Length; offset += block)
        {
            if (offset == 2 * 2 * Rate)
            {
                processor.SetLocation(AcousticLocations.NextRoomThroughWall);
            }

            if (offset == 2 * 4 * Rate)
            {
                processor.SetLocation(AcousticLocations.LivingRoom);
            }

            processor.Process(output.AsSpan(offset, block), 2);
        }

        var left = new float[output.Length / 2];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = output[2 * i];
        }

        //Assert - 20 ms RMS windows (never peaks): no step between neighbours over 1.5 dB, though the
        // level falls by several dB and comes back.
        var levels = WindowLevels(left, Rate / 50);
        for (var w = 25; w < levels.Length; w++)
        {
            Math.Abs(levels[w] - levels[w - 1]).Should().BeLessThan(1.5, "window {0}", w);
        }

        (levels[90] - levels[190]).Should().BeGreaterThan(5.0);
        Math.Abs(levels[290] - levels[90]).Should().BeLessThan(1.0);

        // And no click: a click is broadband, so it would stand out in the high-passed signal (a second
        // difference, which leaves the low tones some 70 dB down). In 5 ms windows, nothing during or
        // after either crossfade rises more than 6 dB above the loudest window before the first.
        var residual = new float[left.Length];
        for (var i = 2; i < left.Length; i++)
        {
            residual[i] = left[i] - 2f * left[i - 1] + left[i - 2];
        }

        var fine = WindowLevels(residual, Rate / 200);
        var before = 0.0;
        for (var w = 40; w < 400; w++)
        {
            before = Math.Max(before, fine[w]);
        }

        for (var w = 400; w < fine.Length; w++)
        {
            fine[w].Should().BeLessThan(before + 6.0, "5 ms window {0}", w);
        }
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void a_second_location_change_during_a_crossfade_does_not_click_or_jump(double atPortion)
    {
        //Arrange - two low tones in a living room; at 2 s into a tiled bathroom whose direct sound is
        // muffled to a quarter, and part-way through that crossfade on into a small hall.
        var muffled = AcousticLocations.TiledBathroom.WithDryBands(new AcousticBands(0.25f, 0.25f, 0.25f), "Muffled bathroom");
        var processor = new AcousticLocationProcessor(Rate, 2, crossfadeSeconds: 1.0);
        processor.SetLocation(AcousticLocations.LivingRoom);
        var output = TwoLowTones(6);
        var secondAt = 2 * (2 * Rate + (int)Math.Round(atPortion * Rate / 480) * 480);

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            if (offset == 2 * 2 * Rate)
            {
                processor.SetLocation(muffled);
            }

            if (offset == secondAt)
            {
                processor.SetLocation(AcousticLocations.SmallHall);
            }

            processor.Process(output.AsSpan(offset, 2 * 480), 2);
        }

        //Assert
        ShouldChangeSmoothly(Left(output));
    }

    [Fact]
    public void any_number_of_rapid_location_changes_stays_click_free_and_bounded()
    {
        //Arrange - the same tones; from 2 s the location changes every 60 ms through a dozen locations
        // (some twice, some with barriers), then rests.
        var muffled = AcousticLocations.TiledBathroom.WithDryBands(new AcousticBands(0.25f, 0.25f, 0.25f), "Muffled bathroom");
        var sequence = new[]
        {
            muffled, AcousticLocations.SmallHall, AcousticLocations.Cathedral, AcousticLocations.NextRoomThroughWall,
            AcousticLocations.LivingRoom, muffled, AcousticLocations.Underwater, AcousticLocations.Stairwell,
            AcousticLocations.SmallHall, AcousticLocations.ThroughClosedDoor, AcousticLocations.LargeCave, AcousticLocations.LivingRoom,
        };
        var processor = new AcousticLocationProcessor(Rate, 2, crossfadeSeconds: 1.0);
        processor.SetLocation(AcousticLocations.LivingRoom);
        var output = TwoLowTones(7);
        var most = 0;

        //Act
        var changes = 0;
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            var frame = offset / 2;
            if (frame >= 2 * Rate && changes < sequence.Length && (frame - 2 * Rate) % (6 * 480) == 0)
            {
                processor.SetLocation(sequence[changes++]);
            }

            processor.Process(output.AsSpan(offset, 2 * 480), 2);
            most = Math.Max(most, processor.SoundingReverbCount);
        }

        //Assert - nothing clicked, and never more reverbs at once than the fixed pool.
        changes.Should().Be(sequence.Length);
        ShouldChangeSmoothly(Left(output), levelStepDb: 3.0);
        most.Should().BeLessThanOrEqualTo(AcousticLocationProcessor.MaximumSoundingReverbs);
        processor.Location.Should().BeSameAs(AcousticLocations.LivingRoom);
    }

    // Two low tones (which every location here lets through, so the level can be followed window by
    // window), stereo, the given number of seconds.
    private static float[] TwoLowTones(int seconds)
    {
        var output = new float[2 * seconds * Rate];
        for (var i = 0; i < output.Length / 2; i++)
        {
            var x = 0.25f * MathF.Sin(2f * MathF.PI * 110f * i / Rate) + 0.25f * MathF.Sin(2f * MathF.PI * 165f * i / Rate);
            output[2 * i] = x;
            output[2 * i + 1] = x;
        }

        return output;
    }

    private static float[] Left(float[] output)
    {
        var left = new float[output.Length / 2];
        for (var i = 0; i < left.Length; i++)
        {
            left[i] = output[2 * i];
        }

        return left;
    }

    // From 0.5 s on, no 20 ms RMS window steps more than the given dB from its neighbour; and no click:
    // in the high-passed signal (a second difference) no 5 ms window from 2 s on rises more than 6 dB
    // above the loudest window before.
    private static void ShouldChangeSmoothly(float[] left, double levelStepDb = 1.5)
    {
        var levels = WindowLevels(left, Rate / 50);
        for (var w = 25; w < levels.Length; w++)
        {
            Math.Abs(levels[w] - levels[w - 1]).Should().BeLessThan(levelStepDb, "window {0}", w);
        }

        var residual = new float[left.Length];
        for (var i = 2; i < left.Length; i++)
        {
            residual[i] = left[i] - 2f * left[i - 1] + left[i - 2];
        }

        var fine = WindowLevels(residual, Rate / 200);
        var before = double.MinValue;
        for (var w = 40; w < 400; w++)
        {
            before = Math.Max(before, fine[w]);
        }

        for (var w = 400; w < fine.Length; w++)
        {
            fine[w].Should().BeLessThan(before + 6.0, "5 ms window {0}", w);
        }
    }

    [Fact]
    public void an_uninterrupted_location_change_still_renders_its_pinned_values()
    {
        //Arrange - noise in a small room; into the underwater location at 1 s and on into the next room
        // through a wall at 2 s, each crossfade left to finish.
        var processor = new AcousticLocationProcessor(Rate, 2, crossfadeSeconds: 0.5);
        processor.SetLocation(AcousticLocations.SmallRoom);
        var output = Noise(2 * 3 * Rate, 21);

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            var frame = offset / 2;
            if (frame == Rate)
            {
                processor.SetLocation(AcousticLocations.Underwater);
            }

            if (frame == 2 * Rate)
            {
                processor.SetLocation(AcousticLocations.NextRoomThroughWall);
            }

            processor.Process(output.AsSpan(offset, 2 * 480), 2);
        }

        //Assert - the values recorded before rapid changes were reworked, within the cross-platform
        // tolerance (one sample every 4801 frames, and the sum of all).
        var left = Left(output);
        for (var i = 0; i < PinnedValues.Length; i++)
        {
            ((double)left[i * 4801]).Should().BeApproximately(PinnedValues[i], 1e-4, "frame {0}", i * 4801);
        }

        var sum = 0.0;
        foreach (var v in left)
        {
            sum += v;
        }

        sum.Should().BeApproximately(PinnedSum, 1e-3);
    }

    private static readonly double[] PinnedValues =
    {
        -0.08735370635986328d, 0.2830623686313629d, -0.19280600547790527d, -0.1841573268175125d, 0.5933323502540588d,
        0.3792416453361511d, -0.34366166591644287d, 0.48659199476242065d, -0.47552815079689026d, -0.2318428009748459d,
        0.6823288202285767d, 0.4080521762371063d, 0.5878908634185791d, 0.10095024853944778d, -0.14870597422122955d,
        -0.17033489048480988d, -0.1387711763381958d, -0.041644588112831116d, 0.07370257377624512d, 0.0522882342338562d,
        0.25890758633613586d, -0.14607828855514526d, -0.0618787556886673d, 0.04267146438360214d, -0.0034675425849854946d,
        0.0026822651270776987d, 0.004328717943280935d, 0.010951721109449863d, -0.004258741158992052d, 0.0051587726920843124d,
    };

    private const double PinnedSum = -493.2055069623966;

    [Fact]
    public void playing_with_a_barrier_allocates_nothing()
    {
        //Arrange
        var processor = new AcousticLocationProcessor(Rate, 2);
        processor.SetLocation(AcousticLocations.InsideClosedCar);
        var buffer = Noise(2 * 960, 16);
        processor.Process(buffer, 2);
        Action work = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                processor.Process(buffer, 2);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(work);

        //Assert
        allocated.Should().Be(0);
    }

    [Fact]
    public void a_barrier_location_does_not_depend_on_the_block_size()
    {
        //Arrange
        float[] Run(int frames)
        {
            var processor = new AcousticLocationProcessor(Rate, 2);
            processor.SetLocation(AcousticLocations.UnderPillow);
            var buffer = Noise(2 * Rate, 17);
            for (var offset = 0; offset < buffer.Length; offset += 2 * frames)
            {
                processor.Process(buffer.AsSpan(offset, Math.Min(2 * frames, buffer.Length - offset)), 2);
            }

            return buffer;
        }

        //Act + Assert - 256 is the processor's own chunk; 100 and 1000 cut it elsewhere.
        Run(100).Should().Equal(Run(256));
        Run(1000).Should().Equal(Run(256));
    }
}
