using System;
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
/// <see cref="SurroundPlayer"/>'s opt-in 3D panning (<see cref="SurroundPlayer.OutputSpeakerLayout"/>).
/// The player pans a mono or stereo source (the channel LAYOUT of its format) across its virtual
/// speakers and onto the output channels; the stream itself carries the output's channel count.
/// </summary>
public class SurroundPlayer3DTests
{
    private const int Rate = 48000;

    private static (SurroundPlayer Player, float[] Signal) MonoLayoutPlayer(MiniAudioEngine engine, int channels)
    {
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = channels, Layout = ChannelLayout.Mono, SampleRate = Rate };
        var signal = FenceSignals.Make("noise", Rate / 4 * channels, Rate, 5);
        return (new SurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate)), signal);
    }

    [Fact]
    public void a_virtual_speaker_is_panned_onto_a_height_layout_with_the_3d_panner()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var layout = SpeakerLayout.Surround514;
        var (player, signal) = MonoLayoutPlayer(engine, layout.ChannelCount);
        var up = new Vector3(-1f, 1.2f, -0.6f);
        player.SurroundConfig = new SurroundConfiguration("One", [1f], [0f], [new Vector2(-1f, 0.6f)])
        {
            SpeakerPositions3D = [up],
        };
        player.OutputSpeakerLayout = layout;
        player.Play();
        var expected = new SpeakerPanner(layout).ComputeGains(up);
        var attenuation = 1f / (1f + player.VbapParameters.RolloffFactor * up.Length());
        var output = new float[256 * layout.ChannelCount];
        var componentPan = MathF.Sqrt(0.5f); // the component's own centre pan on a multichannel output

        //Act
        player.Process(output, layout.ChannelCount);

        //Assert
        for (var frame = 0; frame < 256; frame++)
        {
            var input = (signal[frame * layout.ChannelCount] + 0f) * 0.5f;
            for (var ch = 0; ch < layout.ChannelCount; ch++)
            {
                output[frame * layout.ChannelCount + ch].Should().BeApproximately(input * expected[ch] * attenuation * componentPan, 1e-6f);
            }
        }
        expected[6].Should().BeGreaterThan(0.5f); // Ltf carries most of it
        expected[3].Should().Be(0f);              // never the LFE
    }

    [Fact]
    public void the_configurations_lfe_virtual_speaker_goes_to_the_layouts_lfe_channel()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var layout = SpeakerLayout.Surround71;
        var (player, _) = MonoLayoutPlayer(engine, layout.ChannelCount);
        player.SurroundConfig = new SurroundConfiguration("Sub", [1f, 1f], [0f, 0f], [new Vector2(0f, 1f), new Vector2(0f, -1.5f)])
        {
            LfeChannelIndex = 1,
        };
        player.OutputSpeakerLayout = layout;
        player.Play();
        var output = new float[4800 * layout.ChannelCount];

        //Act
        player.Process(output, layout.ChannelCount);

        //Assert
        double lfe = 0.0, centre = 0.0, back = 0.0;
        for (var frame = 0; frame < 4800; frame++)
        {
            lfe += Math.Abs(output[frame * 8 + 3]);
            centre += Math.Abs(output[frame * 8 + 2]);
            back += Math.Abs(output[frame * 8 + 4]) + Math.Abs(output[frame * 8 + 5]);
        }
        lfe.Should().BeGreaterThan(0.0);
        centre.Should().BeGreaterThan(0.0);
        back.Should().Be(0.0); // the LFE virtual speaker (behind) is not panned to the backs
    }

    [Fact]
    public void with_an_output_of_another_channel_count_the_2d_path_runs_unchanged()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 2, Layout = ChannelLayout.Stereo, SampleRate = Rate };
        var signal = FenceSignals.Make("music", Rate / 4 * 2, Rate, 9);
        var live = new SurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate)) { OutputSpeakerLayout = SpeakerLayout.Surround714 };
        var frozen = new FrozenSurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate));
        live.Play();
        frozen.Play();
        var a = new float[2000];
        var b = new float[2000];

        //Act
        live.Process(a, 2);
        frozen.Process(b, 2);

        //Assert
        a.Should().Equal(b);
        a.Should().Contain(v => v != 0f);
    }

    [Fact]
    public void clearing_the_layout_returns_to_the_2d_bits()
    {
        //Arrange
        using var engine = new MiniAudioEngine();
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 6, Layout = ChannelLayout.Mono, SampleRate = Rate };
        var signal = FenceSignals.Make("noise", Rate / 4 * 6, Rate, 3);
        var live = new SurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate)) { OutputSpeakerLayout = SpeakerLayout.Surround51 };
        var frozen = new FrozenSurroundPlayer(engine, format, new RawDataProvider((float[])signal.Clone(), Rate));
        live.Play();
        frozen.Play();
        var first = new float[600];
        live.Process(first, 6);
        frozen.Process(new float[600], 6);

        //Act
        live.OutputSpeakerLayout = null;
        var a = new float[1200];
        var b = new float[1200];
        live.Process(a, 6);
        frozen.Process(b, 6);

        //Assert
        a.Should().Equal(b);
    }
}
