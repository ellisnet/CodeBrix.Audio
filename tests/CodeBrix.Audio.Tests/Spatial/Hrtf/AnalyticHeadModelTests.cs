using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial.Hrtf;

public class AnalyticHeadModelTests
{
    private const int Rate = SpatialSignals.Rate;
    private const int Block = 32;

    [Theory]
    [InlineData(0f)]
    [InlineData(15f)]
    [InlineData(30f)]
    [InlineData(60f)]
    [InlineData(90f)]
    [InlineData(-45f)]
    public void interaural_delay_matches_Woodworth_for_lateral_angles(float azimuth)
    {
        //Arrange
        var renderer = (AnalyticHeadRenderer)AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var target = HrtfRenderParameters.FromAngles(azimuth, 0f, 10f);
        float psi = azimuth * MathF.PI / 180f;
        double expected = 0.0875 / 343.0 * (psi + Math.Sin(psi)) * Rate;

        //Act
        float delay = renderer.InterauralDelayFrames(target);

        //Assert
        delay.Should().BeApproximately((float)expected, 1e-3f);
    }

    [Fact]
    public void WoodworthItdSeconds_is_the_textbook_formula()
    {
        //Act
        float itd = AnalyticHeadModel.WoodworthItdSeconds(MathF.PI / 2f, 0.09f, 340f);

        //Assert
        itd.Should().BeApproximately(0.09f / 340f * (MathF.PI / 2f + 1f), 1e-9f);
    }

    [Fact]
    public void a_source_on_the_right_reaches_the_right_ear_first_by_the_interaural_delay()
    {
        //Arrange
        var renderer = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var (left, right) = RenderImpulse(renderer, HrtfRenderParameters.FromAngles(90f, 0f, 10f), 256);
        double expected = AnalyticHeadModel.WoodworthItdSeconds(MathF.PI / 2f) * Rate;

        //Act
        int leftOnset = Onset(left);
        int rightOnset = Onset(right);

        //Assert
        rightOnset.Should().BeLessThan(leftOnset);
        (leftOnset - rightOnset).Should().BeInRange((int)expected - 2, (int)expected + 2);
        renderer.LatencyFrames.Should().Be(20);
    }

    [Theory]
    [InlineData(30f, 0f)]
    [InlineData(75f, 20f)]
    [InlineData(120f, -10f)]
    [InlineData(160f, 45f)]
    public void left_and_right_are_mirror_images(float azimuth, float elevation)
    {
        //Arrange
        var model = AnalyticHeadModel.Default;
        var noise = SpatialSignals.Noise(4096, 7);
        var rightSide = model.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var leftSide = model.CreateRenderer(new HrtfRendererSetup(Rate, Block));

        //Act
        var (l1, r1) = Render(rightSide, noise, HrtfRenderParameters.FromAngles(azimuth, elevation, 1.5f));
        var (l2, r2) = Render(leftSide, noise, HrtfRenderParameters.FromAngles(-azimuth, elevation, 1.5f));

        //Assert
        for (int i = 0; i < noise.Length; i++)
        {
            l1[i].Should().BeApproximately(r2[i], 1e-6f);
            r1[i].Should().BeApproximately(l2[i], 1e-6f);
        }
    }

    [Theory]
    [InlineData(500.0)]
    [InlineData(2000.0)]
    [InlineData(6000.0)]
    public void the_level_difference_of_a_lateral_source_follows_the_head_shadow_filters(double frequency)
    {
        //Arrange
        var renderer = (AnalyticHeadRenderer)AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var target = HrtfRenderParameters.FromAngles(90f, 0f, 50f);
        var (alphaLeft, alphaRight) = renderer.ShadowAlphas(target);
        var tone = SpatialSignals.Sine(frequency, 24000);
        double expected = ShadowMagnitude(alphaRight, frequency) / ShadowMagnitude(alphaLeft, frequency);
        double nearField = (Vector3.Distance(new Vector3(50f, 0f, 0f), new Vector3(-0.0875f, 0f, 0f))
            / Vector3.Distance(new Vector3(50f, 0f, 0f), new Vector3(0.0875f, 0f, 0f)));

        //Act
        var (left, right) = Render(renderer, tone, target);
        double measured = SpatialSignals.Rms(right.AsSpan(4800)) / SpatialSignals.Rms(left.AsSpan(4800));

        //Assert
        SpatialSignals.Db(measured).Should().BeApproximately(SpatialSignals.Db(expected * nearField), 0.3);
        SpatialSignals.Db(measured).Should().BeGreaterThan(frequency > 1000.0 ? 6.0 : 1.0);
    }

