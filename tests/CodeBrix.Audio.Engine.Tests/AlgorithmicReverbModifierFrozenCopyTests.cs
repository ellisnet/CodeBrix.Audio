using System;
using System.Collections.Generic;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Midi.Structs;
using CodeBrix.Audio.Engine.Modifiers;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Engine.Tests.Frozen;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// The bit-identity fence for <see cref="AlgorithmicReverbModifier"/>: the live modifier against a
/// frozen copy of the code it had before its Freeverb was merged with CodeBrix.Audio's
/// <c>Synth.Reverb</c> into one shared implementation.
/// </summary>
/// <remarks>
/// Same machine, same inputs, same calls - so the same BITS, on any platform. The modifier keeps its
/// legacy behaviour exactly with its sample-rate scaling off, which
/// is the default and the only setting the frozen copy knows, so every case here leaves it off. Saved
/// composition projects reach this exact path.
/// </remarks>
public class AlgorithmicReverbModifierFrozenCopyTests
{
    public static IEnumerable<object[]> Cases()
    {
        int[] rates = [22050, 44100, 48000, 96000];
        int[] channelCounts = [1, 2, 6];

        // Wet, RoomSize, Damp, Width, PreDelay, Mix.
        float[][] settings =
        [
            [0.5f, 0.5f, 0.5f, 1f, 0f, 0.5f],
            [0.8f, 0.9f, 0.2f, 0.5f, 10f, 0.3f],
            [1f, 0.7f, 0.4f, 1f, 37.5f, 1f],
            [0.35f, 0.3f, 0.8f, 0f, 100f, 0f],
            [0f, 1f, 1f, 0.75f, 2.5f, 0.6f],
        ];

        foreach (var rate in rates)
        {
            foreach (var channels in channelCounts)
            {
                for (var s = 0; s < settings.Length; s++)
                {
                    var kind = FenceSignals.Kinds[(s + channels) % FenceSignals.Kinds.Length];
                    yield return [rate, channels, kind, s, settings[s]];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void the_live_modifier_renders_the_frozen_copys_bits(
        int sampleRate, int channels, string kind, int settingsIndex, float[] settings)
    {
        //Arrange
        var format = Format(sampleRate, channels);
        var live = new AlgorithmicReverbModifier(format);
        var frozen = new FrozenAlgorithmicReverbModifier(format);
        Apply(live, settings);
        Apply(frozen, settings);
        var input = Interleaved(kind, sampleRate * 3 / 4, channels, sampleRate, 40 + settingsIndex);

        //Act
        var liveOut = RenderInBlocks(live, input, channels, 512);
        var frozenOut = RenderInBlocks(frozen, input, channels, 512);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut, frozenOut, $"the {channels}-channel output at {sampleRate} Hz");
    }

    [Theory]
    [InlineData(22050, 1)]
    [InlineData(44100, 2)]
    [InlineData(48000, 6)]
    [InlineData(96000, 2)]
    public void varied_blocks_and_mid_stream_changes_render_the_frozen_copys_bits(int sampleRate, int channels)
    {
        //Arrange
        var format = Format(sampleRate, channels);
        var live = new AlgorithmicReverbModifier(format);
        var frozen = new FrozenAlgorithmicReverbModifier(format);
        var input = Interleaved("music", sampleRate, channels, sampleRate, 8);

        //Act
        var liveOut = Script(live, input, channels);
        var frozenOut = Script(frozen, input, channels);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut, frozenOut, "the scripted output");
        Read(live).Should().Equal(Read(frozen));
    }

    [Theory]
    [InlineData(2, 6)]
    [InlineData(6, 2)]
    [InlineData(1, 2)]
    public void a_buffer_with_another_channel_count_renders_the_frozen_copys_bits(int formatChannels, int bufferChannels)
    {
        //Arrange
        var format = Format(48000, formatChannels);
        var live = new AlgorithmicReverbModifier(format) { PreDelay = 12f, Mix = 0.4f };
        var frozen = new FrozenAlgorithmicReverbModifier(format) { PreDelay = 12f, Mix = 0.4f };
        var input = Interleaved("noise", 24000, bufferChannels, 48000, 3);

        //Act
        var liveOut = RenderInBlocks(live, input, bufferChannels, 480);
        var frozenOut = RenderInBlocks(frozen, input, bufferChannels, 480);
        var liveOutside = new[] { live.ProcessSample(0.5f, -1), live.ProcessSample(0.5f, 8), live.ProcessSample(0.25f, formatChannels) };
        var frozenOutside = new[] { frozen.ProcessSample(0.5f, -1), frozen.ProcessSample(0.5f, 8), frozen.ProcessSample(0.25f, formatChannels) };

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut, frozenOut, "the mismatched-buffer output");
        FenceSignals.ShouldBeBitIdentical(liveOutside, frozenOutside, "samples on channels the format does not have");
    }

    [Fact]
    public void out_of_range_settings_clamp_to_the_frozen_copys_values()
    {
        //Arrange
        var format = Format(44100, 2);
        var live = new AlgorithmicReverbModifier(format);
        var frozen = new FrozenAlgorithmicReverbModifier(format);

        //Act
        var defaults = (Read(live), Read(frozen));
        Apply(live, [3f, -1f, 9f, -4f, 250f, 1.5f]);
        Apply(frozen, [3f, -1f, 9f, -4f, 250f, 1.5f]);

        //Assert
        defaults.Item1.Should().Equal(defaults.Item2);
        Read(live).Should().Equal(Read(frozen));
        live.Name.Should().Be(frozen.Name);
        live.Enabled.Should().Be(frozen.Enabled);
    }

    internal static AudioFormat Format(int sampleRate, int channels) =>
        new AudioFormat { Format = SampleFormat.F32, Channels = channels, SampleRate = sampleRate };

    internal static float[] Interleaved(string kind, int frames, int channels, int sampleRate, int seed)
    {
        var data = new float[frames * channels];

        for (var c = 0; c < channels; c++)
        {
            var channel = FenceSignals.Make(kind, frames, sampleRate, seed + c);
            var gain = 1f - 0.1f * c;
            for (var i = 0; i < frames; i++)
            {
                data[i * channels + c] = channel[i] * gain;
            }
        }

        return data;
    }

    internal static float[] RenderInBlocks(Abstracts.SoundModifier modifier, float[] input, int channels, int blockFrames)
    {
        var output = (float[])input.Clone();
        var block = blockFrames * channels;

        for (var offset = 0; offset < output.Length; offset += block)
        {
            modifier.Process(output.AsSpan(offset, Math.Min(block, output.Length - offset)), channels);
        }

        return output;
    }

    private static float[] Script(Abstracts.SoundModifier modifier, float[] input, int channels)
    {
        int[] frameSizes = [1, 3, 64, 511, 1024, 17, 256, 2048];
        var output = (float[])input.Clone();
        var offset = 0;
        var step = 0;

        while (offset < output.Length)
        {
            var count = Math.Min(frameSizes[step % frameSizes.Length] * channels, output.Length - offset);

            switch (step)
            {
                case 4: Set(modifier, m => m.RoomSize = 0.85f, f => f.RoomSize = 0.85f); break;
                case 6: Set(modifier, m => m.PreDelay = 20f, f => f.PreDelay = 20f); break;
                case 9: modifier.ProcessMidiMessage(new MidiMessage(0xB0, 91, 100)); break;
                case 11: modifier.ProcessMidiMessage(new MidiMessage(0xB0, 93, 30)); break;
                case 13: modifier.ProcessMidiMessage(new MidiMessage(0xB0, 12, 127)); break;
                case 15: modifier.ProcessMidiMessage(new MidiMessage(0xB0, 13, 64)); break;
                case 17: modifier.ProcessMidiMessage(new MidiMessage(0xB0, 7, 64)); break;
                case 18: modifier.ProcessMidiMessage(new MidiMessage(0x90, 60, 100)); break;
                case 20: Set(modifier, m => { m.Width = 0.3f; m.Mix = 0.9f; m.Wet = 0.7f; }, f => { f.Width = 0.3f; f.Mix = 0.9f; f.Wet = 0.7f; }); break;
                case 22: modifier.Enabled = false; break;
                case 24: modifier.Enabled = true; break;
                case 26: Set(modifier, m => { m.Damp = 0.05f; m.PreDelay = 0f; }, f => { f.Damp = 0.05f; f.PreDelay = 0f; }); break;
                case 29: Set(modifier, m => m.PreDelay = 100f, f => f.PreDelay = 100f); break;
            }

            modifier.Process(output.AsSpan(offset, count), channels);

            offset += count;
            step++;
        }

        return output;
    }

    private static void Set(
        Abstracts.SoundModifier modifier, Action<AlgorithmicReverbModifier> live, Action<FrozenAlgorithmicReverbModifier> frozen)
    {
        if (modifier is AlgorithmicReverbModifier l)
        {
            live(l);
        }
        else
        {
            frozen((FrozenAlgorithmicReverbModifier)modifier);
        }
    }

    private static void Apply(AlgorithmicReverbModifier modifier, float[] s)
    {
        modifier.Wet = s[0]; modifier.RoomSize = s[1]; modifier.Damp = s[2];
        modifier.Width = s[3]; modifier.PreDelay = s[4]; modifier.Mix = s[5];
    }

    private static void Apply(FrozenAlgorithmicReverbModifier modifier, float[] s)
    {
        modifier.Wet = s[0]; modifier.RoomSize = s[1]; modifier.Damp = s[2];
        modifier.Width = s[3]; modifier.PreDelay = s[4]; modifier.Mix = s[5];
    }

    private static int[] Read(AlgorithmicReverbModifier m) =>
        Bits(m.Wet, m.RoomSize, m.Damp, m.Width, m.PreDelay, m.Mix);

    private static int[] Read(FrozenAlgorithmicReverbModifier m) =>
        Bits(m.Wet, m.RoomSize, m.Damp, m.Width, m.PreDelay, m.Mix);

    private static int[] Bits(params float[] values) => Array.ConvertAll(values, BitConverter.SingleToInt32Bits);
}
