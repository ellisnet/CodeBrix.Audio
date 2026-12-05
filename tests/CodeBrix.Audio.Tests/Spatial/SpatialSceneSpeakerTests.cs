using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary><see cref="SpatialOutputMode.Speakers"/>: emitters panned onto a loudspeaker layout by the shared 3D panner.</summary>
public class SpatialSceneSpeakerTests
{
    private const int Rate = SpatialSignals.Rate;

    internal static SpatialScene SpeakerScene(SpeakerLayout layout, float lfeLevel = 0f, AcousticLocation location = null) =>
        new SpatialScene(Rate, new SpatialSceneOptions
        {
            OutputMode = SpatialOutputMode.Speakers,
            SpeakerLayout = layout,
            LfeLevel = lfeLevel,
            Location = location,
        });

    internal static float[] Render(SpatialScene scene, int frames, int blockFrames = 480)
    {
        int channels = scene.WaveFormat.Channels;
        var output = new float[frames * channels];
        for (int done = 0; done < frames;)
        {
            int count = Math.Min(blockFrames, frames - done);
            scene.Read(output.AsSpan(done * channels, count * channels));
            done += count;
        }
        return output;
    }

    internal static float[] Channel(float[] interleaved, int channels, int channel)
    {
        var result = new float[interleaved.Length / channels];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = interleaved[i * channels + channel];
        }
        return result;
    }

    [Fact]
    public void the_scene_outputs_the_layouts_channels()
    {
        //Arrange
        var scene = SpeakerScene(SpeakerLayout.Surround714);
        var buffer = new float[12 * 100];

        //Act
        int read = scene.Read(buffer);

        //Assert
        scene.WaveFormat.Channels.Should().Be(12);
        scene.WaveFormat.Encoding.Should().Be(WaveFormatEncoding.IeeeFloat);
        scene.SpeakerLayout.Should().BeSameAs(SpeakerLayout.Surround714);
        scene.OutputMode.Should().Be(SpatialOutputMode.Speakers);
        read.Should().Be(1200);
        new SpatialScene(Rate, new SpatialSceneOptions { OutputMode = SpatialOutputMode.Speakers }).WaveFormat.Channels.Should().Be(2);
        new SpatialScene(Rate).SpeakerLayout.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(5)]
    public void an_emitter_at_a_speaker_comes_from_that_speaker_alone(int channel)
    {
        //Arrange
        var layout = SpeakerLayout.Surround51;
        var scene = SpeakerScene(layout);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 1), loop: true),
            new SpatialEmitterOptions { Position = layout.Speakers[channel].Direction * 2f });

        //Act
        var output = Render(scene, Rate / 2);

        //Assert
        for (int ch = 0; ch < layout.ChannelCount; ch++)
        {
            double rms = SpatialSignals.Rms(Channel(output, 6, ch));
            if (ch == channel)
            {
                rms.Should().BeGreaterThan(0.05);
            }
            else
            {
                rms.Should().Be(0.0);
            }
        }
    }

    [Fact]
    public void the_listeners_orientation_turns_the_layout_with_the_head()
    {
        //Arrange: a source straight ahead in the world, the head turned 90 degrees to the left
        var layout = SpeakerLayout.Surround71;
        var scene = SpeakerScene(layout);
        scene.Listener.SetYawPitch(90f);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 2), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -2f) });

        //Act
        var output = Render(scene, Rate / 2);

        //Assert: it is now at the listener's right - the right side speaker (+90) alone
        SpatialSignals.Rms(Channel(output, 8, 7)).Should().BeGreaterThan(0.05);
        SpatialSignals.Rms(Channel(output, 8, 2)).Should().Be(0.0);
        SpatialSignals.Rms(Channel(output, 8, 6)).Should().Be(0.0);
    }

    [Fact]
    public void an_unspatialised_emitter_comes_from_straight_ahead()
    {
        //Arrange
        var scene = SpeakerScene(SpeakerLayout.Surround51);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 3), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(3f, 0f, 2f), SpatialBlend = 0f });

        //Act
        var output = Render(scene, Rate / 2);

        //Assert: the centre speaker only
        SpatialSignals.Rms(Channel(output, 6, 2)).Should().BeGreaterThan(0.05);
        foreach (var ch in new[] { 0, 1, 3, 4, 5 })
        {
            SpatialSignals.Rms(Channel(output, 6, ch)).Should().Be(0.0);
        }
    }

    [Fact]
    public void the_LFE_is_silent_unless_the_scene_sends_to_it()
    {
        //Arrange
        var low = SpatialSignals.Sine(50.0, Rate, amplitude: 0.5f);
        var silent = SpeakerScene(SpeakerLayout.Surround51);
        var sending = SpeakerScene(SpeakerLayout.Surround51, lfeLevel: 1f);
        foreach (var scene in new[] { silent, sending })
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(low, loop: true), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f) });
        }

        //Act
        var quiet = Channel(Render(silent, Rate), 6, 3);
        var sent = Channel(Render(sending, Rate), 6, 3);

        //Assert
        quiet.Should().OnlyContain(v => v == 0f);
        SpatialSignals.Rms(sent.AsSpan(Rate / 2)).Should().BeGreaterThan(0.1);
    }

    [Fact]
    public void a_sound_moving_round_the_listener_pans_smoothly()
    {
        //Arrange: a steady tone circling once in two seconds on 5.1
        var scene = SpeakerScene(SpeakerLayout.Surround51);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(1000.0, Rate), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 2f) });

        //Act
        var output = Render(scene, Rate * 2);
        const int window = 240; // 5 ms
        double largestStep = 0.0, largest = 0.0;
        foreach (var ch in new[] { 0, 1, 2, 4, 5 })
        {
            var signal = Channel(output, 6, ch);
            double previous = SpatialSignals.Rms(signal.AsSpan(0, window));
            for (int start = window; start + window <= signal.Length; start += window)
            {
                double rms = SpatialSignals.Rms(signal.AsSpan(start, window));
                largestStep = Math.Max(largestStep, Math.Abs(rms - previous));
                largest = Math.Max(largest, rms);
                previous = rms;
            }
        }

        //Assert
        largest.Should().BeGreaterThan(0.1);
        // 5 ms is 0.9 degrees of the orbit; between L and C (30 degrees apart) the gains move about 5%
        // of full scale per window. A jump to the next speaker would be 100%.
        largestStep.Should().BeLessThan(largest * 0.08);
    }

    [Fact]
    public void a_locations_reverb_is_decorrelated_across_the_speakers()
    {
        //Arrange
        var scene = SpeakerScene(SpeakerLayout.Surround51, location: AcousticLocations.Cathedral);
        var burst = SpatialSignals.Noise(Rate / 10, 4);
        scene.AddEmitter(new SpatialSignals.ArraySource(burst), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -2f) });

        //Act
        var output = Render(scene, Rate * 2);
        var tails = new[] { 0, 1, 2, 4, 5 }.Select(ch => Channel(output, 6, ch).AsSpan(Rate / 2, Rate).ToArray()).ToArray();

        //Assert: every speaker carries the tail, and no two carry the same one
        foreach (var tail in tails)
        {
            SpatialSignals.Rms(tail).Should().BeGreaterThan(1e-4);
        }
        for (int a = 0; a < tails.Length; a++)
        {
            for (int b = a + 1; b < tails.Length; b++)
            {
                Math.Abs(Correlation(tails[a], tails[b])).Should().BeLessThan(0.5);
            }
        }
        Channel(output, 6, 3).Should().OnlyContain(v => v == 0f);
    }

    [Fact]
    public void the_speaker_scene_is_deterministic_and_independent_of_how_it_is_read()
    {
        //Act
        var reference = Render(BusySpeakerScene(), Rate, 64);
        var again = Render(BusySpeakerScene(), Rate, 64);
        var odd = Render(BusySpeakerScene(), Rate, 441);
        var tiny = Render(BusySpeakerScene(), Rate, 7);

        //Assert
        again.Should().Equal(reference);
        odd.Should().Equal(reference);
        tiny.Should().Equal(reference);
        reference.Should().Contain(v => v != 0f);
    }

    [Fact]
    public void Read_allocates_nothing_in_steady_state()
    {
        //Arrange
        var scene = BusySpeakerScene();
        var block = new float[12 * 512];
        for (int i = 0; i < 20; i++)
        {
            scene.Read(block);
        }
        Action fiftyReads = () =>
        {
            for (int i = 0; i < 50; i++)
            {
                scene.Read(block);
            }
        };

        //Act
        long allocated = AllocationProbe.LowestBytes(fiftyReads);

        //Assert
        allocated.Should().Be(0);
    }

    // Moving emitters with Doppler, occlusion, directivity, a part blend and a location, on 7.1.4 with the LFE in use.
    private static SpatialScene BusySpeakerScene()
    {
        var scene = SpeakerScene(SpeakerLayout.Surround714, lfeLevel: 0.5f, location: AcousticLocations.MediumRoom);
        scene.Listener.Motion = new LinearMotion(Vector3.Zero, Vector3.UnitX, 0.5f);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 1), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 1.5f, height: 1f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(330.0, 9000), loop: true),
            new SpatialEmitterOptions { Motion = LinearMotion.Inward(Vector3.Zero, new Vector3(1f, 0.5f, -1f), 20f, 40f, 2f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(5000, 2), loop: true), new SpatialEmitterOptions
        {
            Position = new Vector3(-2f, 1f, 1f),
            Occlusion = 0.7f,
            Transmission = new ThreeBandGains(0.5f, 0.2f, 0.05f),
            Directivity = PolarDirectivity.Cardioid,
            OrientationMode = EmitterOrientationMode.FaceListener,
        });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(550.0, 4000), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f), SpatialBlend = 0.4f });
        return scene;
    }

    private static double Correlation(float[] a, float[] b)
    {
        double ab = 0.0, aa = 0.0, bb = 0.0;
        for (int i = 0; i < a.Length; i++)
        {
            ab += (double)a[i] * b[i];
            aa += (double)a[i] * a[i];
            bb += (double)b[i] * b[i];
        }
        return ab / Math.Sqrt(aa * bb);
    }
}