    [Fact]
    public void the_head_shadow_darkens_the_far_ear_more_at_high_frequencies()
    {
        //Arrange
        var model = AnalyticHeadModel.Default;
        var target = HrtfRenderParameters.FromAngles(-80f, 0f, 20f);

        //Act
        double low = Ild(model, 300.0, target);
        double high = Ild(model, 8000.0, target);

        //Assert (positive = left louder: the source is on the left)
        low.Should().BeGreaterThan(0.0);
        high.Should().BeGreaterThan(low + 8.0);
    }

    [Fact]
    public void the_pinna_notch_rises_with_elevation()
    {
        //Arrange
        var model = AnalyticHeadModel.Default;
        double[] elevations = { -40.0, 0.0, 40.0 };
        var notches = new double[elevations.Length];

        //Act
        for (int k = 0; k < elevations.Length; k++)
        {
            var renderer = model.CreateRenderer(new HrtfRendererSetup(Rate, Block));
            var (left, _) = RenderImpulse(renderer, HrtfRenderParameters.FromAngles(0f, (float)elevations[k], 10f), 1024);
            notches[k] = DeepestBetween(left, 4500.0, 11500.0);
        }

        //Assert
        notches[0].Should().BeLessThan(notches[1]);
        notches[1].Should().BeLessThan(notches[2]);
        notches[0].Should().BeApproximately(7600.0 - 2400.0 * 40.0 / 60.0, 600.0);
        notches[1].Should().BeApproximately(7600.0, 600.0);
        notches[2].Should().BeApproximately(7600.0 + 2400.0 * 40.0 / 60.0, 700.0);
    }

    [Fact]
    public void fast_pose_changes_do_not_click()
    {
        //Arrange
        var renderer = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var tone = SpatialSignals.Sine(500.0, Rate);
        var left = new float[tone.Length];
        var right = new float[tone.Length];
        double naturalStep = 0.5 * 2.0 * Math.PI * 500.0 / Rate;

        //Act: the source jumps from hard left to hard right every 10 ms
        for (int start = 0; start < tone.Length; start += Block)
        {
            float azimuth = (start / 480) % 2 == 0 ? 90f : -90f;
            renderer.Process(tone.AsSpan(start, Block), HrtfRenderParameters.FromAngles(azimuth, 0f, 2f),
                left.AsSpan(start, Block), right.AsSpan(start, Block));
        }

        //Assert: no step bigger than a loud ear's own sine slope, with margin
        MaxStep(left).Should().BeLessThan(naturalStep * 2.0);
        MaxStep(right).Should().BeLessThan(naturalStep * 2.0);
    }

    [Fact]
    public void the_rear_cue_makes_a_source_behind_duller_than_the_same_source_in_front()
    {
        //Arrange
        var model = AnalyticHeadModel.Default;
        var noise = SpatialSignals.Noise(24000, 3);

        //Act
        var (front, _) = Render(model.CreateRenderer(new HrtfRendererSetup(Rate, Block)), noise, HrtfRenderParameters.FromAngles(0f, 0f, 5f));
        var (back, _) = Render(model.CreateRenderer(new HrtfRendererSetup(Rate, Block)), noise, HrtfRenderParameters.FromAngles(180f, 0f, 5f));
        double frontHigh = SpatialSignals.Magnitude(front.AsSpan(4096, 8192), 10000.0);
        double backHigh = SpatialSignals.Magnitude(back.AsSpan(4096, 8192), 10000.0);

        //Assert
        SpatialSignals.Db(backHigh / frontHigh).Should().BeLessThan(-5.0);
    }

