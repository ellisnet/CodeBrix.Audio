using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Internal;

/// <summary>
/// Switching the head-related model between two models of DIFFERENT latency (the analytic head is
/// 20 frames, a measured HRTF anything up to several hundred): the unspatialised share must not jump
/// in time (a click), the old and new renderers must not be summed at different delays during the
/// crossfade (a comb), and once it has settled the scene must sound exactly as if it had always had the
/// new model. Measured with stub models that are pure delays, by RMS over short windows.
/// </summary>
public class BinauralOutputStageTests
{
    private const int Rate = SpatialSignals.Rate;
    private const int Switch = 9600; // a multiple of the 32-frame sub-block

    private static SpatialScene Scene(int latency, float blend, float[] signal)
    {
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Hrtf = new DelayHeadModel(latency) });
        scene.AddEmitter(new SpatialSignals.ArraySource(signal, loop: true),
            new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f), SpatialBlend = blend });
        return scene;
    }

    private static float[] RenderWithSwitch(int fromLatency, int toLatency, float blend, float[] signal, int frames)
    {
        var scene = Scene(fromLatency, blend, signal);
        var first = SpatialSignals.Render(scene, Switch, 480);
        scene.Hrtf = new DelayHeadModel(toLatency);
        var rest = SpatialSignals.Render(scene, frames - Switch, 480);
        var all = new float[frames * 2];
        first.CopyTo(all, 0);
        rest.CopyTo(all, first.Length);
        return SpatialSignals.Channel(all, 0);
    }

    // RMS over consecutive windows of a signal's second difference: a smooth low tone has almost none,
    // a jump in time a burst of it.
    private static double[] RoughnessWindows(float[] signal, int window)
    {
        var result = new double[(signal.Length - 2) / window];
        for (int w = 0; w < result.Length; w++)
        {
            double sum = 0.0;
            for (int i = w * window; i < (w + 1) * window; i++)
            {
                double d2 = signal[i + 2] - 2.0 * signal[i + 1] + signal[i];
                sum += d2 * d2;
            }
            result[w] = Math.Sqrt(sum / window);
        }
        return result;
    }

    private static double WindowRmsDb(float[] signal, int start, int length, double reference) =>
        SpatialSignals.Db(SpatialSignals.Rms(signal.AsSpan(start, length)) / reference);

    [Theory]
    [InlineData(20, 330)]
    [InlineData(330, 20)]
    [InlineData(20, 2000)]
    public void the_unspatialised_share_does_not_jump_when_the_latency_changes(int fromLatency, int toLatency)
    {
        //Arrange
        var tone = SpatialSignals.Sine(200.0, Rate);

        //Act
        var output = RenderWithSwitch(fromLatency, toLatency, 0f, tone, Rate);
        var windows = RoughnessWindows(output, 48);
        double steady = 0.0;
        for (int w = 20; w < 150; w++)
        {
            steady = Math.Max(steady, windows[w]);
        }
        double worst = 0.0;
        for (int w = 150; w < windows.Length; w++)
        {
            worst = Math.Max(worst, windows[w]);
        }

        //Assert
        steady.Should().BeGreaterThan(0.0);
        worst.Should().BeLessThan(steady * 1.5);
    }

    [Theory]
    [InlineData(20, 330)]
    [InlineData(330, 20)]
    [InlineData(24, 25)]
    public void the_old_and_new_renderers_are_summed_time_aligned_during_the_crossfade(int fromLatency, int toLatency)
    {
        //Arrange
        var noise = SpatialSignals.Noise(Rate, 5);

        //Act
        var output = RenderWithSwitch(fromLatency, toLatency, 1f, noise, Rate);
        // While the two are summed they are both delayed by the longer latency: the same as a scene that
        // always had the longer one. A comb would show up as a level dip, about 3 dB for noise.
        var aligned = SpatialSignals.Channel(SpatialSignals.Render(Scene(Math.Max(fromLatency, toLatency), 1f, noise), Rate, 480), 0);
        int window = 240; // 5 ms
        double lowest = double.MaxValue;
        double highest = double.MinValue;
        for (int start = Switch; start + window <= Switch + 4800; start += window)
        {
            double db = SpatialSignals.Db(SpatialSignals.Rms(output.AsSpan(start, window)) / SpatialSignals.Rms(aligned.AsSpan(start, window)));
            lowest = Math.Min(lowest, db);
            highest = Math.Max(highest, db);
        }
        // The middle of the 100 ms crossfade, away from the 10 ms windows where the latency moves.
        double middle = SpatialSignals.Db(SpatialSignals.Rms(output.AsSpan(Switch + 1920, 960)) / SpatialSignals.Rms(aligned.AsSpan(Switch + 1920, 960)));

        //Assert
        middle.Should().BeInRange(-0.01, 0.01);
        lowest.Should().BeGreaterThan(-3.2);
        highest.Should().BeLessThan(0.2);
    }

    [Theory]
    [InlineData(20, 330, 0.5f)]
    [InlineData(330, 20, 0.5f)]
    [InlineData(20, 330, 1f)]
    [InlineData(330, 20, 0f)]
    public void once_settled_the_scene_sounds_exactly_as_if_it_always_had_the_new_model(int fromLatency, int toLatency, float blend)
    {
        //Arrange
        var noise = SpatialSignals.Noise(Rate, 7);
        int settled = Switch + Rate / 4;

        //Act
        var switched = RenderWithSwitch(fromLatency, toLatency, blend, noise, Rate);
        var always = SpatialSignals.Channel(SpatialSignals.Render(Scene(toLatency, blend, noise), Rate, 480), 0);

        //Assert
        switched.AsSpan(settled).ToArray().Should().Equal(always.AsSpan(settled).ToArray());
    }

    [Fact]
    public void a_scene_that_never_changes_model_is_unaffected_by_the_alignment_lines()
    {
        //Arrange
        var noise = SpatialSignals.Noise(Rate, 9);

        //Act
        var a = SpatialSignals.Render(Scene(330, 0.5f, noise), Rate, 480);
        var b = SpatialSignals.Render(Scene(330, 0.5f, noise), Rate, 37);

        //Assert
        b.Should().Equal(a);
    }
}
