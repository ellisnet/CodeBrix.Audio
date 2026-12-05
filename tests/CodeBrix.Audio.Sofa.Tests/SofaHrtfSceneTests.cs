using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using CodeBrix.Audio.Sofa.Tests.Utils;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

/// <summary>A measured HRTF driving a real <see cref="SpatialScene"/>, through the public seam only.</summary>
public class SofaHrtfSceneTests
{
    private const int Rate = HrtfSignals.Rate;

    private static float[] Read(SpatialScene scene, int frames)
    {
        float[] buffer = new float[frames * 2];
        for (int done = 0; done < frames; done += 480)
        {
            int count = Math.Min(480, frames - done);
            scene.Read(buffer.AsSpan(done * 2, count * 2));
        }
        return buffer;
    }

    private static float[] Channel(float[] interleaved, int channel) =>
        Enumerable.Range(0, interleaved.Length / 2).Select(i => interleaved[2 * i + channel]).ToArray();

    [Theory]
    [InlineData(2f, 1)]
    [InlineData(-2f, 0)]
    public void A_scene_with_a_measured_HRTF_renders_finite_correctly_lateralised_sound(float x, int nearEar)
    {
        //Arrange
        SofaHrtf model = SofaHrtf.Load(new System.IO.MemoryStream(SyntheticHead.Fixture().Build()));
        SpatialScene scene = new SpatialScene(Rate, new SpatialSceneOptions { Hrtf = model });
        scene.AddEmitter(new HrtfSignals.ArraySource(HrtfSignals.Noise(Rate, 3)), new SpatialEmitterOptions { Position = new Vector3(x, 0f, 0f) });

        //Act
        float[] output = Read(scene, Rate / 2);
        float[] near = Channel(output, nearEar);
        float[] far = Channel(output, 1 - nearEar);

        //Assert
        output.Should().OnlyContain(v => float.IsFinite(v));
        scene.Hrtf.Should().BeSameAs(model);
        (20 * Math.Log10(HrtfSignals.Rms(near) / HrtfSignals.Rms(far))).Should().BeGreaterThan(6.0);
    }

    [Fact]
    public void Switching_analytic_to_measured_and_back_at_run_time_does_not_jump_in_level()
    {
        //Arrange: pink noise straight ahead, 2 m away, in a scene that switches models and in one
        // that keeps the analytic head; their loudness (K-weighted power, as the normalisation
        // weights it) is compared window by window (20 ms), so the noise's own fluctuation cancels.
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open());
        float[] noise = HrtfSignals.PinkNoise(Rate * 3, 7);
        SpatialScene switching = new SpatialScene(Rate);
        SpatialScene steady = new SpatialScene(Rate);
        switching.AddEmitter(new HrtfSignals.ArraySource(noise), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -2f) });
        steady.AddEmitter(new HrtfSignals.ArraySource(noise), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -2f) });
        const int window = 960;

        //Act
        float[] analytic = Read(switching, Rate);
        switching.Hrtf = model;
        float[] measured = Read(switching, Rate);
        switching.Hrtf = AnalyticHeadModel.Default;
        float[] back = Read(switching, Rate);
        float[] all = analytic.Concat(measured).Concat(back).ToArray();
        float[] reference = Read(steady, Rate * 3);
        float[][] heard = { HrtfSignals.KWeighted(all, 0), HrtfSignals.KWeighted(all, 1) };
        float[][] expected = { HrtfSignals.KWeighted(reference, 0), HrtfSignals.KWeighted(reference, 1) };
        double Power(float[][] ears, int w) => Math.Pow(HrtfSignals.Rms(ears[0].AsSpan(w * window, window)), 2) + Math.Pow(HrtfSignals.Rms(ears[1].AsSpan(w * window, window)), 2);
        double[] difference = Enumerable.Range(0, all.Length / 2 / window)
            .Select(w => 10 * Math.Log10(Power(heard, w) / Power(expected, w)))
            .ToArray();

        //Assert
        all.Should().OnlyContain(v => float.IsFinite(v));
        difference.Take(50).Should().OnlyContain(d => Math.Abs(d) < 1e-6);
        Math.Abs(difference.Skip(55).Take(40).Average()).Should().BeLessThan(1.0);
        difference.Should().OnlyContain(d => Math.Abs(d) < 2.0);
        difference.Skip(110).Should().OnlyContain(d => Math.Abs(d) < 1e-3);
    }

    [Fact]
    public void A_moving_emitter_renders_through_the_measured_HRTF_without_allocating_per_block_once_warm()
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open());
        SpatialScene scene = new SpatialScene(Rate, new SpatialSceneOptions { Hrtf = model });
        SpatialEmitter emitter = scene.AddEmitter(new HrtfSignals.ArraySource(HrtfSignals.Noise(Rate, 3)));
        emitter.Motion = Spatial.Motion.OrbitMotion.AroundListener(2f, 1f);
        float[] buffer = new float[960];
        Action run = () =>
        {
            for (int i = 0; i < 20; i++)
            {
                scene.Read(buffer);
            }
        };
        run();

        //Act
        long allocated = AllocationProbe.LowestBytes(run);

        //Assert
        allocated.Should().Be(0L);
        buffer.Should().OnlyContain(v => float.IsFinite(v));
    }
}
