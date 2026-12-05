using System;
using System.Linq;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;
using static CodeBrix.Audio.Engine.Tests.Acoustics.AcousticTestSignals;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// The location arrangement of the one reverb (<see cref="ReverbLocationStages"/>): decay per band,
/// level, echoes, resonances, convolution, hybrid, decorrelation, and no allocation while it runs.
/// </summary>
public class ReverbLocationStagesTests
{
    [Theory]
    [InlineData(1.2f, 1.0f, 0.6f)]
    [InlineData(2.5f, 1.8f, 0.9f)]
    [InlineData(0.8f, 1.6f, 1.2f)]
    [InlineData(4.0f, 3.0f, 1.5f)]
    public void the_measured_decay_time_per_band_is_the_one_asked_for(float low, float mid, float high)
    {
        //Arrange - the tank alone: no early reflections, echoes or resonances.
        var location = AcousticLocation.Create("rt60 " + Guid.NewGuid(), new AcousticLocationParameters
        {
            DecayTimes = new AcousticBands(low, mid, high),
            PreDelaySeconds = 0.03f,
            EarlyReflectionLevel = 0f,
            WetLevel = 0.5f,
        });

        //Act - measured the standard way: band-filtered Schroeder integration, T20 extended to 60 dB.
        var response = ImpulseResponse(location, (int)((low > mid ? low : mid) * 1.4f * Rate) + Rate / 2);
        var measured = ReverbDecayAnalysis.DecayTimes(response[0], Rate);

        //Assert - within 15%.
        measured.Low.Should().BeApproximately(low, low * 0.15f);
        measured.Mid.Should().BeApproximately(mid, mid * 0.15f);
        measured.High.Should().BeApproximately(high, high * 0.15f);
    }

    [Theory]
    [InlineData(0.2f, 1.5f, 0.3f)]
    [InlineData(0.6f, 0.5f, 0.3f)]
    [InlineData(1.0f, 3.0f, 0.3f)]
    [InlineData(0.5f, 1.5f, 0f)]
    [InlineData(0.5f, 0.8f, 1f)]
    public void the_tails_energy_is_the_wet_level_squared(float wet, float decay, float modulation)
    {
        //Arrange
        var location = AcousticLocation.Create("level " + Guid.NewGuid(), new AcousticLocationParameters
        {
            DecayTimes = new AcousticBands(decay * 1.2f, decay, decay * 0.6f),
            EarlyReflectionLevel = 0f,
            WetLevel = wet,
            Modulation = modulation,
        });

        //Act
        var response = ImpulseResponse(location, (int)(decay * 2.5f * Rate));

        //Assert - within 1.5 dB, on each side.
        foreach (var channel in response)
        {
            Db(Math.Sqrt(Energy(channel)) / wet).Should().BeInRange(-1.5, 1.5);
        }
    }

    [Fact]
    public void the_tail_starts_at_the_pre_delay()
    {
        //Arrange
        var location = AcousticLocation.Create("pre " + Guid.NewGuid(), new AcousticLocationParameters
        {
            PreDelaySeconds = 0.08f,
            DecayTimes = AcousticBands.All(1f),
            EarlyReflectionLevel = 0f,
        });

        //Act
        var response = ImpulseResponse(location, Rate / 2);
        var first = Array.FindIndex(response[0], v => MathF.Abs(v) > 1e-9f);

        //Assert - the diffusers smear the onset by a few samples at most.
        first.Should().BeInRange((int)(0.08f * Rate) - 2, (int)(0.08f * Rate) + 8);
    }

    [Fact]
    public void an_echo_arrives_at_its_delay_and_repeats_at_multiples_of_it()
    {
        //Arrange - an echo alone (no tank: wet level 0), undamped.
        var parameters = new AcousticLocationParameters { WetLevel = 0f, EarlyReflectionLevel = 0f };
        parameters.Echoes.Add(new AcousticEcho(0.25f, 0.5f, Damping: 0f, Feedback: 0.5f));
        var location = AcousticLocation.Create("echo " + Guid.NewGuid(), parameters);

        //Act
        var response = ImpulseResponse(location, Rate, channels: 1);
        var peaks = response[0].Select((v, i) => (v, i)).Where(p => MathF.Abs(p.v) > 1e-6f).Select(p => p.i).ToArray();

        //Assert
        peaks.Should().Equal(Rate / 4, Rate / 2, 3 * Rate / 4);
        response[0][Rate / 4].Should().BeApproximately(0.5f, 1e-6f);
        response[0][Rate / 2].Should().BeApproximately(0.25f, 1e-6f);
    }

