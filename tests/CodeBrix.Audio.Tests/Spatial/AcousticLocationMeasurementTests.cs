using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// What an acoustic location costs: renders offline and prints the CPU time per active location (one
/// shared reverb in a scene, and the plain effect). Opt-in via CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1;
/// skipped otherwise.
/// </summary>
/// <remarks>
/// NOTHING HERE ASSERTS ON A CLOCK: the figures are printed for a person to read. Take them in Release
/// on an otherwise idle machine:
/// <code>
/// CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1 dotnet test --project tests/CodeBrix.Audio.Tests -c Release
/// </code>
/// </remarks>
public class AcousticLocationMeasurementTests
{
    private const int Rate = 48000;

    private static readonly bool MeasurementsEnabled =
        Environment.GetEnvironmentVariable("CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS") == "1";

    private const string SkipReason =
        "Set CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1 to measure the CPU cost per acoustic location. Take the figures in Release, on an idle machine.";

    [Theory]
    [InlineData("Small room")]
    [InlineData("Concert hall")]
    [InlineData("Cathedral")]
    [InlineData("Canyon")]
    [InlineData("convolution")]
    [InlineData("hybrid")]
    public void measures_the_cost_of_one_location(string name)
    {
        Assert.SkipUnless(MeasurementsEnabled, SkipReason);

        //Arrange - the cost of a location is what a scene with it costs over the same scene without it.
        var location = Resolve(name);
        const double seconds = 10.0;
        double sceneDry = RenderScene(null, seconds, out _);
        double sceneWith = RenderScene(location, seconds, out var energy);
        double effect = RenderEffect(location, seconds);

        //Assert (on the output only - never on the clock)
        double.IsFinite(energy).Should().BeTrue();
        double perLocation = Math.Max(0.0, sceneWith - sceneDry) * 1000.0 / seconds;
        Console.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "LOCATION COST {0}: in a scene (4 emitters) {1:0.0} us of CPU per second of audio for the location ({2:0.00} % of one core); " +
            "as a plain stereo effect {3:0.0} us per second ({4:0.00} % of one core).",
            name, perLocation, perLocation / 1e4, effect * 1000.0 / seconds, effect * 1000.0 / seconds / 1e4));
        Console.Out.Flush();
    }

    private static AcousticLocation Resolve(string name)
    {
        var ir = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(2.2f, 1.8f, 1.0f), Rate);
        return name switch
        {
            "convolution" => AcousticLocation.FromImpulseResponse("Measured convolution", ir),
            "hybrid" => AcousticLocation.FromImpulseResponse("Measured hybrid", ir, 0.08f),
            _ => AcousticLocationRegistry.Get(name),
        };
    }

    private static double RenderScene(AcousticLocation location, double seconds, out double energy)
    {
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = location });
        for (int i = 0; i < 4; i++)
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4801 + i, (ulong)i, 0.05f), loop: true),
                new SpatialEmitterOptions { Position = new Vector3(i - 2f, 0f, -3f) });
        }

        var block = new float[2 * 480];
        for (int i = 0; i < 100; i++)
        {
            scene.Read(block);
        }

        int blocks = (int)(seconds * Rate / 480);
        energy = 0.0;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < blocks; i++)
        {
            scene.Read(block);
            energy += block[0] * block[0];
        }

        clock.Stop();
        return clock.Elapsed.TotalMilliseconds;
    }

    private static double RenderEffect(AcousticLocation location, double seconds)
    {
        var effect = new AcousticLocationSampleProvider(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 3, 0.1f), loop: true), location);
        var block = new float[2 * 480];
        for (int i = 0; i < 100; i++)
        {
            effect.Read(block);
        }

        int blocks = (int)(seconds * Rate / 480);
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < blocks; i++)
        {
            effect.Read(block);
        }

        clock.Stop();
        return clock.Elapsed.TotalMilliseconds;
    }
}
