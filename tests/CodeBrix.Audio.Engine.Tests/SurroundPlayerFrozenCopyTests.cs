using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Providers;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Engine.Tests.Frozen;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// The bit-identity fence for <see cref="SurroundPlayer"/>'s 2D behaviour: the live player against a
/// frozen copy of the code it had before the opt-in 3D speaker panning was added.
/// </summary>
/// <remarks>
/// Same machine, same inputs, same calls - so the same BITS. Every predefined speaker configuration and
/// a custom one, every panning method, mono, stereo, quad, 5.1 and 7.1 sources, output channel counts
/// from 1 to 8 (including the circular fallback layout for 3 channels; every source with no more
/// channels than the output - the player throws for more, as it always has), ragged block sizes, and the
/// listener moving and the roll-off changing while it plays. 3D panning is off - the default, and the
/// only thing the frozen copy knows.
/// </remarks>
public class SurroundPlayerFrozenCopyTests
{
    private const int Rate = 48000;

    public static IEnumerable<object[]> Cases()
    {
        foreach (var configuration in new[] { "Stereo", "Quad", "Surround51", "Surround71", "Custom" })
        {
            foreach (var panning in new[] { "Linear", "EqualPower", "Vbap" })
            {
                yield return [configuration, panning];
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void the_live_player_renders_the_frozen_copys_bits(string configuration, string panning)
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        int[] sourceChannelCounts = [1, 2, 4, 6, 8];
        int[] outputChannelCounts = [1, 2, 3, 4, 6, 8];
        int[] blocks = [64, 333, 1000, 7, 512, 129];
        int cases = 0;

        foreach (var sourceChannels in sourceChannelCounts)
        {
            foreach (var outputChannels in outputChannelCounts)
            {
                if (sourceChannels > outputChannels)
                {
                    // The player maps in place with the source's stride, so a source with MORE channels
                    // than the output reads past the buffer and throws, in the frozen copy as in the live
                    // player; only the cases that render are fenced.
                    continue;
                }
                var format = new AudioFormat
                {
                    Format = SampleFormat.F32,
                    Channels = sourceChannels,
                    Layout = AudioFormat.GetLayoutFromChannels(sourceChannels),
                    SampleRate = Rate,
                };
                var kind = FenceSignals.Kinds[(sourceChannels + outputChannels) % FenceSignals.Kinds.Length];
                var signal = FenceSignals.Make(kind, Rate / 2 * sourceChannels, Rate, 77 + sourceChannels);
                var live = new SurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate));
                var frozen = new FrozenSurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate));
                Configure(live, frozen, configuration, panning);
                live.Play();
                frozen.Play();

                //Act
                var liveOut = new List<float>();
                var frozenOut = new List<float>();
                for (int call = 0; call < 40; call++)
                {
                    int frames = blocks[call % blocks.Length];
                    var a = new float[frames * outputChannels];
                    var b = new float[frames * outputChannels];
                    live.Process(a, outputChannels);
                    frozen.Process(b, outputChannels);
                    liveOut.AddRange(a);
                    frozenOut.AddRange(b);

                    if (call % 9 == 4)
                    {
                        // The listener moves, and the roll-off changes, while it plays.
                        var position = new Vector2(MathF.Sin(call * 0.7f) * 0.6f, MathF.Cos(call * 0.3f) * 0.4f - 0.2f);
                        live.ListenerPosition = position;
                        frozen.ListenerPosition = position;
                        live.VbapParameters.RolloffFactor = 0.5f + call * 0.05f;
                        frozen.VbapParameters.RolloffFactor = 0.5f + call * 0.05f;
                    }
                }

                //Assert
                liveOut.ToArray().Should().Equal(frozenOut.ToArray(),
                    $"{configuration} / {panning}, {sourceChannels} source channel(s) into {outputChannels}");
                liveOut.Should().Contain(v => v != 0f);
                liveOut.Should().OnlyContain(v => float.IsFinite(v));
                cases++;
            }
        }

        cases.Should().Be(17);
    }

    private static void Configure(SurroundPlayer live, FrozenSurroundPlayer frozen, string configuration, string panning)
    {
        live.Panning = Enum.Parse<SurroundPlayer.PanningMethod>(panning);
        frozen.Panning = Enum.Parse<FrozenSurroundPlayer.PanningMethod>(panning);
        if (configuration == "Custom")
        {
            float[] volumes = [1f, 0.9f, 0.8f, 0.6f, 0.5f];
            float[] delays = [0f, 2f, 0f, 11f, 7.5f];
            Vector2[] positions = [new(-0.7f, 0.7f), new(0.7f, 0.7f), new(0f, 1f), new(-1f, -0.8f), new(1.2f, -0.5f)];
            live.SurroundConfig = new SurroundConfiguration("Five", (float[])volumes.Clone(), (float[])delays.Clone(), (Vector2[])positions.Clone()) { LfeChannelIndex = 2 };
            frozen.SurroundConfig = new FrozenSurroundConfiguration("Five", (float[])volumes.Clone(), (float[])delays.Clone(), (Vector2[])positions.Clone()) { LfeChannelIndex = 2 };
        }
        else
        {
            live.SpeakerConfig = Enum.Parse<SurroundPlayer.SpeakerConfiguration>(configuration);
            frozen.SpeakerConfig = Enum.Parse<FrozenSurroundPlayer.SpeakerConfiguration>(configuration);
        }
    }
}
