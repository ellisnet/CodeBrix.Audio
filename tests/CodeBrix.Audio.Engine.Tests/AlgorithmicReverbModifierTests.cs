using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Editing;
using CodeBrix.Audio.Engine.Editing.Persistence;
using CodeBrix.Audio.Engine.Modifiers;
using CodeBrix.Audio.Engine.Tests.Frozen;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// <see cref="AlgorithmicReverbModifier.ScaleToSampleRate"/>: off by default and then bit-identical to
/// the modifier's original behaviour; on, the reverb is the same size in seconds at every rate; and it
/// is saved in, and read back from, a composition project. Also the two fixes of 2026-12-04 (approved
/// sound changes): the modulated tail keeps ringing at the rate the room size sets, nothing allocates
/// while it is modulated, and a 100 ms pre-delay delays by 100 ms.
/// </summary>
public class AlgorithmicReverbModifierTests
{
    private static readonly int[] Rates = [44100, 48000, 96000];

    [Fact]
    public void scale_to_sample_rate_is_off_by_default()
    {
        //Arrange + Act
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2));

        //Assert
        modifier.ScaleToSampleRate.Should().BeFalse();
        modifier.Core.TuningScale.Should().Be(ReverbTuningScale.Unscaled);
    }

    [Theory]
    [InlineData(22050, 1)]
    [InlineData(48000, 2)]
    [InlineData(96000, 6)]
    public void switched_off_again_before_playback_the_modifier_renders_the_frozen_copys_bits(int sampleRate, int channels)
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(sampleRate, channels);
        var live = new AlgorithmicReverbModifier(format) { RoomSize = 0.8f, PreDelay = 15f };
        var frozen = new FrozenAlgorithmicReverbModifier(format) { RoomSize = 0.8f, PreDelay = 15f };
        live.ScaleToSampleRate = true;
        live.ScaleToSampleRate = false;
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", sampleRate / 2, channels, sampleRate, 5);

        //Act
        var liveOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(live, input, channels, 256);
        var frozenOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(frozen, input, channels, 256);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut, frozenOut, "the output with scaling switched back off");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void at_the_reference_rate_on_and_off_render_the_same_bits(int channels)
    {
        //Arrange - the tunings are sample counts at 44.1 kHz, so scaling them to 44.1 kHz is the identity.
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(ReverbTunings.ReferenceSampleRate, channels);
        var on = new AlgorithmicReverbModifier(format) { ScaleToSampleRate = true, Mix = 0.3f };
        var frozen = new FrozenAlgorithmicReverbModifier(format) { Mix = 0.3f };
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 30000, channels, 44100, 6);

        //Act
        var onOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(on, input, channels, 512);
        var frozenOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(frozen, input, channels, 512);

        //Assert
        FenceSignals.ShouldBeBitIdentical(onOut, frozenOut, "the scaled output at 44.1 kHz");
    }

    [Fact]
    public void on_every_delay_line_is_the_same_length_in_seconds_at_every_rate()
    {
        //Arrange
        var reference = Lines(ReverbTunings.ReferenceSampleRate, scale: true);

        foreach (var rate in Rates)
        {
            //Act
            var lines = Lines(rate, scale: true);

            //Assert - within the one sample a length has to be rounded to.
            for (var i = 0; i < lines.Length; i++)
            {
                lines[i].Should().BeApproximately(reference[i], 1.0 / rate, "line {0} at {1} Hz", i, rate);
            }
        }
    }

    [Fact]
    public void off_the_delay_lines_shrink_in_seconds_as_the_rate_rises()
    {
        //Arrange + Act - the legacy behaviour the setting exists to fix, held so the test above means something.
        var reference = Lines(ReverbTunings.ReferenceSampleRate, scale: false);
        var high = Lines(96000, scale: false);

        //Assert
        for (var i = 0; i < high.Length; i++)
        {
            (high[i] / reference[i]).Should().BeApproximately(44100.0 / 96000.0, 0.001);
        }
    }

    [Fact]
    public void on_the_modulated_lengths_stay_the_same_in_seconds_as_the_lfo_sweeps()
    {
        //Arrange - 2.3 s in, the LFO has swept the combs well away from their resting lengths.
        double[][] swept = new double[Rates.Length][];

        //Act
        for (var r = 0; r < Rates.Length; r++)
        {
            var rate = Rates[r];
            var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 2))
            {
                ScaleToSampleRate = true,
            };
            var silence = new float[rate * 23 / 10 * 2];
            modifier.Process(silence, 2);
            swept[r] = modifier.Core.Tanks.SelectMany(t => t.Combs).Select(c => (double)c.Length / rate).ToArray();
        }

        //Assert - each length is truncated to a whole sample at its own rate.
        for (var r = 1; r < Rates.Length; r++)
        {
            for (var i = 0; i < swept[r].Length; i++)
            {
                swept[r][i].Should().BeApproximately(swept[0][i], 1.0 / Rates[0] + 1.0 / Rates[r]);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void the_pre_delay_is_the_same_in_seconds_either_way(bool scale)
    {
        foreach (var rate in Rates)
        {
            //Arrange
            var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 2))
            {
                ScaleToSampleRate = scale,
                PreDelay = 37f,
            };

            //Act
            var seconds = (double)modifier.Core.PreDelaySamples / rate;

            //Assert
            seconds.Should().BeApproximately(0.037, 1.0 / rate);
        }
    }

    [Fact]
    public void on_the_decay_rate_agrees_at_every_rate_and_off_it_does_not()
    {
        //Arrange + Act - measured on the shared implementation with the modulation off, so that what
        // is measured is the room alone (the modulated tail agrees with it - see
        // the_modulated_tail_decays_at_the_rate_the_room_size_sets).
        var scaled = Rates.Select(rate => DecayDecibelsPerSecond(rate, ReverbTuningScale.ScaledExact)).ToArray();
        var unscaled = Rates.Select(rate => DecayDecibelsPerSecond(rate, ReverbTuningScale.Unscaled)).ToArray();

        //Assert
        scaled[1].Should().BeApproximately(scaled[0], Math.Abs(scaled[0]) * 0.05);
        scaled[2].Should().BeApproximately(scaled[0], Math.Abs(scaled[0]) * 0.05);
        (unscaled[2] / unscaled[0]).Should().BeGreaterThan(1.6, "unscaled, the 96 kHz room is under half the size");
    }

    [Fact]
    public void switching_it_keeps_the_decay_settings_on_the_new_lines()
    {
        //Arrange
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(96000, 2))
        {
            RoomSize = 0.83f,
            Damp = 0.27f,
        };

        //Act
        modifier.ScaleToSampleRate = true;

        //Assert
        foreach (var comb in modifier.Core.Tanks.SelectMany(t => t.Combs))
        {
            comb.Feedback.Should().Be(0.83f);
            comb.Damp.Should().Be(0.27f);
        }
    }

    [Fact]
    public async Task a_project_saved_before_the_setting_existed_loads_with_it_off_and_sounds_the_same()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "old project");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { RoomSize = 0.7f, PreDelay = 20f, Mix = 0.4f });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            // A file written before the property existed simply does not have it.
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var old = Regex.Replace(json, @",?\s*""ScaleToSampleRate"":\s*false", string.Empty);
            old.Should().NotContain("ScaleToSampleRate");
            await File.WriteAllTextAsync(path, old, TestContext.Current.CancellationToken);

            //Act
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();
            var frozen = new FrozenAlgorithmicReverbModifier(format) { RoomSize = 0.7f, PreDelay = 20f, Mix = 0.4f };
            var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", 24000, 2, 48000, 12);

            //Assert
            json.Should().Contain("\"ScaleToSampleRate\": false");
            reverb.ScaleToSampleRate.Should().BeFalse();
            FenceSignals.ShouldBeBitIdentical(
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(reverb, input, 2, 480),
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(frozen, input, 2, 480),
                "the reverb loaded from the old project");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    [Fact]
    public async Task a_project_saved_with_the_setting_on_round_trips_it()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(96000, 2);
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "new project");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { ScaleToSampleRate = true, RoomSize = 0.9f, Damp = 0.2f });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();
            var fresh = new AlgorithmicReverbModifier(format) { ScaleToSampleRate = true, RoomSize = 0.9f, Damp = 0.2f };
            var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 24000, 2, 96000, 13);

            //Assert
            json.Should().Contain("\"ScaleToSampleRate\": true");
            reverb.ScaleToSampleRate.Should().BeTrue();
            reverb.RoomSize.Should().Be(0.9f);
            FenceSignals.ShouldBeBitIdentical(
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(reverb, input, 2, 480),
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(fresh, input, 2, 480),
                "the reverb loaded from the project");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    [Theory]
    [InlineData(44100, false)]
    [InlineData(48000, false)]
    [InlineData(48000, true)]
    [InlineData(96000, true)]
    public void the_modulated_tail_decays_at_the_rate_the_room_size_sets(int rate, bool scale)
    {
        //Arrange - the modifier as anyone uses it (modulation on), against the same room unmodulated.
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 1))
        {
            ScaleToSampleRate = scale,
            RoomSize = 0.85f,
            Damp = 0.2f,
            Wet = 1f,
            Mix = 1f,
        };
        var tail = new float[rate * 5 / 2];
        tail[0] = 1f;

        //Act
        modifier.Process(tail, 1);
        var modulated = Slope(WindowEnergies(tail, rate / 8));
        var unmodulated = DecayDecibelsPerSecond(rate, scale ? ReverbTuningScale.ScaledExact : ReverbTuningScale.Unscaled);

        //Assert - the same decay, and two seconds in the tail is still where that decay puts it (it
        // used to be gone about half a second in).
        modulated.Should().BeApproximately(unmodulated, Math.Abs(unmodulated) * 0.08);
        var late = Rms(tail.AsSpan(2 * rate, rate / 4));
        var early = Rms(tail.AsSpan(rate / 4, rate / 4));
        Db(late / early).Should().BeApproximately(unmodulated * 1.75, 6.0);
    }

    [Fact]
    public void the_modulated_tail_has_no_energy_cliff()
    {
        //Arrange - 50 ms windows; the old modulation emptied a comb at each whole-sample change.
        const int rate = 48000;
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 2))
        {
            RoomSize = 0.9f,
            Damp = 0.3f,
            Wet = 1f,
            Mix = 1f,
            Width = 0f,
        };
        var tail = new float[rate * 3 * 2];
        tail[0] = 1f;
        tail[1] = 1f;

        //Act
        modifier.Process(tail, 2);
        var energies = WindowEnergies(Channel(tail, 2, 0), rate / 20);
        var slopePerWindow = Slope(energies, 20.0) / 20.0;

        //Assert - from 0.2 s on, no window falls more than 3 dB further than the steady decay.
        for (var w = 5; w < energies.Length; w++)
        {
            var drop = 10.0 * Math.Log10(energies[w] / energies[w - 1]);
            drop.Should().BeGreaterThan(slopePerWindow - 3.0, "window {0}", w);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(6, true)]
    public void modulated_processing_allocates_nothing(int channels, bool scale)
    {
        //Arrange - long enough that every comb's length sweeps through many whole samples.
        const int rate = 48000;
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, channels))
        {
            ScaleToSampleRate = scale,
            RoomSize = 0.8f,
            PreDelay = 30f,
        };
        var block = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 4800, channels, rate, 9);
        modifier.Process(block, channels);
        Action tenSeconds = () =>
        {
            for (var i = 0; i < 100; i++)
            {
                modifier.Process(block, channels);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(tenSeconds);

        //Assert
        allocated.Should().Be(0);
    }

    [Theory]
    [InlineData(44100, false)]
    [InlineData(48000, false)]
    [InlineData(96000, true)]
    public void a_pre_delay_of_100_ms_delays_by_100_ms(int rate, bool scale)
    {
        //Arrange - wet only, so the output is the reverb alone; the LFO runs on its own clock either way.
        var delayed = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 1))
        {
            ScaleToSampleRate = scale,
            Wet = 1f,
            PreDelay = 100f,
        };
        var undelayed = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 1))
        {
            ScaleToSampleRate = scale,
            Wet = 1f,
        };
        var hundred = rate / 10;
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", rate / 2, 1, rate, 4);
        var shifted = new float[input.Length + hundred];
        Array.Copy(input, 0, shifted, hundred, input.Length);
        var padded = new float[shifted.Length];
        Array.Copy(input, padded, input.Length);

        //Act
        delayed.Process(padded, 1);
        undelayed.Process(shifted, 1);

        //Assert - the pre-delayed reverb of the input is the reverb of the input 100 ms later.
        delayed.Core.PreDelaySamples.Should().Be(hundred);
        FenceSignals.ShouldBeBitIdentical(padded, shifted, "the reverb pre-delayed by 100 ms");
        padded.AsSpan(0, hundred).ToArray().Should().OnlyContain(v => v == 0f);
    }

    [Fact]
    public void a_location_set_and_cleared_before_playback_leaves_the_freeverb_bits()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        var live = new AlgorithmicReverbModifier(format) { RoomSize = 0.8f, PreDelay = 15f };
        var frozen = new FrozenAlgorithmicReverbModifier(format) { RoomSize = 0.8f, PreDelay = 15f };
        live.Location = AcousticLocations.Cathedral;
        live.Location = null;
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", 24000, 2, 48000, 5);

        //Act
        var liveOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(live, input, 2, 256);
        var frozenOut = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(frozen, input, 2, 256);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut, frozenOut, "the output with the location cleared");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void with_a_location_it_is_the_location_effect_at_the_wet_balance(int channels)
    {
        //Arrange - Wet 0.5 is the location as described: dry and reverb both at full level.
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, channels);
        var modifier = new AlgorithmicReverbModifier(format) { Location = AcousticLocations.Church };
        var reference = new AcousticLocationProcessor(48000, channels);
        reference.SetLocation(AcousticLocations.Church);
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 9600, channels, 48000, 3);

        //Act
        var viaModifier = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(modifier, input, channels, 480);
        var direct = (float[])input.Clone();
        for (var offset = 0; offset < direct.Length; offset += 480 * channels)
        {
            reference.Process(direct.AsSpan(offset, Math.Min(480 * channels, direct.Length - offset)), channels);
        }

        //Assert
        FenceSignals.ShouldBeBitIdentical(viaModifier, direct, "the modifier with a location");
        modifier.Location.Should().BeSameAs(AcousticLocations.Church);
    }

    [Fact]
    public void the_wet_balance_turns_the_reverb_or_the_dry_sound_down()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        var dryOnly = new AlgorithmicReverbModifier(format) { Location = AcousticLocations.Cathedral, Wet = 0f };
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 4800, 2, 48000, 4);

        //Act
        var output = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(dryOnly, input, 2, 480);

        //Assert - Wet 0: the dry sound alone (the cathedral has no direct-sound filter).
        output.Should().Equal(input);
        dryOnly.LocationProcessor.WetGain.Should().Be(0f);
        dryOnly.Wet = 1f;
        dryOnly.LocationProcessor.DryGain.Should().Be(0f);
    }

    [Fact]
    public void switching_between_the_freeverb_tank_and_a_location_while_playing_does_not_click()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        var modifier = new AlgorithmicReverbModifier(format) { RoomSize = 0.7f };
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", 48000, 2, 48000, 6);
        var output = (float[])input.Clone();

        //Act - Freeverb for 0.3 s, a location for 0.4 s, then back.
        for (var offset = 0; offset < output.Length; offset += 960)
        {
            if (offset == 2 * 14400)
            {
                modifier.Location = AcousticLocations.MediumRoom;
            }

            if (offset == 2 * 33600)
            {
                modifier.Location = null;
            }

            modifier.Process(output.AsSpan(offset, 960), 2);
        }

        //Assert - finite, and no sample-to-sample jump far beyond the signal's own.
        output.Should().OnlyContain(v => float.IsFinite(v));
        var largestStep = 0f;
        for (var i = 2; i < output.Length; i += 2)
        {
            largestStep = MathF.Max(largestStep, MathF.Abs(output[i] - output[i - 2]));
        }

        largestStep.Should().BeLessThan(0.2f);
    }

    [Fact]
    public async Task a_built_in_location_is_saved_by_name_and_loads_as_the_same_location()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "located");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { Location = AcousticLocations.TiledBathroom, Wet = 0.4f });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();

            //Assert
            json.Should().Contain("\"Location\": \"Tiled bathroom\"");
            reverb.Location.Should().BeSameAs(AcousticLocations.TiledBathroom);
            reverb.Wet.Should().Be(0.4f);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    [Fact]
    public async Task an_unregistered_location_is_saved_by_value_and_loads_sounding_the_same()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        var custom = AcousticLocations.Canyon.WithDecayScale(new AcousticBands(1f, 0.8f, 0.5f), "My canyon " + Guid.NewGuid());
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "custom");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { Location = custom });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();
            var fresh = new AlgorithmicReverbModifier(format) { Location = custom };
            var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", 24000, 2, 48000, 14);

            //Assert
            json.Should().Contain("\"decayTimes\"").And.Contain(custom.Name);
            reverb.Location.Name.Should().Be(custom.Name);
            reverb.Location.DecayTimes.Should().Be(custom.DecayTimes);
            reverb.Location.Echoes.Should().Equal(custom.Echoes);
            reverb.Location.Surfaces.Floor.Should().BeSameAs(AcousticMaterial.RoughStone);
            FenceSignals.ShouldBeBitIdentical(
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(reverb, input, 2, 480),
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(fresh, input, 2, 480),
                "the location loaded by value");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void with_a_barrier_location_it_is_the_location_effect_with_the_barrier(int channels)
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, channels);
        var modifier = new AlgorithmicReverbModifier(format) { Location = AcousticLocations.ThroughClosedDoor };
        var reference = new AcousticLocationProcessor(48000, channels);
        reference.SetLocation(AcousticLocations.ThroughClosedDoor);
        var plain = new AlgorithmicReverbModifier(format) { Location = AcousticLocations.ThroughClosedDoor.WithBarrier(null) };
        var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("noise", 9600, channels, 48000, 15);

        //Act
        var viaModifier = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(modifier, input, channels, 480);
        var withoutBarrier = AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(plain, input, channels, 480);
        var direct = (float[])input.Clone();
        for (var offset = 0; offset < direct.Length; offset += 480 * channels)
        {
            reference.Process(direct.AsSpan(offset, Math.Min(480 * channels, direct.Length - offset)), channels);
        }

        //Assert - the same bits as the location effect, and quieter than the same room without the door.
        FenceSignals.ShouldBeBitIdentical(viaModifier, direct, "the modifier with a barrier location");
        Rms(viaModifier).Should().BeLessThan(Rms(withoutBarrier) * 0.5);
    }

    [Fact]
    public async Task a_location_with_a_barrier_is_saved_by_value_and_loads_sounding_the_same()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        var custom = AcousticLocations.SmallRoom.WithBarrier(
            new AcousticBarrier(250f, AcousticBarrierSlope.DecibelsPerOctave24, 15f, 70f, 1.5f, 4f), "Flat below " + Guid.NewGuid());
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "barrier");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { Location = custom });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);

            //Act
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverb = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().Single();
            var fresh = new AlgorithmicReverbModifier(format) { Location = custom };
            var input = AlgorithmicReverbModifierFrozenCopyTests.Interleaved("music", 24000, 2, 48000, 16);

            //Assert
            json.Should().Contain("\"barrier\"");
            reverb.Location.Barrier.Should().Be(custom.Barrier);
            FenceSignals.ShouldBeBitIdentical(
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(reverb, input, 2, 480),
                AlgorithmicReverbModifierFrozenCopyTests.RenderInBlocks(fresh, input, 2, 480),
                "the barrier location loaded by value");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    [Fact]
    public async Task a_project_without_a_location_or_naming_an_unknown_one_loads_with_none()
    {
        //Arrange
        var format = AlgorithmicReverbModifierFrozenCopyTests.Format(48000, 2);
        using var engine = new MiniAudioEngine();
        var path = TempProjectPath();
        try
        {
            var composition = new Composition(engine, format, "plain");
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { RoomSize = 0.6f });
            composition.Modifiers.Add(new AlgorithmicReverbModifier(format) { Location = AcousticLocations.Forest });
            await CompositionProjectManager.SaveProjectAsync(engine, composition, path);
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(path, json.Replace("\"Forest\"", "\"Nowhere at all\""), TestContext.Current.CancellationToken);

            //Act
            var (loaded, _) = await CompositionProjectManager.LoadProjectAsync(engine, format, path);
            var reverbs = loaded.Modifiers.OfType<AlgorithmicReverbModifier>().ToArray();

            //Assert
            json.Split("\"Location\"").Length.Should().Be(2, "only the second reverb writes a location");
            reverbs.Should().HaveCount(2);
            reverbs[0].Location.Should().BeNull();
            reverbs[0].RoomSize.Should().Be(0.6f);
            reverbs[1].Location.Should().BeNull();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path), recursive: true);
        }
    }

    // Every comb and all-pass length of a stereo modifier, in seconds.
    private static double[] Lines(int rate, bool scale)
    {
        var modifier = new AlgorithmicReverbModifier(AlgorithmicReverbModifierFrozenCopyTests.Format(rate, 2))
        {
            ScaleToSampleRate = scale,
        };

        return modifier.Core.Tanks
            .SelectMany(t => t.Combs.Select(c => c.Length).Concat(t.AllPasses.Select(a => a.Length)))
            .Select(length => (double)length / rate)
            .ToArray();
    }

    // The slope of the energy decay of an impulse, in dB a second, fitted from 0.25 s to 2.25 s.
    private static double DecayDecibelsPerSecond(int rate, ReverbTuningScale scale)
    {
        var reverb = new Reverberator(new ReverbConfiguration(
            ReverbArrangement.PerChannel, rate, 1, scale, FlushDenormals: false, Modulation: false, PreDelay: true));
        reverb.SetDecay(0.85f, 0.2f);
        reverb.Wet = 1f;
        reverb.Mix = 1f;

        var tail = new float[rate * 5 / 2];
        for (var i = 0; i < tail.Length; i++)
        {
            tail[i] = reverb.ProcessInsert(i == 0 ? 1f : 0f, 0);
        }

        return Slope(WindowEnergies(tail, rate / 8));
    }

    // The energy in consecutive windows.
    private static double[] WindowEnergies(float[] signal, int window)
    {
        var energy = new double[signal.Length / window];
        for (var i = 0; i < energy.Length * window; i++)
        {
            energy[i / window] += (double)signal[i] * signal[i];
        }

        return energy;
    }

    // Least-squares slope, in dB a second, of the windows' levels (eighth-second windows unless
    // told otherwise), leaving out the first two windows and the last two.
    private static double Slope(double[] energy, double windowsPerSecond = 8.0)
    {
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        var n = 0;
        for (var w = 2; w < energy.Length - 2; w++)
        {
            var x = (w + 0.5) / windowsPerSecond;
            var y = 10.0 * Math.Log10(energy[w]);
            sx += x; sy += y; sxx += x * x; sxy += x * y; n++;
        }

        return (n * sxy - sx * sy) / (n * sxx - sx * sx);
    }

    private static double Rms(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (var v in samples)
        {
            sum += (double)v * v;
        }

        return Math.Sqrt(sum / samples.Length);
    }

    private static double Db(double ratio) => 20.0 * Math.Log10(ratio);

    private static float[] Channel(float[] interleaved, int channels, int channel)
    {
        var result = new float[interleaved.Length / channels];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = interleaved[i * channels + channel];
        }

        return result;
    }

    // A project file in a fresh directory of its own, since saving may write a media folder beside it.
    private static string TempProjectPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "codebrix-reverb-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "project.json");
    }
}
