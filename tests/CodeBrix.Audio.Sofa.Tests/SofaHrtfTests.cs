using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using CodeBrix.Audio.Sofa.Tests.Utils;
using CodeBrix.Audio.Spatial.Hrtf;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class SofaHrtfTests
{
    private const int Rate = HrtfSignals.Rate;
    private const int Partition = 128;

    private static SofaHrtfOptions Raw(SofaHrtfConvolution convolution = SofaHrtfConvolution.TimeDomain) => new SofaHrtfOptions
    {
        Normalization = SofaHrtfNormalization.None,
        TrimLeadingDelay = false,
        TrimTail = false,
        Convolution = convolution,
        PartitionFrames = Partition,
    };

    private static int Lag(SofaHrtfConvolution convolution) => convolution == SofaHrtfConvolution.Partitioned ? Partition : 0;

    private static HrtfRenderer Renderer(SofaHrtf model, int rate = Rate, int block = 32) => model.CreateRenderer(new HrtfRendererSetup(rate, block));

    // ------------------------------------------------------------------ exactness

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain)]
    [InlineData(SofaHrtfConvolution.Partitioned)]
    public void Process_turns_an_impulse_into_the_measured_responses_with_their_delays(SofaHrtfConvolution convolution)
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { DelayPerMeasurement = true, DelayFunction = (m, r) => (m % 3) + 2 * r };
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, Raw(convolution));
        int lag = Lag(convolution);
        double worst = 0;

        //Act
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            HrtfRenderer renderer = Renderer(model);
            (float[] left, float[] right) = HrtfSignals.Render(renderer, HrtfSignals.Impulse(256), new HrtfRenderParameters(file.GetSourceWorldDirection(m), 1.5f));
            for (int ear = 0; ear < 2; ear++)
            {
                float[] output = ear == 0 ? left : right;
                int delay = (m % 3) + 2 * ear;
                for (int k = 0; k + lag < output.Length; k++)
                {
                    int n = k - delay;
                    double expected = n >= 0 && n < fixture.Samples ? (float)SofaFixture.IrValue(m, ear, n) : 0.0;
                    worst = Math.Max(worst, Math.Abs(output[k + lag] - expected));
                }
                for (int k = 0; k < lag; k++)
                {
                    worst = Math.Max(worst, Math.Abs(output[k]));
                }
            }
        }

        //Assert
        worst.Should().BeLessThan(2e-5);
    }

    [Fact]
    public void Process_puts_a_source_on_the_left_in_the_left_ear_first_and_loudest()
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open());
        HrtfRenderer renderer = Renderer(model);

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(renderer, HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(-90f, 0f, 1.5f));

        //Assert
        HrtfSignals.Peak(left).Should().BeGreaterThan(2.5 * HrtfSignals.Peak(right));
        (HrtfSignals.PeakIndex(right) - HrtfSignals.PeakIndex(left)).Should().Be(12);
    }

    [Fact]
    public void Trimming_removes_the_same_leading_frames_from_every_response()
    {
        //Arrange
        SofaFixture fixture = new SofaFixture
        {
            DelayPerMeasurement = true,
            DelayFunction = (m, r) => (m % 3) + 2 * r,
            IrFunction = (m, r, k) => k < 6 ? 0.0 : SofaFixture.IrValue(m, r, k),
        };
        SofaFile file = fixture.Open();
        SofaHrtf untrimmed = SofaHrtf.FromFile(file, Raw());
        SofaHrtfOptions options = Raw();
        options.TrimLeadingDelay = true;
        options.TrimTail = true;
        SofaHrtf trimmed = SofaHrtf.FromFile(file, options);
        double worst = 0;

        //Act
        SofaHrtfPreparation preparation = trimmed.Prepare(Rate);
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            HrtfRenderParameters target = new HrtfRenderParameters(file.GetSourceWorldDirection(m), 1.5f);
            (float[] l0, float[] r0) = HrtfSignals.Render(Renderer(untrimmed), HrtfSignals.Impulse(64), target);
            (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(trimmed), HrtfSignals.Impulse(64), target);
            for (int k = 0; k + 6 < 64; k++)
            {
                worst = Math.Max(worst, Math.Abs(l1[k] - l0[k + 6]));
                worst = Math.Max(worst, Math.Abs(r1[k] - r0[k + 6]));
            }
        }

        //Assert
        preparation.LeadingFramesTrimmed.Should().Be(6);
        preparation.ImpulseResponseFrames.Should().BeLessThanOrEqualTo(16 + 4 - 6);
        worst.Should().BeLessThan(2e-5);
    }

    // ------------------------------------------------------------------ interpolation

    [Theory]
    [InlineData(15.0, 0.0)]
    [InlineData(40.0, 20.0)]
    [InlineData(200.0, -50.0)]
    public void Process_blends_the_responses_around_a_direction_by_the_lookup_weights(double azimuth, double elevation)
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { OmitDelay = true };
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, Raw());
        int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        int count = model.Lookup.Interpolate(HrtfSignals.World(azimuth, elevation), indices, weights);

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(32), HrtfSignals.Sofa(azimuth, elevation));

        //Assert
        count.Should().BeGreaterThan(1);
        for (int k = 0; k < fixture.Samples; k++)
        {
            double l = 0;
            double r = 0;
            for (int j = 0; j < count; j++)
            {
                l += weights[j] * (float)SofaFixture.IrValue(indices[j], 0, k);
                r += weights[j] * (float)SofaFixture.IrValue(indices[j], 1, k);
            }
            ((double)left[k]).Should().BeApproximately(l, 1e-5);
            ((double)right[k]).Should().BeApproximately(r, 1e-5);
        }
    }

    [Theory]
    [InlineData(10.0, 0.0, 0)]
    [InlineData(50.0, 5.0, 2)]
    [InlineData(100.0, 80.0, 12)]
    public void Nearest_mode_uses_the_nearest_measurement_unchanged(double azimuth, double elevation, int expected)
    {
        //Arrange
        SofaFixture fixture = new SofaFixture { OmitDelay = true };
        SofaHrtfOptions options = Raw();
        options.Interpolation = SofaHrtfInterpolation.Nearest;
        SofaHrtf model = SofaHrtf.FromFile(fixture.Open(), options);

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(32), HrtfSignals.Sofa(azimuth, elevation));

        //Assert
        for (int k = 0; k < fixture.Samples; k++)
        {
            left[k].Should().Be((float)SofaFixture.IrValue(expected, 0, k));
            right[k].Should().Be((float)SofaFixture.IrValue(expected, 1, k));
        }
    }

    // ------------------------------------------------------------------ rate conversion

    [Fact]
    public void A_file_at_44100_Hz_rendered_at_48000_Hz_keeps_its_response_and_its_delays()
    {
        //Arrange: the left ear arrives 4 samples earlier in the pulses, but Data.Delay delays it by
        // 2.5 samples, so the right ear lags by 1.5 samples at 44.1 kHz (34 microseconds).
        const double fileRate = 44100;
        SofaFixture fixture = new SofaFixture
        {
            SamplingRate = fileRate,
            Samples = 96,
            Sources = new[] { (0.0, 0.0, 1.5), (120.0, 0.0, 1.5), (240.0, 0.0, 1.5) },
            DelayFunction = (m, r) => r == 0 ? 2.5 : 0.0,
            IrFunction = (m, r, k) => (r == 0 ? 1.0 : 0.6) * SyntheticHead.Pulse(k, r == 0 ? 30.0 : 34.0),
        };
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, Raw());
        HrtfRenderParameters front = HrtfSignals.Sofa(0, 0);
        double[] fileLevels = { SofaHrtf.MeasureLoudnessGain(file.GetImpulseResponse(0, 0), fileRate), SofaHrtf.MeasureLoudnessGain(file.GetImpulseResponse(0, 1), fileRate) };

        //Act
        (float[] il, float[] ir) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(512), front);
        double[] renderedLevels = { SofaHrtf.MeasureLoudnessGain(il, Rate), SofaHrtf.MeasureLoudnessGain(ir, Rate) };
        double[] gainErrorsDb = new double[3];
        double phaseDifference = 0;
        double[] frequencies = { 1000, 7000, 15000 };
        for (int f = 0; f < frequencies.Length; f++)
        {
            float[] sine = HrtfSignals.Sine(frequencies[f], 9600);
            (float[] sl, float[] sr) = HrtfSignals.Render(Renderer(model), sine, front);
            (double amplitude, double phaseL) = HrtfSignals.Fit(sl.AsSpan(2400, 4800), frequencies[f], 2400);
            double expected = 0.5 * HrtfSignals.Magnitude(file.GetImpulseResponse(0, 0), frequencies[f], fileRate);
            gainErrorsDb[f] = 20 * Math.Log10(amplitude / expected);
            if (f == 0)
            {
                (double _, double phaseR) = HrtfSignals.Fit(sr.AsSpan(2400, 4800), frequencies[f], 2400);
                phaseDifference = phaseL - phaseR;
            }
        }

        //Assert
        for (int ear = 0; ear < 2; ear++)
        {
            (10 * Math.Log10(renderedLevels[ear] / fileLevels[ear])).Should().BeApproximately(0.0, 0.02);
        }
        gainErrorsDb.Should().OnlyContain(e => Math.Abs(e) < 0.02);
        phaseDifference.Should().BeApproximately(2 * Math.PI * 1000 * 1.5 / fileRate, 0.002);
    }

    [Fact]
    public void A_fractional_delay_at_the_files_own_rate_is_applied_band_limited()
    {
        //Arrange
        SofaFixture fixture = new SofaFixture
        {
            Samples = 64,
            Sources = new[] { (0.0, 0.0, 1.5), (120.0, 0.0, 1.5), (240.0, 0.0, 1.5) },
            DelayFunction = (m, r) => r == 0 ? 0.0 : 0.5,
            IrFunction = (m, r, k) => SyntheticHead.Pulse(k, 20.0),
        };
        SofaHrtf model = SofaHrtf.FromFile(fixture.Open(), Raw());

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Sine(2000, 4800), HrtfSignals.Sofa(0, 0));
        (double al, double pl) = HrtfSignals.Fit(left.AsSpan(1200, 2400), 2000, 1200);
        (double ar, double pr) = HrtfSignals.Fit(right.AsSpan(1200, 2400), 2000, 1200);

        //Assert
        (ar / al).Should().BeApproximately(1.0, 1e-3);
        (pl - pr).Should().BeApproximately(2 * Math.PI * 2000 * 0.5 / Rate, 1e-3);
    }

    // ------------------------------------------------------------------ level

    [Fact]
    public void Frontal_normalisation_makes_a_source_straight_ahead_as_loud_as_through_the_analytic_head()
    {
        //Arrange
        SofaFixture fixture = SyntheticHead.Fixture();
        SofaFixture louder = new SofaFixture { Sources = fixture.Sources, Samples = 64, OmitDelay = true, IrFunction = (m, r, k) => 7.0 * fixture.IrFunction(m, r, k) };
        SofaHrtf model = SofaHrtf.FromFile(louder.Open());

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(0, 0, 1.5f));
        double level = 0.5 * (SofaHrtf.MeasureLoudnessGain(left, Rate) + SofaHrtf.MeasureLoudnessGain(right, Rate));

        //Assert
        (10 * Math.Log10(level / SofaHrtf.ReferenceLoudnessGain)).Should().BeApproximately(0.0, 0.01);
        (10 * Math.Log10(SofaHrtf.ReferenceLoudnessGain)).Should().BeInRange(-4.0, 0.0);
        model.NormalizationGainDb.Should().BeLessThan(-16.0);
    }

    [Fact]
    public void Diffuse_field_normalisation_gives_the_mean_over_every_measurement_the_reference_loudness_gain()
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture().Open();
        SofaHrtf model = SofaHrtf.FromFile(file, new SofaHrtfOptions { Normalization = SofaHrtfNormalization.DiffuseField, Interpolation = SofaHrtfInterpolation.Nearest });
        double sum = 0;

        //Act
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(128), new HrtfRenderParameters(file.GetSourceWorldDirection(m), 1.5f));
            sum += 0.5 * (SofaHrtf.MeasureLoudnessGain(left, Rate) + SofaHrtf.MeasureLoudnessGain(right, Rate));
        }

        //Assert
        (10 * Math.Log10(sum / file.MeasurementCount / SofaHrtf.ReferenceLoudnessGain)).Should().BeApproximately(0.0, 0.01);
    }

    [Theory]
    [InlineData(SofaHrtfNormalization.None)]
    [InlineData(SofaHrtfNormalization.Frontal)]
    public void GainDb_scales_the_output(SofaHrtfNormalization normalization)
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture().Open();
        SofaHrtf plain = SofaHrtf.FromFile(file, new SofaHrtfOptions { Normalization = normalization });
        SofaHrtf louder = SofaHrtf.FromFile(file, new SofaHrtfOptions { Normalization = normalization, GainDb = 6f });
        float[] noise = HrtfSignals.Noise(2048, 3);
        HrtfRenderParameters target = HrtfRenderParameters.FromAngles(37, 12, 1.5f);

        //Act
        (float[] l0, float[] r0) = HrtfSignals.Render(Renderer(plain), noise, target);
        (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(louder), noise, target);

        //Assert
        double ratio = Math.Pow(10, 6.0 / 20.0);
        for (int i = 0; i < noise.Length; i++)
        {
            ((double)l1[i]).Should().BeApproximately(l0[i] * ratio, 1e-5);
            ((double)r1[i]).Should().BeApproximately(r0[i] * ratio, 1e-5);
        }
        if (normalization == SofaHrtfNormalization.None)
        {
            plain.NormalizationGainDb.Should().Be(0.0);
        }
    }

    [Fact]
    public void No_normalisation_renders_the_files_own_level()
    {
        //Arrange
        SofaFixture fixture = SyntheticHead.Fixture();
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, new SofaHrtfOptions { Normalization = SofaHrtfNormalization.None, Interpolation = SofaHrtfInterpolation.Nearest });

        //Act
        (float[] left, float[] _) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(0, 0, 1.5f));

        //Assert
        HrtfSignals.Peak(left).Should().BeApproximately(HrtfSignals.Peak(file.GetImpulseResponse(0, 0)), 1e-6);
    }

    // ------------------------------------------------------------------ mirror

    [Fact]
    public void MirrorLeftRight_renders_a_source_on_one_side_as_the_file_has_it_on_the_other()
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture().Open();
        SofaHrtf plain = SofaHrtf.FromFile(file);
        SofaHrtf mirrored = SofaHrtf.FromFile(file, new SofaHrtfOptions { MirrorLeftRight = true });
        float[] noise = HrtfSignals.Noise(1024, 9);

        //Act
        (float[] l0, float[] r0) = HrtfSignals.Render(Renderer(plain), noise, HrtfRenderParameters.FromAngles(-63, 17, 1.5f));
        (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(mirrored), noise, HrtfRenderParameters.FromAngles(63, 17, 1.5f));

        //Assert
        l1.Should().Equal(l0);
        r1.Should().Equal(r0);
        HrtfSignals.Rms(l0).Should().BeGreaterThan(HrtfSignals.Rms(r0));
    }

    // ------------------------------------------------------------------ movement

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfInterpolation.Interpolated)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfInterpolation.Nearest)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfInterpolation.Interpolated)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfInterpolation.Nearest)]
    public void A_fast_moving_source_does_not_click(SofaHrtfConvolution convolution, SofaHrtfInterpolation interpolation)
    {
        //Arrange: one turn per second on a 30-degree grid, a 500 Hz tone.
        SofaFixture fixture = SyntheticHead.Fixture(30.0, elevations: false);
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, new SofaHrtfOptions { Normalization = SofaHrtfNormalization.None, Convolution = convolution, Interpolation = interpolation, TrimLeadingDelay = false });
        const int frames = Rate;
        float[] tone = HrtfSignals.Sine(500, frames);
        Func<int, HrtfRenderParameters> orbit = i => HrtfRenderParameters.FromAngles(360f * (i + 32) / Rate, 0f, 1.5f);

        // The same orbit with the nearest measurement switched in hard at every call: what the
        // output would be without the crossfade.
        float[] hard = new float[frames];
        for (int start = 0; start < frames; start += 32)
        {
            int m = model.Lookup.FindNearest(orbit(start).Direction);
            ReadOnlySpan<float> h = file.GetImpulseResponse(m, 0);
            for (int i = start; i < start + 32; i++)
            {
                double sum = 0;
                for (int k = 0; k < h.Length && k <= i; k++)
                {
                    sum += h[k] * tone[i - k];
                }
                hard[i] = (float)sum;
            }
        }

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), tone, orbit);
        int from = 512;
        double smoothL = HrtfSignals.MaxSecondDifference(left, from) / HrtfSignals.Peak(left.AsSpan(from));
        double smoothR = HrtfSignals.MaxSecondDifference(right, from) / HrtfSignals.Peak(right.AsSpan(from));
        double clicky = HrtfSignals.MaxSecondDifference(hard, from) / HrtfSignals.Peak(hard.AsSpan(from));
        double steady = Math.Pow(2 * Math.PI * 500 / Rate, 2);

        //Assert: about the second difference of a steady 500 Hz tone (interpolated), or a few
        // times it (nearest, which crossfades whole measurements), while hard switching is about
        // forty times it.
        double bound = interpolation == SofaHrtfInterpolation.Interpolated ? 1.5 * steady : 4 * steady;
        clicky.Should().BeGreaterThan(20 * steady);
        smoothL.Should().BeLessThan(bound);
        smoothR.Should().BeLessThan(bound);
    }

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.KeepInImpulseResponses, 5.0)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.KeepInImpulseResponses, 5.0)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.ExtractOnsets, 15.0)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.ExtractOnsets, 15.0)]
    public void A_moving_source_changes_level_smoothly_between_short_windows(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays, double grid)
    {
        //Arrange: noise orbiting once a second; 10 ms windows. (Keeping the delays in the
        // responses on a COARSE grid mixes two arrivals between measurements, which dips the level
        // by up to a few dB - the reason ExtractOnsets exists - so that mode is tested on a grid
        // as fine as real measured sets have.)
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture(grid).Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays });
        float[] noise = HrtfSignals.Noise(Rate, 5);
        const int window = 480;

        //Act
        (float[] left, float[] _) = HrtfSignals.Render(Renderer(model), noise, i => HrtfRenderParameters.FromAngles(360f * i / Rate, 10f, 1.5f));
        double worst = 0;
        for (int w = 2; w + 1 < Rate / window; w++)
        {
            double a = HrtfSignals.Rms(left.AsSpan(w * window, window));
            double b = HrtfSignals.Rms(left.AsSpan((w + 1) * window, window));
            worst = Math.Max(worst, Math.Abs(20 * Math.Log10(b / a)));
        }

        //Assert: 10 ms windows of noise alone differ by up to about 1.2 dB.
        worst.Should().BeLessThan(1.6);
    }

    // ------------------------------------------------------------------ linear time-invariant behaviour

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, 32)]
    [InlineData(SofaHrtfConvolution.TimeDomain, 7)]
    [InlineData(SofaHrtfConvolution.Partitioned, 32)]
    [InlineData(SofaHrtfConvolution.Partitioned, 100)]
    public void A_still_source_is_a_fixed_filter_whatever_the_call_sizes(SofaHrtfConvolution convolution, int block)
    {
        //Arrange
        SofaFixture fixture = SyntheticHead.Fixture();
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file, Raw(convolution));
        Vector3 direction = HrtfSignals.World(15, 10);
        int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        int count = model.Lookup.Interpolate(direction, indices, weights);
        double[][] h = { new double[fixture.Samples], new double[fixture.Samples] };
        for (int ear = 0; ear < 2; ear++)
        {
            for (int j = 0; j < count; j++)
            {
                ReadOnlySpan<float> ir = file.GetImpulseResponse(indices[j], ear);
                for (int k = 0; k < ir.Length; k++)
                {
                    h[ear][k] += weights[j] * ir[k];
                }
            }
        }
        float[] noise = HrtfSignals.Noise(4000, 11);
        int lag = Lag(convolution);

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(Renderer(model, block: Math.Max(block, 32)), noise, new HrtfRenderParameters(direction, 1.5f), block);
        double[] expectedL = HrtfSignals.Convolve(noise, h[0]);
        double[] expectedR = HrtfSignals.Convolve(noise, h[1]);

        //Assert
        double worst = 0;
        for (int i = 0; i + lag < noise.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(left[i + lag] - expectedL[i]));
            worst = Math.Max(worst, Math.Abs(right[i + lag] - expectedR[i]));
        }
        worst.Should().BeLessThan(2e-5);
    }

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.ExtractOnsets)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.ExtractOnsets)]
    public void Process_is_linear_in_its_input_while_the_source_moves(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays)
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays });
        float[] x1 = HrtfSignals.Noise(6000, 1);
        float[] x2 = HrtfSignals.Sine(700, 6000);
        float[] mix = new float[x1.Length];
        for (int i = 0; i < mix.Length; i++)
        {
            mix[i] = 0.7f * x1[i] - 1.3f * x2[i];
        }
        Func<int, HrtfRenderParameters> path = i => HrtfRenderParameters.FromAngles(250f * i / Rate, 40f * MathF.Sin(i / 3000f), 1.5f);

        //Act
        (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(model), x1, path);
        (float[] l2, float[] r2) = HrtfSignals.Render(Renderer(model), x2, path);
        (float[] lm, float[] rm) = HrtfSignals.Render(Renderer(model), mix, path);

        //Assert
        double worst = 0;
        for (int i = 0; i < mix.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(lm[i] - (0.7 * l1[i] - 1.3 * l2[i])));
            worst = Math.Max(worst, Math.Abs(rm[i] - (0.7 * r1[i] - 1.3 * r2[i])));
        }
        worst.Should().BeLessThan(1e-4);
    }

    [Fact]
    public void The_two_convolutions_agree_for_a_moving_source()
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture().Open();
        SofaHrtf direct = SofaHrtf.FromFile(file, new SofaHrtfOptions { Convolution = SofaHrtfConvolution.TimeDomain });
        SofaHrtf partitioned = SofaHrtf.FromFile(file, new SofaHrtfOptions { Convolution = SofaHrtfConvolution.Partitioned, PartitionFrames = Partition });
        float[] noise = HrtfSignals.Noise(Rate, 21);
        Func<int, HrtfRenderParameters> path = i => HrtfRenderParameters.FromAngles(90f * i / Rate, 20f, 1.5f);

        //Act: the partitioned output is a partition late; its filters follow the same path.
        (float[] l0, float[] r0) = HrtfSignals.Render(Renderer(direct), noise, path);
        (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(partitioned), noise, path);
        double error = 0;
        double signal = 0;
        for (int i = 1024; i + Partition < noise.Length; i++)
        {
            error += Math.Pow(l1[i + Partition] - l0[i], 2) + Math.Pow(r1[i + Partition] - r0[i], 2);
            signal += l0[i] * l0[i] + r0[i] * r0[i];
        }

        //Assert
        (10 * Math.Log10(error / signal)).Should().BeLessThan(-40.0);
        Renderer(partitioned).LatencyFrames.Should().Be(Renderer(direct).LatencyFrames + Partition);
    }

    // ------------------------------------------------------------------ latency

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.KeepInImpulseResponses, 0)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.KeepInImpulseResponses, Partition)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.ExtractOnsets, SofaHrtf.ExtractedDelayLatencyFrames)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.ExtractOnsets, Partition + SofaHrtf.ExtractedDelayLatencyFrames)]
    public void LatencyFrames_is_where_a_source_straight_ahead_arrives_and_never_changes(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays, int added)
    {
        //Arrange: left ear at 10 samples, right at 14, for every direction.
        SofaFixture fixture = new SofaFixture { OmitDelay = true, Samples = 32, IrFunction = (m, r, k) => SyntheticHead.Pulse(k, r == 0 ? 10 : 14) };
        SofaHrtf trimmed = SofaHrtf.FromFile(fixture.Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays, PartitionFrames = Partition });
        SofaHrtf untrimmed = SofaHrtf.FromFile(fixture.Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays, PartitionFrames = Partition, TrimLeadingDelay = false });
        HrtfRenderer renderer = Renderer(trimmed);
        int before = renderer.LatencyFrames;

        //Act
        (float[] left, float[] right) = HrtfSignals.Render(renderer, HrtfSignals.Impulse(512), i => HrtfRenderParameters.FromAngles(i, 0, 1.5f));
        renderer.Reset();
        int lead = trimmed.Prepare(Rate).LeadingFramesTrimmed;

        //Assert: the peaks are at 10 and 14 in the file; trimming (or, with extracted onsets, the
        // alignment of the remainders) moves them by a known amount.
        renderer.LatencyFrames.Should().Be(before);
        if (delays == SofaHrtfDelayHandling.KeepInImpulseResponses)
        {
            Renderer(untrimmed).LatencyFrames.Should().Be(12 + added);
            before.Should().Be(12 - lead + added);
        }
        else
        {
            double shift = trimmed.GetSet(Rate).ExtractedShift;
            before.Should().Be((int)Math.Round(12 + shift) + added - SofaHrtf.ExtractedDelayLatencyFrames);
        }
        ((HrtfSignals.PeakIndex(left) + HrtfSignals.PeakIndex(right)) / 2.0).Should().BeApproximately(before, 0.5);
        trimmed.Prepare(Rate).LatencyFrames.Should().Be(before);
    }

    // ------------------------------------------------------------------ onset extraction

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain)]
    [InlineData(SofaHrtfConvolution.Partitioned)]
    public void ExtractOnsets_renders_a_measured_direction_as_measured_below_the_band_edge(SofaHrtfConvolution convolution)
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture(30.0).Open();
        SofaHrtfOptions extract = Raw(convolution);
        extract.DelayHandling = SofaHrtfDelayHandling.ExtractOnsets;
        SofaHrtf kept = SofaHrtf.FromFile(file, Raw(convolution));
        SofaHrtf extracted = SofaHrtf.FromFile(file, extract);
        double shift = extracted.GetSet(Rate).ExtractedShift;
        double worstDb = 0;
        double worstPhase = 0;

        //Act: the same response, heard `shift` frames later.
        for (int m = 0; m < file.MeasurementCount; m += 5)
        {
            HrtfRenderParameters target = new HrtfRenderParameters(file.GetSourceWorldDirection(m), 1.5f);
            (float[] l0, float[] r0) = HrtfSignals.Render(Renderer(kept), HrtfSignals.Impulse(512), target);
            (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(extracted), HrtfSignals.Impulse(512), target);
            foreach ((float[] a, float[] b) in new[] { (l0, l1), (r0, r1) })
            {
                for (double f = 250; f <= 18000; f *= 1.25)
                {
                    (double ma, double pa) = Spectrum(a, f);
                    (double mb, double pb) = Spectrum(b, f);
                    worstDb = Math.Max(worstDb, Math.Abs(20 * Math.Log10(mb / ma)));
                    double phase = Math.IEEERemainder(pb - pa + 2 * Math.PI * f * shift / Rate, 2 * Math.PI);
                    worstPhase = Math.Max(worstPhase, Math.Abs(phase));
                }
            }
        }

        //Assert
        worstDb.Should().BeLessThan(0.05);
        worstPhase.Should().BeLessThan(0.01);
    }

    private static (double Magnitude, double Phase) Spectrum(float[] h, double frequency)
    {
        double re = 0;
        double im = 0;
        for (int n = 0; n < h.Length; n++)
        {
            double w = 2 * Math.PI * frequency * n / Rate;
            re += h[n] * Math.Cos(w);
            im -= h[n] * Math.Sin(w);
        }
        return (Math.Sqrt(re * re + im * im), Math.Atan2(im, re));
    }

    [Fact]
    public void ExtractOnsets_interpolates_the_arrival_time_instead_of_mixing_two_arrivals()
    {
        //Arrange: the same pulse, arriving 3 samples later at every other ring azimuth.
        SofaFixture fixture = new SofaFixture { OmitDelay = true, Samples = 64, IrFunction = (m, r, k) => SyntheticHead.Pulse(k, 20 + 3 * (m % 2)) };
        SofaFile file = fixture.Open();
        SofaHrtf kept = SofaHrtf.FromFile(file, Raw());
        SofaHrtfOptions options = Raw();
        options.DelayHandling = SofaHrtfDelayHandling.ExtractOnsets;
        SofaHrtf extracted = SofaHrtf.FromFile(file, options);
        HrtfRenderParameters between = HrtfSignals.Sofa(15, 0);

        //Act
        (float[] l0, float[] _) = HrtfSignals.Render(Renderer(kept), HrtfSignals.Impulse(256), between);
        (float[] l1, float[] _) = HrtfSignals.Render(Renderer(extracted), HrtfSignals.Impulse(256), between);

        //Assert: two arrivals 3 samples apart cancel at 8 kHz; one interpolated arrival does not.
        (HrtfSignals.Magnitude(l0, 8000, Rate) / HrtfSignals.Magnitude(l0, 1000, Rate)).Should().BeLessThan(0.1);
        (HrtfSignals.Magnitude(l1, 8000, Rate) / HrtfSignals.Magnitude(l1, 1000, Rate)).Should().BeGreaterThan(0.95);
    }

    // ------------------------------------------------------------------ distance

    [Fact]
    public void A_file_measured_at_two_distances_uses_the_source_distance_for_the_ear_difference_only()
    {
        //Arrange: the near ring has a larger level difference between the ears than the far one,
        // and is twice as loud overall.
        (double, double, double)[] near = SyntheticHead.Grid(30.0, 1.0);
        (double, double, double)[] far = SyntheticHead.Grid(30.0, 2.0);
        (double Azimuth, double Elevation, double Radius)[] sources = near.Concat(far).ToArray();
        SofaFixture fixture = new SofaFixture
        {
            Sources = sources,
            Samples = 64,
            OmitDelay = true,
            IrFunction = (m, r, k) =>
            {
                double side = SyntheticHead.Lateral(sources[m].Azimuth, sources[m].Elevation) * (r == 0 ? 1 : -1);
                bool isNear = sources[m].Radius < 1.5;
                return (isNear ? 2.0 : 1.0) * (1.0 + (isNear ? 0.6 : 0.2) * side) * SyntheticHead.Pulse(k, 20);
            },
        };
        SofaFile file = fixture.Open();
        SofaHrtf model = SofaHrtf.FromFile(file);
        SofaHrtf ignoring = SofaHrtf.FromFile(file, new SofaHrtfOptions { UseMeasuredDistances = false });
        double Ild(SofaHrtf hrtf, float distance)
        {
            (float[] l, float[] r) = HrtfSignals.Render(Renderer(hrtf), HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(90, 0, distance));
            return 20 * Math.Log10(HrtfSignals.Peak(r) / HrtfSignals.Peak(l));
        }
        double Front(SofaHrtf hrtf, float distance)
        {
            (float[] l, float[] _) = HrtfSignals.Render(Renderer(hrtf), HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(0, 0, distance));
            return HrtfSignals.Peak(l);
        }

        //Act
        double ildNear = Ild(model, 1.0f);
        double ildMiddle = Ild(model, 1.5f);
        double ildFar = Ild(model, 2.0f);

        //Assert
        model.Lookup.ShellCount.Should().Be(2);
        ildNear.Should().BeApproximately(20 * Math.Log10(1.6 / 0.4), 0.01);
        ildFar.Should().BeApproximately(20 * Math.Log10(1.2 / 0.8), 0.01);
        ildMiddle.Should().BeInRange(ildFar + 0.5, ildNear - 0.5);
        Front(model, 1.0f).Should().BeApproximately(Front(model, 2.0f), 1e-5);
        Ild(ignoring, 1.0f).Should().BeApproximately(Ild(ignoring, 2.0f), 1e-6);
    }

    // ------------------------------------------------------------------ state and threads

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.ExtractOnsets)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.ExtractOnsets)]
    public void Reset_forgets_everything_and_renders_like_a_new_renderer(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays)
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays });
        HrtfRenderer used = Renderer(model);
        HrtfSignals.Render(used, HrtfSignals.Noise(3000, 4), i => HrtfRenderParameters.FromAngles(i * 0.1f, 30f, 1.5f), 32);
        float[] input = HrtfSignals.Noise(1000, 8);
        HrtfRenderParameters target = HrtfRenderParameters.FromAngles(-120, -20, 1.5f);

        //Act
        used.Reset();
        (float[] l0, float[] r0) = HrtfSignals.Render(used, input, target);
        (float[] l1, float[] r1) = HrtfSignals.Render(Renderer(model), input, target);

        //Assert
        l0.Should().Equal(l1);
        r0.Should().Equal(r1);
    }

    [Theory]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.TimeDomain, SofaHrtfDelayHandling.ExtractOnsets)]
    [InlineData(SofaHrtfConvolution.Partitioned, SofaHrtfDelayHandling.ExtractOnsets)]
    public void Process_and_Reset_do_not_allocate(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays)
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open(), new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays });
        HrtfRenderer renderer = Renderer(model);
        float[] input = HrtfSignals.Noise(32, 2);
        float[] left = new float[32];
        float[] right = new float[32];
        HrtfRenderParameters[] path = Enumerable.Range(0, 400).Select(i => HrtfRenderParameters.FromAngles(i * 2.7f, 25f * MathF.Sin(i * 0.05f), 1.5f)).ToArray();
        Action run = () =>
        {
            for (int i = 0; i < path.Length; i++)
            {
                renderer.Process(input, path[i], left, right);
            }
            renderer.Reset();
        };
        run();

        //Act
        long allocated = AllocationProbe.LowestBytes(run);

        //Assert
        allocated.Should().Be(0L);
    }

    [Fact]
    public void CreateRenderer_is_safe_from_many_threads_at_once_and_prepares_each_rate_once()
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture(rate: 44100).Open());
        ConcurrentBag<(int Rate, float[] Left)> results = new ConcurrentBag<(int, float[])>();
        int[] rates = { 44100, 48000, 96000 };

        //Act
        Parallel.For(0, 48, new ParallelOptions { MaxDegreeOfParallelism = 12 }, i =>
        {
            int rate = rates[i % rates.Length];
            HrtfRenderer renderer = model.CreateRenderer(new HrtfRendererSetup(rate, 32));
            (float[] left, float[] _) = HrtfSignals.Render(renderer, HrtfSignals.Impulse(128), HrtfRenderParameters.FromAngles(33, 5, 1.5f));
            results.Add((rate, left));
        });

        //Assert
        foreach (int rate in rates)
        {
            float[][] same = results.Where(r => r.Rate == rate).Select(r => r.Left).ToArray();
            same.Length.Should().Be(16);
            foreach (float[] left in same)
            {
                left.Should().Equal(same[0]);
            }
            model.GetSet(rate).Should().BeSameAs(model.GetSet(rate));
        }
    }

    // ------------------------------------------------------------------ API surface

    [Fact]
    public void Prepare_reports_the_convolution_latency_and_cost()
    {
        //Arrange
        SofaFile file = SyntheticHead.Fixture(samples: 400).Open();
        SofaHrtf automatic = SofaHrtf.FromFile(file, new SofaHrtfOptions { TrimTail = false });
        SofaHrtf direct = SofaHrtf.FromFile(file, new SofaHrtfOptions { TrimTail = false, Convolution = SofaHrtfConvolution.TimeDomain });

        //Act
        SofaHrtfPreparation a = automatic.Prepare(Rate);
        SofaHrtfPreparation d = direct.Prepare(Rate);

        //Assert
        a.Convolution.Should().Be(SofaHrtfConvolution.Partitioned);
        a.PartitionFrames.Should().Be(128);
        d.Convolution.Should().Be(SofaHrtfConvolution.TimeDomain);
        d.PartitionFrames.Should().Be(0);
        a.LatencyFrames.Should().Be(d.LatencyFrames + 128);
        a.LatencyFrames.Should().Be(Renderer(automatic).LatencyFrames);
        a.SampleRate.Should().Be(Rate);
        a.SharedMemoryBytes.Should().BeGreaterThan(0);
        a.RendererMemoryBytes.Should().BeGreaterThan(0);
        a.MultiplyAddsPerFrame.Should().BeLessThan(d.MultiplyAddsPerFrame);
        a.WasTruncated.Should().BeFalse();
        a.ToString().Should().Contain("partitioned");
    }

    [Fact]
    public void MaxImpulseResponseFrames_cuts_long_responses_and_says_so()
    {
        //Arrange
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture(samples: 400).Open(), new SofaHrtfOptions { TrimTail = false, TrimLeadingDelay = false, MaxImpulseResponseFrames = 100 });

        //Act
        SofaHrtfPreparation preparation = model.Prepare(Rate);

        //Assert
        preparation.ImpulseResponseFrames.Should().Be(100);
        preparation.WasTruncated.Should().BeTrue();
    }

    [Fact]
    public void Load_reads_a_file_or_a_stream_and_names_the_model()
    {
        //Arrange
        byte[] bytes = SyntheticHead.Fixture().Build();
        string path = Path.Combine(Path.GetTempPath(), "codebrix-sofa-" + Guid.NewGuid().ToString("N") + ".sofa");
        File.WriteAllBytes(path, bytes);
        try
        {
            //Act
            SofaHrtf fromPath = SofaHrtf.Load(path);
            SofaHrtf fromStream = SofaHrtf.Load(new MemoryStream(bytes));
            SofaHrtf named = SofaHrtf.Load(new MemoryStream(bytes), new SofaHrtfOptions { Name = "My head" });

            //Assert
            fromPath.Name.Should().Be(Path.GetFileNameWithoutExtension(path));
            fromStream.Name.Should().Be("Synthetic HRIR fixture");
            named.Name.Should().Be("My head");
            named.ToString().Should().Be("My head");
            fromPath.File.MeasurementCount.Should().Be(fromStream.File.MeasurementCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Options_are_copied_and_validated()
    {
        //Arrange
        SofaHrtfOptions options = new SofaHrtfOptions { GainDb = 3f };
        SofaFile file = SyntheticHead.Fixture().Open();

        //Act
        SofaHrtf model = SofaHrtf.FromFile(file, options);
        options.GainDb = -12f;
        Action badGain = () => SofaHrtf.FromFile(file, new SofaHrtfOptions { GainDb = 100f });
        Action badPartition = () => SofaHrtf.FromFile(file, new SofaHrtfOptions { PartitionFrames = 100 });
        Action badThreshold = () => SofaHrtf.FromFile(file, new SofaHrtfOptions { TrimThresholdDb = 0f });
        Action badCap = () => SofaHrtf.FromFile(file, new SofaHrtfOptions { MaxImpulseResponseFrames = 4 });
        Action badEnum = () => SofaHrtf.FromFile(file, new SofaHrtfOptions { Interpolation = (SofaHrtfInterpolation)42 });

        //Assert
        model.Options.GainDb.Should().Be(3f);
        badGain.Should().Throw<ArgumentOutOfRangeException>();
        badPartition.Should().Throw<ArgumentOutOfRangeException>();
        badThreshold.Should().Throw<ArgumentOutOfRangeException>();
        badCap.Should().Throw<ArgumentOutOfRangeException>();
        badEnum.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Errors_name_what_is_wrong()
    {
        //Arrange
        SofaFile silent = new SofaFixture { OmitDelay = true, IrFunction = (m, r, k) => 0.0 }.Open();
        SofaHrtf model = SofaHrtf.FromFile(SyntheticHead.Fixture().Open());

        //Act
        Action missing = () => SofaHrtf.Load(Path.Combine(Path.GetTempPath(), "no-such-file-" + Guid.NewGuid().ToString("N") + ".sofa"));
        Action garbage = () => SofaHrtf.Load(new MemoryStream(new byte[4096]));
        Action wrongConvention = () => SofaHrtf.Load(new MemoryStream(new SofaFixture { Convention = "SimpleFreeFieldHRTF" }.Build()));
        Action allSilent = () => SofaHrtf.FromFile(silent).Prepare(Rate);
        Action badRate = () => model.Prepare(0);
        Action badSetup = () => model.CreateRenderer(default);
        Action nullPath = () => SofaHrtf.Load((string)null);
        Action nullFile = () => SofaHrtf.FromFile(null);

        //Assert
        missing.Should().Throw<IOException>();
        garbage.Should().Throw<SofaException>();
        wrongConvention.Should().Throw<SofaFormatException>().WithMessage("*SimpleFreeFieldHRTF*");
        allSilent.Should().Throw<SofaFormatException>().WithMessage("*silent*");
        badRate.Should().Throw<ArgumentOutOfRangeException>();
        badSetup.Should().Throw<ArgumentException>();
        nullPath.Should().Throw<ArgumentNullException>();
        nullFile.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void MeasureLoudnessGain_is_one_for_a_unit_impulse_and_scales_with_power()
    {
        //Arrange
        float[] impulse = HrtfSignals.Impulse(64, 5);
        float[] half = impulse.Select(v => v * 0.5f).ToArray();

        //Act
        double unit = SofaHrtf.MeasureLoudnessGain(impulse, 48000);
        double quarter = SofaHrtf.MeasureLoudnessGain(half, 48000);
        Action bad = () => SofaHrtf.MeasureLoudnessGain(impulse, 0);

        //Assert
        unit.Should().BeApproximately(1.0, 1e-9);
        quarter.Should().BeApproximately(0.25, 1e-9);
        SofaHrtf.MeasureLoudnessGain(ReadOnlySpan<float>.Empty, 48000).Should().Be(0.0);
        bad.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(20.0, -13.3)]
    [InlineData(60.0, -2.9)]
    [InlineData(1000.0, 0.7)]
    [InlineData(2000.0, 3.1)]
    [InlineData(10000.0, 4.0)]
    public void The_loudness_weighting_is_the_loudness_meters_K_weighting(double hertz, double expectedDb)
    {
        //Act
        double db = 10 * Math.Log10(CodeBrix.Audio.Sofa.Internal.Rendering.LoudnessMeter.KWeightingPower(hertz));

        //Assert
        db.Should().BeApproximately(expectedDb, 0.1);
    }
}
