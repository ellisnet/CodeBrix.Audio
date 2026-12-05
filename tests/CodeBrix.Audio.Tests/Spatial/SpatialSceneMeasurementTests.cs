using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// What a spatial emitter costs: renders a scene of many emitters offline and prints the CPU time
/// per emitter. Opt-in via CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1; skipped otherwise.
/// </summary>
/// <remarks>
/// NOTHING HERE ASSERTS ON A CLOCK: the figures are printed for a person to read. Take them in
/// Release on an otherwise idle machine:
/// <code>
/// CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1 dotnet test --project tests/CodeBrix.Audio.Tests -c Release
/// </code>
/// </remarks>
public class SpatialSceneMeasurementTests
{
    private const int Rate = 48000;

    private static readonly bool MeasurementsEnabled =
        Environment.GetEnvironmentVariable("CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS") == "1";

    private const string SkipReason =
        "Set CODEBRIX_AUDIO_RUN_SPATIAL_MEASUREMENTS=1 to measure the CPU cost per spatial emitter. Take the figures in Release, on an idle machine.";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void measures_the_cost_per_emitter(bool doppler, bool occluded)
    {
        Assert.SkipUnless(MeasurementsEnabled, SkipReason);

        //Arrange
        const int emitters = 32;
        const double seconds = 10.0;
        var scene = new SpatialScene(Rate);
        for (int i = 0; i < emitters; i++)
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4801 + i, (ulong)i, 0.05f), loop: true), new SpatialEmitterOptions
            {
                Motion = new OrbitMotion(Vector3.Zero, 2f + i * 0.5f, 20f + i * 3f, startAngleDegrees: i * 11f),
                DopplerEnabled = doppler,
                Occlusion = occluded ? 0.5f : 0f,
                Transmission = new ThreeBandGains(0.5f, 0.2f, 0.05f),
                Directivity = occluded ? PolarDirectivity.Cardioid : null,
                OrientationMode = EmitterOrientationMode.FaceDirectionOfTravel,
            });
        }
        var block = new float[2 * 480];
        for (int i = 0; i < 100; i++)
        {
            scene.Read(block); // warm-up
        }
        int blocks = (int)(seconds * Rate / 480);

        //Act
        var clock = Stopwatch.StartNew();
        double energy = 0.0;
        for (int i = 0; i < blocks; i++)
        {
            scene.Read(block);
            energy += block[0] * block[0];
        }
        clock.Stop();

        //Assert (on the output only - never on the clock)
        double.IsFinite(energy).Should().BeTrue();
        double perEmitterMicroseconds = clock.Elapsed.TotalMilliseconds * 1000.0 / seconds / emitters;
        Console.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "SPATIAL COST (Doppler {0}, occlusion+directivity {1}): {2} emitters, {3:0.0} s of 48 kHz stereo in {4:0} ms " +
            "= {5:0.0} us of CPU per emitter per second of audio ({6:0.000} % of one core per emitter); {7:0}x real time for the scene.",
            doppler ? "on" : "off", occluded ? "on" : "off", emitters, seconds, clock.Elapsed.TotalMilliseconds,
            perEmitterMicroseconds, perEmitterMicroseconds / 1e4, seconds * 1000.0 / clock.Elapsed.TotalMilliseconds));
        Console.Out.Flush();
    }

    [Theory]
    [InlineData("Headphones", 1)]
    [InlineData("Headphones", 32)]
    [InlineData("Speakers 5.1", 32)]
    [InlineData("Speakers 7.1.4", 32)]
    [InlineData("Ambisonic bus order 1", 32)]
    [InlineData("Ambisonic bus order 3", 1)]
    [InlineData("Ambisonic bus order 3", 32)]
    public void measures_the_cost_of_each_output_mode(string mode, int emitters)
    {
        Assert.SkipUnless(MeasurementsEnabled, SkipReason);

        //Arrange
        var options = mode switch
        {
            "Speakers 5.1" => new SpatialSceneOptions { OutputMode = SpatialOutputMode.Speakers, SpeakerLayout = SpeakerLayout.Surround51 },
            "Speakers 7.1.4" => new SpatialSceneOptions { OutputMode = SpatialOutputMode.Speakers, SpeakerLayout = SpeakerLayout.Surround714 },
            "Ambisonic bus order 1" => new SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones, AmbisonicOrder = 1 },
            "Ambisonic bus order 3" => new SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones, AmbisonicOrder = 3 },
            _ => new SpatialSceneOptions(),
        };
        var scene = new SpatialScene(Rate, options);
        for (int i = 0; i < emitters; i++)
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4801 + i, (ulong)i, 0.05f), loop: true), new SpatialEmitterOptions
            {
                Motion = new OrbitMotion(Vector3.Zero, 2f + i * 0.5f, 20f + i * 3f, startAngleDegrees: i * 11f),
            });
        }

        //Act
        double milliseconds = Measure(scene, 10.0);

        //Assert (on the output only - never on the clock)
        Report($"OUTPUT MODE {mode}, {emitters} emitter(s)", 10.0, milliseconds, scene.WaveFormat.Channels);
    }

    [Theory]
    [InlineData("Ambisonic playback order 1")]
    [InlineData("Ambisonic playback order 3")]
    [InlineData("Ambisonic playback order 3 to 7.1.4 speakers")]
    [InlineData("Virtual surround 5.1")]
    [InlineData("Virtual surround 7.1.4")]
    public void measures_the_cost_of_the_field_and_bed_renderers(string what)
    {
        Assert.SkipUnless(MeasurementsEnabled, SkipReason);

        //Arrange
        int channels = what.Contains("order 1") ? 4 : what.Contains("order 3") ? 16 : what.Contains("7.1.4") ? 12 : 6;
        var source = new SpatialSignals.ArraySource(SpatialSignals.Noise(48000 * channels, 3, 0.1f), loop: true, channels: channels);
        ISampleProvider provider = what.StartsWith("Virtual", StringComparison.Ordinal)
            ? new VirtualSurroundSampleProvider(source)
            : new AmbisonicPlayback(source, new AmbisonicPlaybackOptions { Speakers = what.Contains("speakers") ? SpeakerLayout.Surround714 : null });

        //Act
        double milliseconds = Measure(provider, 10.0);

        //Assert
        Report(what.ToUpperInvariant(), 10.0, milliseconds, provider.WaveFormat.Channels);
    }

    private static double Measure(ISampleProvider provider, double seconds)
    {
        int channels = provider.WaveFormat.Channels;
        var block = new float[channels * 480];
        for (int i = 0; i < 100; i++)
        {
            provider.Read(block);
        }
        int blocks = (int)(seconds * Rate / 480);
        double energy = 0.0;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < blocks; i++)
        {
            provider.Read(block);
            energy += block[0] * block[0];
        }
        clock.Stop();
        double.IsFinite(energy).Should().BeTrue();
        return clock.Elapsed.TotalMilliseconds;
    }

    private static void Report(string what, double seconds, double milliseconds, int channels)
    {
        Console.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "{0}: {1:0.0} s of 48 kHz audio ({2} channels) in {3:0} ms = {4:0.00} % of one core; {5:0}x real time.",
            what, seconds, channels, milliseconds, milliseconds / (seconds * 10.0), seconds * 1000.0 / milliseconds));
        Console.Out.Flush();
    }
}