    [Fact]
    public void a_damped_echo_loses_treble_but_keeps_its_timing()
    {
        //Arrange
        var parameters = new AcousticLocationParameters { WetLevel = 0f, EarlyReflectionLevel = 0f };
        parameters.Echoes.Add(new AcousticEcho(0.1f, 0.5f, Damping: 0.6f));
        var location = AcousticLocation.Create("damped " + Guid.NewGuid(), parameters);

        //Act
        var response = ImpulseResponse(location, Rate / 2, channels: 1)[0];
        var peak = Array.IndexOf(response, response.Max());

        //Assert
        peak.Should().Be(Rate / 10);
        Magnitude(response, 8000).Should().BeLessThan(Magnitude(response, 200) * 0.5);
    }

    [Fact]
    public void resonances_peak_at_the_rooms_mode_frequencies()
    {
        //Arrange - a small hard room's resonances alone.
        var room = new AcousticRoom(3.5f, 2.4f, 5.3f, AcousticSurfaces.All(AcousticMaterial.Concrete));
        var fromRoom = AcousticLocation.FromRoom("modes " + Guid.NewGuid(), room);
        var location = fromRoom.With(p => { p.WetLevel = 0f; p.EarlyReflectionLevel = 0f; });
        var modes = room.AxialModeFrequencies(160f).Where(f => f >= 30f).Take(4).ToArray();

        //Act
        var response = ImpulseResponse(location, 4 * Rate, channels: 1)[0];

        //Assert - each mode is the spectral peak of the 10% either side of it, within 2% of its computed
        // frequency, and stands well above the dip beside it.
        modes.Should().NotBeEmpty();
        foreach (var f in modes)
        {
            var best = 0.0;
            var at = 0.0;
            var lowest = double.MaxValue;
            for (var probe = f * 0.9; probe <= f * 1.1; probe += 0.25)
            {
                var m = Magnitude(response, probe);
                lowest = Math.Min(lowest, m);
                if (m > best)
                {
                    best = m;
                    at = probe;
                }
            }

            at.Should().BeApproximately(f, f * 0.02, "the mode at {0:F1} Hz", f);
            best.Should().BeGreaterThan(3.0 * lowest, "the mode at {0:F1} Hz stands out", f);
        }
    }

    [Theory]
    [InlineData(100, 1)]
    [InlineData(1000, 1)]
    [InlineData(3000, 2)]
    public void convolution_equals_direct_convolution(int length, int irChannels)
    {
        //Arrange - a short response (and longer ones, through the partitioned remainder).
        var left = Noise(length, 7, 0.3f);
        var right = Noise(length, 8, 0.3f);
        var ir = irChannels == 1 ? AcousticImpulseResponse.FromSamples(left, Rate) : AcousticImpulseResponse.FromSamples(left, right, Rate);
        var location = AcousticLocation.FromImpulseResponse("conv " + Guid.NewGuid(), ir).WithWetLevel(1f);
        var input = Noise(5000, 9, 0.5f);

        //Act
        var output = Render(new ReverbLocationStages(location, Rate, 2, renderEarlyReflections: false), input, 2);

        //Assert - against the textbook sum, with the response normalised to unit mean energy.
        var scale = 1.0 / Math.Sqrt((Energy(left) + (irChannels == 2 ? Energy(right) : Energy(left))) / 2.0);
        for (var ch = 0; ch < 2; ch++)
        {
            var h = ch == 0 || irChannels == 1 ? left : right;
            for (var n = 0; n < input.Length; n += 7)
            {
                double sum = 0;
                for (var k = 0; k < h.Length && k <= n; k++)
                {
                    sum += h[k] * (double)input[n - k];
                }

                output[ch][n].Should().BeApproximately((float)(sum * scale), 2e-4f, "sample {0} on channel {1}", n, ch);
            }
        }
    }

    [Fact]
    public void a_hybrid_carries_the_responses_level_through_the_transition()
    {
        //Arrange - a synthetic response; the hybrid hands over to the tank at 80 ms.
        var ir = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(1.6f, 1.4f, 0.9f), Rate, stereo: true, seed: 5, preDelaySeconds: 0.005f);
        var convolution = AcousticLocation.FromImpulseResponse("whole " + Guid.NewGuid(), ir);
        var hybrid = AcousticLocation.FromImpulseResponse("hybrid " + Guid.NewGuid(), ir, 0.08f);
        var frames = Rate / 2;

        //Act - noise through each, so the levels are steady enough to compare.
        var input = Noise(Rate * 3, 11, 0.5f);
        var whole = Render(new ReverbLocationStages(convolution, Rate, 2, false), input, 2);
        var mixed = Render(new ReverbLocationStages(hybrid, Rate, 2, false), input, 2);
        var impulseWhole = ImpulseResponse(convolution, frames);
        var impulseHybrid = ImpulseResponse(hybrid, frames);