    [Fact]
    public void Reset_makes_the_renderer_start_again_from_nothing()
    {
        //Arrange
        var renderer = AnalyticHeadModel.Default.CreateRenderer(new HrtfRendererSetup(Rate, Block));
        var noise = SpatialSignals.Noise(2048, 5);
        var target = HrtfRenderParameters.FromAngles(40f, 10f, 3f);
        var (first, _) = Render(renderer, noise, target);

        //Act
        renderer.Reset();
        var (second, _) = Render(renderer, noise, target);

        //Assert
        second.Should().Equal(first);
    }

    [Fact]
    public void options_are_validated()
    {
        //Act
        Action act = () => _ = new AnalyticHeadModel(new AnalyticHeadModelOptions { HeadRadius = 0f });

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static double Ild(HrtfModel model, double frequency, in HrtfRenderParameters target)
    {
        var (left, right) = Render(model.CreateRenderer(new HrtfRendererSetup(Rate, Block)), SpatialSignals.Sine(frequency, 24000), target);
        return SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan(4800)) / SpatialSignals.Rms(right.AsSpan(4800)));
    }

    private static (float[] Left, float[] Right) Render(HrtfRenderer renderer, float[] input, HrtfRenderParameters target)
    {
        var left = new float[input.Length];
        var right = new float[input.Length];
        for (int start = 0; start < input.Length; start += Block)
        {
            int count = Math.Min(Block, input.Length - start);
            renderer.Process(input.AsSpan(start, count), target, left.AsSpan(start, count), right.AsSpan(start, count));
        }
        return (left, right);
    }

    private static (float[] Left, float[] Right) RenderImpulse(HrtfRenderer renderer, HrtfRenderParameters target, int length)
    {
        var impulse = new float[length];
        impulse[0] = 1f;
        return Render(renderer, impulse, target);
    }

    private static int Onset(float[] signal)
    {
        float peak = 0f;
        foreach (var s in signal)
        {
            peak = Math.Max(peak, Math.Abs(s));
        }
        for (int i = 0; i < signal.Length; i++)
        {
            if (Math.Abs(signal[i]) > peak * 0.5f)
            {
                return i;
            }
        }
        return -1;
    }

    // |H| of the first-order shadow section y = b0 x + b1 x[-1] - a1 y[-1], computed here from the
    // bilinear transform of Brown and Duda's (1 + alpha s / 2w0) / (1 + s / 2w0), w0 = c / a.
    private static double ShadowMagnitude(float alpha, double frequency)
    {
        double w2 = 2.0 * 343.0 / 0.0875;
        double k = 2.0 * Rate;
        double b0 = (w2 + alpha * k) / (w2 + k);
        double b1 = (w2 - alpha * k) / (w2 + k);
        double a1 = (w2 - k) / (w2 + k);
        double w = 2.0 * Math.PI * frequency / Rate;
        double nr = b0 + b1 * Math.Cos(w);
        double ni = -b1 * Math.Sin(w);
        double dr = 1.0 + a1 * Math.Cos(w);
        double di = -a1 * Math.Sin(w);
        return Math.Sqrt((nr * nr + ni * ni) / (dr * dr + di * di));
    }

    private static double DeepestBetween(float[] impulseResponse, double low, double high)
    {
        double best = double.MaxValue;
        double where = 0.0;
        for (double f = low; f <= high; f += 25.0)
        {
            double re = 0.0;
            double im = 0.0;
            for (int i = 0; i < impulseResponse.Length; i++)
            {
                double phase = 2.0 * Math.PI * f * i / Rate;
                re += impulseResponse[i] * Math.Cos(phase);
                im -= impulseResponse[i] * Math.Sin(phase);
            }
            double magnitude = re * re + im * im;
            if (magnitude < best)
            {
                best = magnitude;
                where = f;
            }
        }
        return where;
    }

    private static double MaxStep(float[] signal)
    {
        double max = 0.0;
        for (int i = 1; i < signal.Length; i++)
        {
            max = Math.Max(max, Math.Abs(signal[i] - signal[i - 1]));
        }
        return max;
    }
}
