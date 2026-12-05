using System;
using System.IO;
using System.Numerics;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using CodeBrix.Audio.Sofa.Tests.Utils;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

/// <summary>
/// A measured HRTF behind Core's virtual-loudspeaker features - surround to headphones, Ambisonic
/// playback, the Ambisonic-bus scene - and a scene switching between the analytic head and a SOFA model,
/// all through the public seam.
/// </summary>
public class SofaHrtfVirtualSpeakerTests
{
    private const int Rate = HrtfSignals.Rate;

    private static SofaHrtf Model() => SofaHrtf.Load(new MemoryStream(SyntheticHead.Fixture().Build()));

    private sealed class Interleaved : ISampleProvider
    {
        private readonly float[] samples;
        private int position;

        public Interleaved(float[] samples, int channels)
        {
            this.samples = samples;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(Span<float> buffer)
        {
            int count = Math.Min(buffer.Length, samples.Length - position);
            samples.AsSpan(position, count).CopyTo(buffer);
            position += count;
            return count;
        }
    }

    private static float[] ReadStereo(ISampleProvider provider, int frames)
    {
        var output = new float[frames * 2];
        int done = 0;
        while (done < frames)
        {
            int read = provider.Read(output.AsSpan(done * 2, Math.Min(480, frames - done) * 2));
            if (read == 0)
            {
                break;
            }
            done += read / 2;
        }
        return output;
    }

    private static double IldDb(float[] stereo)
    {
        double l = 0.0, r = 0.0;
        for (int i = 0; i < stereo.Length; i += 2)
        {
            l += stereo[i] * stereo[i];
            r += stereo[i + 1] * stereo[i + 1];
        }
        return 10.0 * Math.Log10(l / r);
    }

    [Theory]
    [InlineData(4, true)]  // Ls (-110): the left ear
    [InlineData(5, false)] // Rs (+110): the right ear
    public void a_surround_bed_through_a_measured_HRTF_lands_on_the_right_side(int channel, bool left)
    {
        //Arrange
        var noise = HrtfSignals.Noise(Rate / 2, 3);
        var bed = new float[noise.Length * 6];
        for (int f = 0; f < noise.Length; f++)
        {
            bed[f * 6 + channel] = noise[f];
        }
        var provider = new VirtualSurroundSampleProvider(new Interleaved(bed, 6), new VirtualSurroundOptions { Hrtf = Model() });

        //Act
        var output = ReadStereo(provider, noise.Length);

        //Assert
        if (left)
        {
            IldDb(output).Should().BeGreaterThan(3.0);
        }
        else
        {
            IldDb(output).Should().BeLessThan(-3.0);
        }
    }

    [Fact]
    public void an_ambisonic_field_decodes_through_a_measured_HRTF()
    {
        //Arrange: a source on the left, encoded at third order
        var encoder = new AmbisonicEncoder(new HrtfSignals.ArraySource(HrtfSignals.Noise(Rate / 2, 5), loop: false), 3)
        {
            Direction = new Vector3(-1f, 0f, 0f),
        };
        var playback = new AmbisonicPlayback(encoder, new AmbisonicPlaybackOptions { Hrtf = Model() });

        //Act
        var output = ReadStereo(playback, Rate / 2);

        //Assert
        IldDb(output).Should().BeGreaterThan(3.0);
    }

    [Fact]
    public void the_ambisonic_bus_scene_works_with_a_measured_HRTF()
    {
        //Arrange
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones, Hrtf = Model(), AmbisonicOrder = 2 });
        scene.AddEmitter(new HrtfSignals.ArraySource(HrtfSignals.Noise(Rate, 7)), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, 0f) });

        //Act
        var output = ReadStereo(scene, Rate / 2);

        //Assert
        IldDb(output).Should().BeLessThan(-3.0);
    }

    [Fact]
    public void switching_the_scene_between_the_analytic_head_and_a_measured_HRTF_does_not_click()
    {
        //Arrange: a low tone, half spatialised, so both the rendered and the unplaced shares cross the switch
        var model = Model();
        var analytic = AnalyticHeadModel.Default;
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(new HrtfSignals.ArraySource(HrtfSignals.Sine(150.0, Rate, amplitude: 0.4f)),
            new SpatialEmitterOptions { Position = new Vector3(0.5f, 0f, -1.5f), SpatialBlend = 0.5f });
        var before = ReadStereo(scene, Rate / 4);

        //Act: analytic -> SOFA -> analytic, each held a quarter of a second
        scene.Hrtf = model;
        var during = ReadStereo(scene, Rate / 4);
        scene.Hrtf = analytic;
        var after = ReadStereo(scene, Rate / 4);

        //Assert: the second difference of each ear (a click is a burst of it) stays at the tone's own level
        foreach (var ear in new[] { 0, 1 })
        {
            double steady = MaxSecondDifference(before, ear, Rate / 8);
            MaxSecondDifference(during, ear, 0).Should().BeLessThan(steady * 1.6);
            MaxSecondDifference(after, ear, 0).Should().BeLessThan(steady * 1.6);
        }
        LatencyDiffers(model, analytic).Should().BeTrue();
    }

    private static bool LatencyDiffers(HrtfModel a, HrtfModel b)
    {
        var setup = new HrtfRendererSetup(Rate, 32);
        return a.CreateRenderer(setup).LatencyFrames != b.CreateRenderer(setup).LatencyFrames;
    }

    // RMS over 1 ms windows of an ear's second difference, the largest window.
    private static double MaxSecondDifference(float[] stereo, int ear, int from)
    {
        int frames = stereo.Length / 2;
        double largest = 0.0;
        const int window = 48;
        for (int start = from; start + window + 2 <= frames; start += window)
        {
            double sum = 0.0;
            for (int i = start; i < start + window; i++)
            {
                double d2 = stereo[2 * (i + 2) + ear] - 2.0 * stereo[2 * (i + 1) + ear] + stereo[2 * i + ear];
                sum += d2 * d2;
            }
            largest = Math.Max(largest, Math.Sqrt(sum / window));
        }
        return largest;
    }
}
