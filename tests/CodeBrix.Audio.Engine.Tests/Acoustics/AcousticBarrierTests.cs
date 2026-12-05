using System;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;
using static CodeBrix.Audio.Engine.Tests.Acoustics.AcousticTestSignals;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// <see cref="AcousticBarrier"/> and its DSP (<see cref="AcousticBarrierFilter"/>): the measured magnitude
/// response matches the requested cutoff, slope, level drop and panel resonance; no barrier leaves the
/// sound untouched; glides between barriers stay bounded, settle on the target and do not depend on the
/// block size; silence settles to exact zeros; values are checked; nothing allocates.
/// </summary>
public class AcousticBarrierTests
{
    [Theory]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave6, 4000f, 2f)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave12, 350f, 12f)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave18, 500f, 14f)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave24, 160f, 16f)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave24, 2000f, 0f)]
    public void the_measured_response_is_the_requested_cutoff_slope_and_level(AcousticBarrierSlope slope, float cutoff, float drop)
    {
        //Arrange
        var barrier = new AcousticBarrier(cutoff, slope, drop);
        var response = BarrierImpulseResponse(barrier, 1 << 16);

        //Act + Assert - at the cutoff 3 dB down (plus the drop), and everywhere within 0.1 dB of the
        // Butterworth design while it is above -80 dB.
        Db(Magnitude(response, cutoff)).Should().BeApproximately(-3.01 - drop, 0.1);
        foreach (var ratio in new[] { 0.125, 0.25, 0.5, 0.8, 1.0, 1.25, 2.0, 4.0, 8.0 })
        {
            var hz = cutoff * ratio;
            if (hz > 0.4 * Rate)
            {
                continue;
            }

            var design = Db(AcousticBarrierFilter.DesignMagnitude(barrier, hz, Rate));
            if (design > -80.0)
            {
                Db(Magnitude(response, hz)).Should().BeApproximately(design, 0.1, "at {0} Hz", hz);
            }
        }

        // Well below the cutoff: only the drop.
        Db(Magnitude(response, cutoff / 8.0)).Should().BeApproximately(-drop, 0.1 + 0.1 * (int)slope);
    }

    [Theory]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave6)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave12)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave18)]
    [InlineData(AcousticBarrierSlope.DecibelsPerOctave24)]
    public void each_slope_falls_at_its_rate_per_octave(AcousticBarrierSlope slope)
    {
        //Arrange - a low cutoff, so the octave measured (4x to 8x) is far below Nyquist.
        var barrier = new AcousticBarrier(150f, slope);
        var response = BarrierImpulseResponse(barrier, 1 << 16);

        //Act
        var octave = Db(Magnitude(response, 600.0)) - Db(Magnitude(response, 1200.0));

        //Assert
        octave.Should().BeApproximately(6.0 * (int)slope, 0.6);
        barrier.SlopeDecibelsPerOctave.Should().Be(6 * (int)slope);
    }

    [Fact]
    public void the_panel_resonance_lifts_its_centre_by_its_gain()
    {
        //Arrange
        var plain = new AcousticBarrier(2000f, AcousticBarrierSlope.DecibelsPerOctave12, 6f);
        var resonant = plain.WithPanelResonance(180f, 1.5f, 5f);

        //Act
        var lift = Db(Magnitude(BarrierImpulseResponse(resonant, 1 << 16), 180.0)) - Db(Magnitude(BarrierImpulseResponse(plain, 1 << 16), 180.0));
        var far = Db(Magnitude(BarrierImpulseResponse(resonant, 1 << 16), 30.0)) - Db(Magnitude(BarrierImpulseResponse(plain, 1 << 16), 30.0));

        //Assert
        resonant.HasPanelResonance.Should().BeTrue();
        plain.HasPanelResonance.Should().BeFalse();
        lift.Should().BeApproximately(5.0, 0.15);
        far.Should().BeLessThan(0.5);
    }

    [Fact]
    public void with_no_barrier_the_filter_is_inactive_and_passes_the_sound_untouched()
    {
        //Arrange
        var filter = new AcousticBarrierFilter(Rate);
        var input = Noise(4800, 1);
        var buffer = (float[])input.Clone();

        //Act
        filter.SetTarget(null, 0);
        filter.Process(buffer);

        //Assert
        filter.IsActive.Should().BeFalse();
        buffer.Should().Equal(input);
    }

    [Fact]
    public void gliding_to_no_barrier_ends_inactive_and_untouched()
    {
        //Arrange
        var filter = new AcousticBarrierFilter(Rate);
        filter.SetTarget(new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave24, 20f), 0);
        filter.Process(Noise(4800, 2));

        //Act
        filter.SetTarget(null, 2400);
        filter.Process(Noise(2400, 3));
        var input = Noise(4800, 4);
        var after = (float[])input.Clone();
        filter.Process(after);

        //Assert
        filter.IsActive.Should().BeFalse();
        after.Should().Equal(input);
    }

    [Fact]
    public void a_glide_settles_on_exactly_the_target_response()
    {
        //Arrange - one filter glides from a door to a floor; another is set to the floor at once.
        var door = new AcousticBarrier(900f, AcousticBarrierSlope.DecibelsPerOctave12, 8f, 180f, 1f, 2f);
        var floor = new AcousticBarrier(160f, AcousticBarrierSlope.DecibelsPerOctave24, 16f, 60f, 1.5f, 5f);
        var glided = new AcousticBarrierFilter(Rate);
        glided.SetTarget(door, 0);
        glided.Process(Noise(4800, 5));
        glided.SetTarget(floor, 4800);
        glided.Process(Noise(4800, 6));
        var direct = new AcousticBarrierFilter(Rate);
        direct.SetTarget(floor, 0);

        //Act - the same noise through both; their different histories die away.
        var input = Noise(Rate, 7);
        var a = (float[])input.Clone();
        var b = (float[])input.Clone();
        glided.Process(a);
        direct.Process(b);

        //Assert
        glided.IsGliding.Should().BeFalse();
        var largest = 0f;
        for (var i = Rate / 2; i < Rate; i++)
        {
            largest = MathF.Max(largest, MathF.Abs(a[i] - b[i]));
        }

        largest.Should().BeLessThan(1e-6f);
    }

    [Fact]
    public void rapid_changes_mid_glide_stay_bounded_and_smooth()
    {
        //Arrange - every built-in barrier in turn, changing every 10 ms - much faster than a crossfade.
        var filter = new AcousticBarrierFilter(Rate);
        var input = Noise(4 * Rate, 8, 0.5f);
        var barriers = AcousticLocations.HeardFromInside;

        //Act
        var block = Rate / 100;
        for (var offset = 0; offset < input.Length; offset += block)
        {
            var location = barriers[offset / block % barriers.Count];
            filter.SetTarget(offset / block % 7 == 6 ? null : location.Barrier, Rate / 2);
            filter.Process(input.AsSpan(offset, block));
        }

        //Assert - finite and never louder than the panel resonances and the noise allow.
        input.Should().OnlyContain(v => float.IsFinite(v) && MathF.Abs(v) < 2f);
    }

    [Fact]
    public void the_output_does_not_depend_on_the_block_size()
    {
        //Arrange
        float[] Run(int block)
        {
            var filter = new AcousticBarrierFilter(Rate);
            filter.SetTarget(new AcousticBarrier(700f, AcousticBarrierSlope.DecibelsPerOctave18, 10f, 220f, 2f, 4f), 0);
            var samples = Noise(Rate, 9);
            for (var offset = 0; offset < samples.Length; offset += block)
            {
                filter.Process(samples.AsSpan(offset, Math.Min(block, samples.Length - offset)));
            }

            return samples;
        }

        //Act
        var small = Run(37);
        var large = Run(4096);

        //Assert
        small.Should().Equal(large);
    }

    [Fact]
    public void a_glide_does_not_depend_on_the_block_size_either()
    {
        //Arrange - the change is asked for before any audio; then the glide runs through blocks.
        float[] Run(int block)
        {
            var filter = new AcousticBarrierFilter(Rate);
            filter.SetTarget(new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave12, 6f), 0);
            filter.SetTarget(new AcousticBarrier(3000f, AcousticBarrierSlope.DecibelsPerOctave24, 2f, 300f, 1f, 3f), Rate / 3);
            var samples = Noise(Rate, 10);
            for (var offset = 0; offset < samples.Length; offset += block)
            {
                filter.Process(samples.AsSpan(offset, Math.Min(block, samples.Length - offset)));
            }

            return samples;
        }

        //Act + Assert
        Run(37).Should().Equal(Run(4096));
    }

    [Fact]
    public void silence_after_sound_settles_to_exact_zeros()
    {
        //Arrange
        var filter = new AcousticBarrierFilter(Rate);
        filter.SetTarget(new AcousticBarrier(120f, AcousticBarrierSlope.DecibelsPerOctave24, 10f, 70f, 1.2f, 4f), 0);
        filter.Process(Noise(Rate, 11));

        //Act
        var silence = new float[2 * Rate];
        filter.Process(silence);

        //Assert - the last half second is exact zeros, with no denormals left to slow anything down.
        silence.AsSpan(Rate + Rate / 2).ToArray().Should().OnlyContain(v => v == 0f);
    }

    [Fact]
    public void out_of_range_values_are_refused_when_a_location_is_created()
    {
        //Arrange
        var room = AcousticLocations.SmallRoom;

        //Act + Assert
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(10f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(30000f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f, (AcousticBarrierSlope)5))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave12, -1f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave12, 61f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f, AcousticBarrierSlope.DecibelsPerOctave12, float.NaN))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f).WithPanelResonance(10f, 1f, 3f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f).WithPanelResonance(100f, 0.1f, 3f))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => room.WithBarrier(new AcousticBarrier(500f).WithPanelResonance(100f, 1f, 13f))).Should().Throw<ArgumentOutOfRangeException>();
        room.WithBarrier(new AcousticBarrier(500f).WithPanelResonance(100f, 1f, 12f)).Barrier.Should().NotBeNull();
    }

    [Fact]
    public void a_barrier_is_carried_by_the_location_and_its_copies()
    {
        //Arrange
        var barrier = new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave18, 9f, 120f, 1.1f, 2.5f);

        //Act
        var walled = AcousticLocations.LivingRoom.WithBarrier(barrier, "Living room next door");
        var darker = walled.WithDecayScale(new AcousticBands(1f, 1f, 0.5f), "Darker");
        var cleared = walled.WithBarrier(null);

        //Assert
        walled.Barrier.Should().Be(barrier);
        walled.Name.Should().Be("Living room next door");
        darker.Barrier.Should().Be(barrier);
        walled.ToParameters().Barrier.Should().Be(barrier);
        cleared.Barrier.Should().BeNull();
        AcousticLocations.LivingRoom.Barrier.Should().BeNull();
        AcousticLocation.None.Barrier.Should().BeNull();
    }

    [Fact]
    public void filtering_allocates_nothing_even_while_gliding()
    {
        //Arrange
        var filter = new AcousticBarrierFilter(Rate);
        var buffer = Noise(960, 12);
        var a = new AcousticBarrier(300f, AcousticBarrierSlope.DecibelsPerOctave24, 12f, 100f, 1f, 4f);
        var b = new AcousticBarrier(2000f, AcousticBarrierSlope.DecibelsPerOctave6, 3f);
        filter.SetTarget(a, 0);
        filter.Process(buffer);
        var flip = false;
        Action work = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                if (i % 10 == 0)
                {
                    flip = !flip;
                    filter.SetTarget(flip ? b : a, 4800);
                }

                filter.Process(buffer);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(work);

        //Assert
        allocated.Should().Be(0);
    }

    private static float[] BarrierImpulseResponse(AcousticBarrier barrier, int frames)
    {
        var filter = new AcousticBarrierFilter(Rate);
        filter.SetTarget(barrier, 0);
        var response = Impulse(frames);
        filter.Process(response);
        return response;
    }
}
