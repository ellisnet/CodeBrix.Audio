using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

/// <summary>
/// Real-file corpus tests. They run only when the environment variable
/// CODEBRIX_AUDIO_SOFA_CORPUS names a folder of real SOFA files (the repository keeps its corpus
/// in the git-ignored Downloaded/sofa-corpus/ folder; corpus files never enter the tracked tree).
/// Every *.sofa in the folder root must open as SimpleFreeFieldHRIR and pass the sanity checks;
/// every *.sofa in its other-conventions/ sub-folder must be rejected as "not supported".
/// Files whose names appear in <see cref="KnownFiles"/> are also checked against facts that were
/// cross-checked with an independent decoder (see the table's comment).
/// </summary>
public class SofaCorpusTests
{
    private const string Variable = "CODEBRIX_AUDIO_SOFA_CORPUS";

    /// <summary>
    /// Facts about the corpus files known to the tests. Rate, M, N, versions and the source
    /// position of measurement 0 come from the files' own variables and attributes; the impulse
    /// response samples were cross-checked against an independent pure-Python HDF5 walker and a
    /// numpy decode of every chunk (outside the repository), which agreed with this reader to
    /// the last bit. Values are float64 in the files and compared after the reader's single
    /// rounding to float32.
    /// </summary>
    private sealed record Facts(
        string Name,
        double Rate,
        int M,
        int N,
        string SofaVersion,
        string ConventionVersion,
        int Superblock,
        double[] FirstSamples,
        (double Azimuth, double Elevation, double Radius) FirstSource,
        double LastSample,
        double MiddleSample,
        bool MirroredAzimuth = false);

    private static readonly Facts[] KnownFiles =
    {
        new("AKO536081622_1_processed.sofa", 48000, 1625, 384, "1.0", "1.0", 2,
            new[] { 0.00020994239693076423, 5.185073353349622e-05, 9.01062068156821e-05, 0.00011192992263367885 }, (0, 90, 2), 0.00030866125978512744, 0.00894843186846037),
        // PKU-IOA: the conversion kept the database's own clockwise azimuth, so this file's
        // "left" (azimuth 90) holds the right-hand measurements. The reader reports the file as
        // written; the test records the quirk instead of failing on it.
        new("dist_1.0m.sofa", 65536, 807, 1024, "1.0", "1.0", 0,
            new[] { 0.00027140638060604497, 0.00027843929007413323, 0.0002459280296304037, 0.00023755004231969349 }, (0, -40, 1), -0.000281008806433849, 6.0080653823870594e-06, MirroredAzimuth: true),
        new("H3_48K_24bit_256tap_FIR_SOFA.sofa", 48000, 2818, 256, "1.0", "1.0", 0,
            new[] { 0.0, 0.0, 0.0, 0.0 }, (0, -90, 1.2), -5.352497100830078e-05, 0.009134650230407715),
        new("HRIR_CIRC360.sofa", 48000, 360, 128, "0.6", "0.4", 2,
            new[] { 0.0038658895064145327, 0.0018049004720523953, -0.0014467217260971665, -0.0026501815300434828 }, (0, -2.5044780613825424e-06, 3.25), 0.001863462501205504, 0.012905587442219257),
        new("hrtf_d_nh1059.sofa", 48000, 1550, 256, "2.1", "1.0", 2,
            new[] { 3.3385394004881164e-08, 1.0616462731150023e-07, -1.3581106905746765e-08, 1.0890061048485222e-06 }, (270, -30, 1.2), -2.2505938090944255e-07, 0.00012178928591310978),
        new("IRC_1002_C_44100.sofa", 44100, 187, 512, "1.0", "1.0", 0,
            new[] { -6.501590053637537e-05, -1.6391278547599834e-05, 2.4827469861662014e-05, -0.0005858039041600208 }, (0, -45, 2.060000000000002), -8.911994966866891e-05, 0.0030565362931153062),
        new("IRC_1100_R_HRIR_96000.sofa", 96000, 1680, 512, "1.0", "1.0", 0,
            new[] { 0.0, 8.986526682474412e-07, -9.520462037798103e-07, 1.3916198711196431e-06 }, (0, -32.50000000000001, 2.059999999999954), 0.0, 0.00021754358468756182),
        new("Mesh2HRTF.sofa", 48000, 1850, 320, "2.0", "1.0", 2,
            new[] { 0.024958510714037214, -0.025202152707979143, 0.025397036267084762, -0.025659655597076093 }, (0, -90, 1.5), 0.0029783951464856574, 0.000967206793176223),
        new("mit_kemar_normal_pinna.sofa", 44100, 710, 512, "1.0", "1.0", 2,
            new[] { 6.103515625e-05, 6.103515625e-05, 6.103515625e-05, 3.0517578125e-05 }, (0, -40, 1.4), -0.001739501953125, -0.001800537109375),
        new("p0001.sofa", 48000, 828, 256, "1.0", "1.0", 0,
            new[] { -4.934446197803552e-08, -1.8924603067399288e-07, -2.692529293166455e-06, -7.661872865310792e-06 }, (0, -45, 1.5), 0.0, 0.00023398032891214462),
        new("pp1_HRIRs_measured.sofa", 44100, 440, 256, "1.0", "1.0", 2,
            new[] { 0.0, 1.492182190074992e-06, 2.4939159228774056e-05, -8.851449305594189e-05 }, (0, 90, 1.47), 0.0, 0.008925842669332528),
        new("subject_003.sofa", 44100, 1250, 200, "1.0", "1.0", 2,
            new[] { -1.3234222251412575e-07, 1.2164067584308214e-06, -6.178613148222212e-06, 7.806318080838537e-07 }, (82.89292388955347, -7.053022130283186, 1.0), -5.13568265887443e-05, -0.000900403771083802),
        new("Subject1_HRIRs.sofa", 96000, 648, 2048, "1.0", "1.0", 2,
            new[] { 0.0, 0.0, 0.0, 0.0 }, (0, -57, 0.76), 0.0, 0.0015327512504853624),
        new("TestSOFA48_netcdf472.sofa", 48000, 836, 1024, "1.0", "1.0", 0,
            new[] { 4.322334671800348e-05, -0.0004846082509600845, 0.0004260474003149724, 6.712172049699484e-05 }, (0, -90, 2), 0.0, -0.00014960538544443088),
    };

