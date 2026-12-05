using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.Audio.Sofa.Tests.Utils;
using CodeBrix.Audio.Spatial.Hrtf;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

/// <summary>
/// The measured-HRTF renderer over the real-file corpus. Runs only when CODEBRIX_AUDIO_SOFA_CORPUS
/// names a folder of real SOFA files (see <see cref="SofaCorpusTests"/>). Every *.sofa in the
/// folder root is loaded as a model at 48 kHz and rendered.
/// </summary>
public class SofaHrtfCorpusTests
{
    private const string Variable = "CODEBRIX_AUDIO_SOFA_CORPUS";
    private const int Rate = HrtfSignals.Rate;

    /// <summary>Files whose azimuth runs clockwise, against the SOFA convention (left and right swapped).</summary>
    private static readonly string[] Mirrored = { "dist_1.0m.sofa" };

    private static IEnumerable<(string Name, SofaHrtf Model)> Models(SofaHrtfOptions template = null)
    {
        string folder = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set " + Variable + " to a folder of real SOFA files to run the corpus tests.");
        Directory.Exists(folder).Should().BeTrue("the folder named by " + Variable + " must exist");
        string[] files = Directory.GetFiles(folder, "*.sofa", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        files.Should().NotBeEmpty();
        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            SofaHrtfOptions options = (template ?? new SofaHrtfOptions()).Clone();
            options.MirrorLeftRight = Mirrored.Contains(name);
            yield return (name, SofaHrtf.Load(path, options));
        }
    }

    private static HrtfRenderer Renderer(SofaHrtf model) => model.CreateRenderer(new HrtfRendererSetup(Rate, 32));

    [Theory]
    [InlineData(SofaHrtfConvolution.Automatic, SofaHrtfDelayHandling.KeepInImpulseResponses)]
    [InlineData(SofaHrtfConvolution.Automatic, SofaHrtfDelayHandling.ExtractOnsets)]
    public void Every_corpus_file_puts_a_left_source_louder_and_earlier_in_the_left_ear(SofaHrtfConvolution convolution, SofaHrtfDelayHandling delays)
    {
        //Arrange
        List<string> problems = new List<string>();
        int checkedFiles = 0;

        //Act
        foreach ((string name, SofaHrtf model) in Models(new SofaHrtfOptions { Convolution = convolution, DelayHandling = delays }))
        {
            checkedFiles++;
            foreach ((float azimuth, bool leftSide) in new[] { (-90f, true), (90f, false), (-45f, true), (135f, false) })
            {
                (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), HrtfSignals.Impulse(4096), HrtfRenderParameters.FromAngles(azimuth, 0f, 1.5f));
                if (!left.Concat(right).All(float.IsFinite))
                {
                    problems.Add(name + ": non-finite output");
                    continue;
                }
                float[] near = leftSide ? left : right;
                float[] far = leftSide ? right : left;
                double nearLevel = HrtfSignals.Rms(near);
                double farLevel = HrtfSignals.Rms(far);
                int nearOnset = Onset(near);
                int farOnset = Onset(far);
                if (!(nearLevel > 1.4 * farLevel) || nearOnset > farOnset)
                {
                    problems.Add(name + " at " + azimuth + ": near/far level " + (nearLevel / farLevel).ToString("0.00") + ", onsets " + nearOnset + " / " + farOnset);
                }
            }
        }

        //Assert
        checkedFiles.Should().BeGreaterThan(0);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Every_corpus_file_renders_a_fast_orbit_without_clicks()
    {
        //Arrange: one turn per second, rising from -30 to +60 degrees, a 500 Hz tone.
        List<string> problems = new List<string>();
        float[] tone = HrtfSignals.Sine(500, Rate);
        double steady = Math.Pow(2 * Math.PI * 500 / Rate, 2);
        Func<int, HrtfRenderParameters> orbit = i => HrtfRenderParameters.FromAngles(360f * i / Rate, -30f + 90f * i / Rate, 1.5f);

        //Act
        foreach ((string name, SofaHrtf model) in Models())
        {
            (float[] left, float[] right) = HrtfSignals.Render(Renderer(model), tone, orbit);
            foreach (float[] ear in new[] { left, right })
            {
                double ratio = HrtfSignals.MaxSecondDifference(ear, 4096) / HrtfSignals.Peak(ear.AsSpan(4096)) / steady;
                if (!(ratio < 2.0))
                {
                    problems.Add(name + ": largest second difference " + ratio.ToString("0.00") + " times a steady tone's");
                }
            }
        }

        //Assert
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Every_corpus_file_prepares_at_the_common_output_rates_with_the_reference_loudness_ahead()
    {
        //Arrange
        List<string> problems = new List<string>();

        //Act
        foreach ((string name, SofaHrtf model) in Models())
        {
            foreach (int rate in new[] { 44100, 48000, 96000 })
            {
                SofaHrtfPreparation preparation = model.Prepare(rate);
                HrtfRenderer renderer = model.CreateRenderer(new HrtfRendererSetup(rate, 32));
                (float[] left, float[] right) = HrtfSignals.Render(renderer, HrtfSignals.Impulse(8192), HrtfRenderParameters.FromAngles(0, 0, 1.5f));
                double level = 10 * Math.Log10(0.5 * (SofaHrtf.MeasureLoudnessGain(left, rate) + SofaHrtf.MeasureLoudnessGain(right, rate)) / SofaHrtf.ReferenceLoudnessGain);
                if (Math.Abs(level) > 0.1 || preparation.WasTruncated || renderer.LatencyFrames != preparation.LatencyFrames)
                {
                    problems.Add(name + " at " + rate + " Hz: frontal level " + level.ToString("0.00") + " dB from the reference; " + preparation);
                }
            }
        }

        //Assert
        problems.Should().BeEmpty();
    }

    private static int Onset(float[] ir)
    {
        double peak = HrtfSignals.Peak(ir);
        for (int i = 0; i < ir.Length; i++)
        {
            if (Math.Abs(ir[i]) >= 0.25 * peak)
            {
                return i;
            }
        }
        return ir.Length;
    }
}
