using System;
using System.Collections.Generic;
using CodeBrix.Audio.Synth;
using CodeBrix.Audio.Tests.Frozen;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth;

/// <summary>
/// The bit-identity fence for <see cref="Reverb"/>: the live type against a frozen copy of the code it
/// had before the two Freeverbs became one shared implementation.
/// </summary>
/// <remarks>
/// Same machine, same inputs, same calls - so the two must produce the same BITS, on any platform.
/// That is stricter than a pinned render and cares nothing for which maths library the machine has.
/// Every SoundFont synthesizer, General MIDI synthesizer and Decent Sampler reverb render goes through
/// this type, which is why the fence covers rates, settings, block shapes, mid-stream changes and
/// <see cref="Reverb.Mute"/>.
/// </remarks>
public class ReverbFrozenCopyTests
{
    public static IEnumerable<object[]> Cases()
    {
        int[] rates = [22050, 44100, 48000, 96000];

        // RoomSize, Damp, Wet, Width - the default, the Decent Sampler effect's setting, both extremes,
        // and two in between.
        float[][] settings =
        [
            [0.5f, 0.5f, 1f / 3f, 1f],
            [0.7f, 0.3f * 0.375f / 0.4f, 1f / 3f, 1f],
            [0.8f, 0.3f, 0.5f, 0.7f],
            [0f, 0f, 1f, 0f],
            [1f, 1f, 0.2f, 1f],
            [0.95f, 0.05f, 0.9f, 0.35f],
        ];

        foreach (var rate in rates)
        {
            foreach (var kind in FenceSignals.Kinds)
            {
                for (var s = 0; s < settings.Length; s++)
                {
                    yield return [rate, kind, settings[s][0], settings[s][1], settings[s][2], settings[s][3]];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void the_live_reverb_renders_the_frozen_copys_bits(
        int sampleRate, string kind, float roomSize, float damp, float wet, float width)
    {
        //Arrange
        var live = new Reverb(sampleRate) { RoomSize = roomSize, Damp = damp, Wet = wet, Width = width };
        var frozen = new FrozenReverb(sampleRate) { RoomSize = roomSize, Damp = damp, Wet = wet, Width = width };
        var input = FenceSignals.Make(kind, sampleRate * 3 / 2, sampleRate);

        // The send bus is scaled by InputGain on its way in, exactly as the synthesizers do.
        for (var i = 0; i < input.Length; i++)
        {
            input[i] *= live.InputGain;
        }

        //Act
        var (liveLeft, liveRight) = RenderWhole(input, 64, (i, l, r) => live.Process(i, l, r));
        var (frozenLeft, frozenRight) = RenderWhole(input, 64, (i, l, r) => frozen.Process(i, l, r));

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveLeft, frozenLeft, "the left wet output");
        FenceSignals.ShouldBeBitIdentical(liveRight, frozenRight, "the right wet output");
    }

    [Theory]
    [InlineData(22050)]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void the_settings_read_back_the_same_bits(int sampleRate)
    {
        //Arrange
        var live = new Reverb(sampleRate);
        var frozen = new FrozenReverb(sampleRate);

        //Act
        var defaults = Read(live);
        var frozenDefaults = Read(frozen);

        live.RoomSize = 0.83f; live.Damp = 0.17f; live.Wet = 0.61f; live.Width = 0.29f;
        frozen.RoomSize = 0.83f; frozen.Damp = 0.17f; frozen.Wet = 0.61f; frozen.Width = 0.29f;

        //Assert
        Bits(defaults).Should().Equal(Bits(frozenDefaults));
        Bits(Read(live)).Should().Equal(Bits(Read(frozen)));
    }

    [Theory]
    [InlineData(22050, "music")]
    [InlineData(44100, "noise")]
    [InlineData(48000, "music")]
    [InlineData(96000, "impulse")]
    public void varied_blocks_mid_stream_changes_and_mute_render_the_frozen_copys_bits(int sampleRate, string kind)
    {
        //Arrange
        var live = new Reverb(sampleRate);
        var frozen = new FrozenReverb(sampleRate);
        var input = FenceSignals.Make(kind, sampleRate * 2, sampleRate, seed: 77);

        //Act
        var liveOut = Script(input, live.Process, () => live.Mute(), (r, d, w, wd) =>
        {
            live.RoomSize = r; live.Damp = d; live.Wet = w; live.Width = wd;
        });
        var frozenOut = Script(input, frozen.Process, () => frozen.Mute(), (r, d, w, wd) =>
        {
            frozen.RoomSize = r; frozen.Damp = d; frozen.Wet = w; frozen.Width = wd;
        });

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveOut.Left, frozenOut.Left, "the left wet output");
        FenceSignals.ShouldBeBitIdentical(liveOut.Right, frozenOut.Right, "the right wet output");
    }

    [Fact]
    public void mute_then_silence_renders_the_frozen_copys_bits()
    {
        //Arrange - Mute clears the lines but not the write positions; the next impulse must land where
        // the frozen copy's does.
        var live = new Reverb(44100);
        var frozen = new FrozenReverb(44100);
        var input = FenceSignals.Noise(5000, 3);
        var block = new float[777];

        //Act
        var (liveLeft, liveRight) = RenderWhole(input, 500, (i, l, r) => live.Process(i, l, r));
        var (frozenLeft, frozenRight) = RenderWhole(input, 500, (i, l, r) => frozen.Process(i, l, r));
        live.Mute();
        frozen.Mute();
        block[0] = live.InputGain;
        var afterLive = RenderWhole(Repeat(block, 8), 777, (i, l, r) => live.Process(i, l, r));
        var afterFrozen = RenderWhole(Repeat(block, 8), 777, (i, l, r) => frozen.Process(i, l, r));

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveLeft, frozenLeft, "the left output before the mute");
        FenceSignals.ShouldBeBitIdentical(liveRight, frozenRight, "the right output before the mute");
        FenceSignals.ShouldBeBitIdentical(afterLive.Left, afterFrozen.Left, "the left output after the mute");
        FenceSignals.ShouldBeBitIdentical(afterLive.Right, afterFrozen.Right, "the right output after the mute");
    }

    [Fact]
    public void a_count_of_zero_or_less_leaves_the_buffers_alone_in_both()
    {
        //Arrange
        var live = new Reverb(48000);
        var frozen = new FrozenReverb(48000);
        var input = FenceSignals.Noise(64, 5);
        float[] liveLeft = new float[64], liveRight = new float[64];
        float[] frozenLeft = new float[64], frozenRight = new float[64];
        Array.Fill(liveLeft, -2f); Array.Fill(liveRight, -2f);
        Array.Fill(frozenLeft, -2f); Array.Fill(frozenRight, -2f);

        //Act
        live.Process(input, liveLeft, liveRight, 0);
        live.Process(input, liveLeft, liveRight, -5);
        frozen.Process(input, frozenLeft, frozenRight, 0);
        frozen.Process(input, frozenLeft, frozenRight, -5);

        //Assert
        FenceSignals.ShouldBeBitIdentical(liveLeft, frozenLeft, "the untouched left buffer");
        FenceSignals.ShouldBeBitIdentical(liveRight, frozenRight, "the untouched right buffer");
    }

    // Renders a whole signal in fixed blocks through the three-argument overload, with exact-size arrays.
    private static (float[] Left, float[] Right) RenderWhole(
        float[] input, int blockSize, Action<float[], float[], float[]> process)
    {
        var left = new float[input.Length];
        var right = new float[input.Length];

        for (var offset = 0; offset < input.Length; offset += blockSize)
        {
            var frames = Math.Min(blockSize, input.Length - offset);
            var blockIn = new float[frames];
            var blockLeft = new float[frames];
            var blockRight = new float[frames];
            Array.Copy(input, offset, blockIn, 0, frames);

            process(blockIn, blockLeft, blockRight);

            Array.Copy(blockLeft, 0, left, offset, frames);
            Array.Copy(blockRight, 0, right, offset, frames);
        }

        return (left, right);
    }

    // Renders through the count overload in varying block sizes with scratch arrays larger than the count
    // and pre-filled with junk, changing settings and muting along the way.
    private static (float[] Left, float[] Right) Script(
        float[] input,
        Action<float[], float[], float[], int> process,
        Action mute,
        Action<float, float, float, float> set)
    {
        int[] sizes = [1, 7, 64, 333, 1024, 128, 2, 4096];
        var left = new float[input.Length];
        var right = new float[input.Length];
        var blockIn = new float[5000];
        var blockLeft = new float[5000];
        var blockRight = new float[5000];
        var offset = 0;
        var step = 0;

        while (offset < input.Length)
        {
            var frames = Math.Min(sizes[step % sizes.Length], input.Length - offset);

            switch (step)
            {
                case 5: set(0.9f, 0.1f, 0.6f, 0.4f); break;
                case 11: set(0.2f, 0.9f, 0.3f, 1f); break;
                case 17: mute(); break;
                case 23: set(0.75f, 0.45f, 1f / 3f, 0f); break;
                case 30: mute(); set(0.5f, 0.5f, 1f / 3f, 1f); break;
            }

            Array.Fill(blockLeft, 9f);
            Array.Fill(blockRight, -9f);
            Array.Copy(input, offset, blockIn, 0, frames);

            process(blockIn, blockLeft, blockRight, frames);

            Array.Copy(blockLeft, 0, left, offset, frames);
            Array.Copy(blockRight, 0, right, offset, frames);

            offset += frames;
            step++;
        }

        return (left, right);
    }

    private static float[] Repeat(float[] block, int times)
    {
        var all = new float[block.Length * times];
        Array.Copy(block, all, block.Length);
        return all;
    }

    private static float[] Read(Reverb reverb) =>
        [reverb.RoomSize, reverb.Damp, reverb.Wet, reverb.Width, reverb.InputGain];

    private static float[] Read(FrozenReverb reverb) =>
        [reverb.RoomSize, reverb.Damp, reverb.Wet, reverb.Width, reverb.InputGain];

    private static int[] Bits(float[] values) => Array.ConvertAll(values, BitConverter.SingleToInt32Bits);
}