    private static string Folder()
    {
        string folder = Environment.GetEnvironmentVariable(Variable);
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(folder), "Set " + Variable + " to a folder of real SOFA files to run the corpus tests.");
        Directory.Exists(folder).Should().BeTrue("the folder named by " + Variable + " must exist");
        return folder;
    }

    private static string[] HrirFiles(string folder)
    {
        string[] files = Directory.GetFiles(folder, "*.sofa", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        files.Should().NotBeEmpty("the corpus folder must hold at least one .sofa file");
        return files;
    }

    private static double Energy(ReadOnlySpan<float> ir)
    {
        double sum = 0;
        foreach (float x in ir)
        {
            sum += (double)x * x;
        }
        return sum;
    }

    private static int Onset(ReadOnlySpan<float> ir)
    {
        float peak = 0;
        foreach (float x in ir)
        {
            peak = Math.Max(peak, Math.Abs(x));
        }
        for (int i = 0; i < ir.Length; i++)
        {
            if (Math.Abs(ir[i]) >= 0.25f * peak)
            {
                return i;
            }
        }
        return ir.Length;
    }

    [Fact]
    public void Open_reads_every_corpus_file_consistently()
    {
        //Arrange
        string folder = Folder();
        List<string> problems = new List<string>();

        //Act
        foreach (string path in HrirFiles(folder))
        {
            string name = Path.GetFileName(path);
            SofaFile file = SofaFile.Open(path);
            int m = file.MeasurementCount;
            int n = file.SampleCount;
            if (file.ReceiverCount != 2 || file.ImpulseResponses.Length != m * 2 * n)
            {
                problems.Add(name + ": dimensions inconsistent");
            }
            if (file.SourcePositions.Count != 1 && file.SourcePositions.Count != m)
            {
                problems.Add(name + ": SourcePosition count " + file.SourcePositions.Count);
            }
            if (!(file.SamplingRate >= 8000 && file.SamplingRate <= 384000))
            {
                problems.Add(name + ": implausible sampling rate " + file.SamplingRate);
            }
            ReadOnlySpan<float> all = file.ImpulseResponses.Span;
            foreach (float x in all)
            {
                if (!float.IsFinite(x))
                {
                    problems.Add(name + ": non-finite sample");
                    break;
                }
            }
            int silent = 0;
            for (int i = 0; i < m; i++)
            {
                if (Energy(file.GetImpulseResponse(i, 0)) + Energy(file.GetImpulseResponse(i, 1)) < 1e-12)
                {
                    silent++;
                }
            }
            if (silent > m / 20)
            {
                problems.Add(name + ": " + silent + " of " + m + " measurements are silent");
            }
            for (int i = 0; i < m; i++)
            {
                for (int r = 0; r < 2; r++)
                {
                    if (!double.IsFinite(file.GetDelay(i, r)))
                    {
                        problems.Add(name + ": non-finite delay");
                    }
                }
            }
        }

        //Assert
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Open_puts_a_left_source_louder_and_earlier_in_the_left_ear()
    {
        //Arrange
        string folder = Folder();
        List<string> problems = new List<string>();

        //Act
        foreach (string path in HrirFiles(folder))
        {
            string name = Path.GetFileName(path);
            SofaFile file = SofaFile.Open(path);
            SofaDirectionLookup lookup = file.CreateDirectionLookup();
            bool mirrored = KnownFiles.FirstOrDefault(f => f.Name == name)?.MirroredAzimuth ?? false;
            foreach ((Vector3 direction, bool leftSide) in new[] { (new Vector3(-1, 0, 0), true), (new Vector3(1, 0, 0), false) })
            {
                int measurement = lookup.FindNearest(direction);
                int near = leftSide != mirrored ? SofaFile.LeftReceiver : SofaFile.RightReceiver;
                int far = 1 - near;
                double nearEnergy = Energy(file.GetImpulseResponse(measurement, near));
                double farEnergy = Energy(file.GetImpulseResponse(measurement, far));
                int nearOnset = Onset(file.GetImpulseResponse(measurement, near)) + (int)Math.Round(file.GetDelay(measurement, near));
                int farOnset = Onset(file.GetImpulseResponse(measurement, far)) + (int)Math.Round(file.GetDelay(measurement, far));
                if (!(nearEnergy > farEnergy) || nearOnset > farOnset)
                {
                    problems.Add(name + ": source " + (leftSide ? "left" : "right") + " (measurement " + measurement + ", " + file.GetSourceDirection(measurement)
                        + ") near-ear energy " + nearEnergy + " vs " + farEnergy + ", onset " + nearOnset + " vs " + farOnset);
                }
            }
        }

        //Assert
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Lookup_finds_every_measurement_and_gives_valid_weights_for_every_corpus_file()
    {
        //Arrange
        string folder = Folder();
        List<string> problems = new List<string>();
        int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        Random random = new Random(4);

        //Act
        foreach (string path in HrirFiles(folder))
        {
            string name = Path.GetFileName(path);
            SofaFile file = SofaFile.Open(path);
            SofaDirectionLookup lookup = file.CreateDirectionLookup();
            int misses = 0;
            int badWeights = 0;
            for (int m = 0; m < file.MeasurementCount; m++)
            {
                Vector3 direction = file.GetSourceWorldDirection(m);
                double distance = file.GetSourceDistance(m);
                int found = lookup.FindNearest(direction, distance);
                if (Vector3.Dot(file.GetSourceWorldDirection(found), direction) < 0.99999f || Math.Abs(file.GetSourceDistance(found) - distance) > 0.05 * distance)
                {
                    misses++;
                }
                badWeights += CheckWeights(lookup.Interpolate(direction, distance, indices, weights), weights);
            }
            for (int q = 0; q < 2000; q++)
            {
                Vector3 direction = Vector3.Normalize(new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f));
                badWeights += CheckWeights(lookup.Interpolate(direction, indices, weights), weights);
            }
            if (misses > 0 || badWeights > 0)
            {
                problems.Add(name + ": " + misses + " measurements not found as their own nearest, " + badWeights + " invalid weight sets");
            }
        }

        //Assert
        problems.Should().BeEmpty();
    }

    private static int CheckWeights(int count, float[] weights)
    {
        if (count < 1 || count > SofaDirectionLookup.MaxInterpolationPoints)
        {
            return 1;
        }
        float sum = 0;
        for (int i = 0; i < count; i++)
        {
            if (!(weights[i] >= 0f))
            {
                return 1;
            }
            sum += weights[i];
        }
        return Math.Abs(sum - 1f) <= 1e-5f ? 0 : 1;
    }

    [Fact]
    public void Open_matches_the_known_facts_of_the_corpus_files_present()
    {
        //Arrange
        string folder = Folder();
        List<string> problems = new List<string>();
        int checkedFiles = 0;

        //Act
        foreach (Facts facts in KnownFiles)
        {
            string path = Path.Combine(folder, facts.Name);
            if (!File.Exists(path))
            {
                continue;
            }
            checkedFiles++;
            SofaFile file = SofaFile.Open(path);
            void Expect(bool condition, string what)
            {
                if (!condition)
                {
                    problems.Add(facts.Name + ": " + what);
                }
            }
            Expect(file.SamplingRate == facts.Rate, "sampling rate " + file.SamplingRate);
            Expect(file.MeasurementCount == facts.M, "M " + file.MeasurementCount);
            Expect(file.ReceiverCount == 2, "R " + file.ReceiverCount);
            Expect(file.SampleCount == facts.N, "N " + file.SampleCount);
            Expect(file.SofaConventions == "SimpleFreeFieldHRIR", "convention " + file.SofaConventions);
            Expect(file.Version == facts.SofaVersion, "SOFA version " + file.Version);
            Expect(file.SofaConventionsVersion == facts.ConventionVersion, "convention version " + file.SofaConventionsVersion);
            Expect(file.DataType == "FIR", "DataType " + file.DataType);
            ReadOnlySpan<float> first = file.GetImpulseResponse(0, 0);
            for (int i = 0; i < facts.FirstSamples.Length; i++)
            {
                Expect(first[i] == (float)facts.FirstSamples[i], "Data.IR[0, 0, " + i + "] = " + first[i]);
            }
            Expect(file.GetImpulseResponse(facts.M - 1, 1)[facts.N - 1] == (float)facts.LastSample, "last sample " + file.GetImpulseResponse(facts.M - 1, 1)[facts.N - 1]);
            Expect(file.GetImpulseResponse(facts.M / 2, 1)[facts.N / 2] == (float)facts.MiddleSample, "middle sample " + file.GetImpulseResponse(facts.M / 2, 1)[facts.N / 2]);
            (double a, double b, double c) = file.SourcePositions.GetRaw(0);
            Expect(a == facts.FirstSource.Azimuth && b == facts.FirstSource.Elevation && c == facts.FirstSource.Radius, "SourcePosition[0] = " + a + ", " + b + ", " + c);
            using FileStream stream = File.OpenRead(path);
            using CodeBrix.Audio.Sofa.Internal.Hdf5.Hdf5File hdf5 = CodeBrix.Audio.Sofa.Internal.Hdf5.Hdf5File.Open(stream, true);
            Expect(hdf5.SuperblockVersion == facts.Superblock, "superblock version " + hdf5.SuperblockVersion);
        }

        //Assert
        Assert.SkipWhen(checkedFiles == 0, "None of the corpus files this test knows is in the folder named by " + Variable + ".");
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Open_rejects_every_file_of_another_convention()
    {
        //Arrange
        string folder = Path.Combine(Folder(), "other-conventions");
        Assert.SkipUnless(Directory.Exists(folder), "The corpus folder has no other-conventions/ sub-folder.");
        string[] files = Directory.GetFiles(folder, "*.sofa");
        List<string> problems = new List<string>();

        //Act
        foreach (string path in files)
        {
            try
            {
                SofaFile.Open(path);
                problems.Add(Path.GetFileName(path) + ": opened");
            }
            catch (SofaFormatException exception) when (exception.Message.Contains("is not supported; only SimpleFreeFieldHRIR", StringComparison.Ordinal))
            {
            }
        }

        //Assert
        files.Should().NotBeEmpty();
        problems.Should().BeEmpty();
    }
}