        //Assert - steady level within 1 dB; the impulse envelope (20 ms windows, both ears) within 3 dB
        // of the response's own through the transition and overlap, with no dip or bump.
        var steady = Db(Rms(mixed[0].AsSpan(Rate, 2 * Rate)) / Rms(whole[0].AsSpan(Rate, 2 * Rate)));
        steady.Should().BeInRange(-1.0, 1.0);
        var window = Rate / 50;
        for (var w = 2; w < 12; w++)
        {
            var a = Energy(impulseWhole[0].AsSpan(w * window, window)) + Energy(impulseWhole[1].AsSpan(w * window, window));
            var b = Energy(impulseHybrid[0].AsSpan(w * window, window)) + Energy(impulseHybrid[1].AsSpan(w * window, window));
            (10.0 * Math.Log10(b / a)).Should().BeInRange(-3.0, 3.0, "window {0} ({1} ms)", w, w * 20);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void the_wet_channels_are_decorrelated(int channels)
    {
        //Arrange
        var location = AcousticLocations.ConcertHall.WithEarlyReflectionLevel(0f);

        //Act - the steady reverb of noise.
        var output = Render(new ReverbLocationStages(location, Rate, channels, false), Noise(3 * Rate, 3), channels);

        //Assert
        for (var a = 0; a < channels; a++)
        {
            for (var b = a + 1; b < channels; b++)
            {
                Math.Abs(Correlation(output[a].AsSpan(Rate), output[b].AsSpan(Rate))).Should().BeLessThan(0.2, "channels {0} and {1}", a, b);
            }
        }
    }

    [Fact]
    public void width_zero_makes_the_wet_channels_identical()
    {
        //Arrange
        var location = AcousticLocations.SmallHall.WithWidth(0f);

        //Act
        var output = ImpulseResponse(location, Rate);

        //Assert
        output[0].Should().Equal(output[1]);
    }

    [Fact]
    public void the_tank_delay_lines_are_distinct_primes()
    {
        //Arrange + Act
        var stages = new ReverbLocationStages(AcousticLocations.Cathedral, Rate, 2, false);
        var lengths = stages.Tank.Lengths;

        //Assert
        lengths.Should().OnlyHaveUniqueItems();
        lengths.Should().BeInAscendingOrder();
        foreach (var length in lengths)
        {
            Enumerable.Range(2, (int)Math.Sqrt(length) - 1).Should().NotContain(d => length % d == 0, "{0} is prime", length);
        }
    }

    [Fact]
    public void processing_allocates_nothing()
    {
        //Arrange - every stage at once: early reflections, tank, echoes, resonances; and a hybrid.
        var busy = AcousticLocations.SmallCave.WithEchoes(new AcousticEcho(0.3f, 0.3f, 0.3f, 0.4f));
        var ir = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(1f, 0.8f, 0.4f), Rate);
        var stages = new[]
        {
            new ReverbLocationStages(busy, Rate, 2, true),
            new ReverbLocationStages(AcousticLocation.FromImpulseResponse("h" + Guid.NewGuid(), ir, 0.05f), Rate, 2, true),
        };
        var input = Noise(4800, 2);
        var outputs = new[] { new float[4800], new float[4800] };
        foreach (var s in stages)
        {
            s.Process(input, outputs, 0, input.Length);
        }

        Action work = () =>
        {
            for (var i = 0; i < 10; i++)
            {
                foreach (var s in stages)
                {
                    s.Process(input, outputs, 0, input.Length);
                }
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(work);

        //Assert
        allocated.Should().Be(0);
    }

    [Fact]
    public void the_output_is_the_same_however_it_is_blocked()
    {
        //Arrange
        var location = AcousticLocations.Church;
        var input = Noise(Rate, 4);
        var whole = new ReverbLocationStages(location, Rate, 2, true);
        var pieces = new ReverbLocationStages(location, Rate, 2, true);

        //Act
        var a = Render(whole, input, 2);
        var b = new[] { new float[input.Length], new float[input.Length] };
        int[] sizes = [1, 31, 256, 1000, 7, 4096];
        var offset = 0;
        var step = 0;
        while (offset < input.Length)
        {
            var n = Math.Min(sizes[step++ % sizes.Length], input.Length - offset);
            pieces.Process(input.AsSpan(offset, n), b, offset, n);
            offset += n;
        }

        //Assert
        b[0].Should().Equal(a[0]);
        b[1].Should().Equal(a[1]);
    }
}
