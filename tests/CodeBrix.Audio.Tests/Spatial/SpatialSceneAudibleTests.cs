using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// The spatial scene's tests that MAKE A SOUND - listen on HEADPHONES. Opt-in via
/// CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS=1; skipped otherwise.
/// </summary>
/// <remarks>
/// Each plays the Close Encounters motif every audible test in this suite plays, looped, from an
/// emitter that moves: around the head, towards and away, past at speed with and without Doppler,
/// and fixed in the room while the listener's head turns. Every motif repetition should sound
/// clean; what changes is where it is.
/// </remarks>
[Collection("SharedAudioOutput")]
public sealed class SpatialSceneAudibleTests : IDisposable
{
    private const string PlaybackEnvVar = "CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS";

    private static bool PlaybackTestsEnabled =>
        Environment.GetEnvironmentVariable(PlaybackEnvVar) == "1";

    /// <summary>Resets the process-wide shared output before each test for isolation.</summary>
    public SpatialSceneAudibleTests() => SharedAudioOutput.Shutdown();

    /// <summary>Resets the process-wide shared output after each test for isolation.</summary>
    public void Dispose() => SharedAudioOutput.Shutdown();

    [Fact]
    public void the_motif_circles_the_head_once()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: ahead, right, behind, left, ahead again over four repetitions of the motif
        var scene = SpatialScene.CreateForSharedOutput();
        double seconds = 4 * TestAudio.CloseEncountersDuration.TotalSeconds;
        var emitter = scene.AddEmitter(Motif(scene), new SpatialEmitterOptions
        {
            Motion = OrbitMotion.AroundListener(radius: 1.5f, secondsPerTurn: (float)seconds),
        });

        //Act
        PlayFor(scene, seconds);

        //Assert
        emitter.IsRemoved.Should().BeFalse();
        scene.FramesRendered.Should().BeGreaterThan((long)(seconds * scene.SampleRate));
    }

    [Fact]
    public void the_motif_approaches_and_recedes()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: from 25 m ahead (and a little right) in to 1 m, then back out
        var scene = SpatialScene.CreateForSharedOutput();
        double seconds = 6 * TestAudio.CloseEncountersDuration.TotalSeconds;
        float speed = (float)(2 * 24.0 / seconds);
        scene.AddEmitter(Motif(scene), new SpatialEmitterOptions
        {
            Motion = new LinearMotion(new Vector3(2f, 0f, -25f), new Vector3(-2f, 0f, 24f), speed, length: 24.08f, end: LinearMotionEnd.Bounce),
        });

        //Act
        PlayFor(scene, seconds);

        //Assert
        scene.FramesRendered.Should().BeGreaterThan((long)(seconds * scene.SampleRate));
    }

    [Fact]
    public void the_motif_flies_past_with_Doppler_then_without()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: left to right, 4 m in front, at 30 m/s - twice, Doppler on then off
        double pass = 3 * TestAudio.CloseEncountersDuration.TotalSeconds;
        float speed = 30f;
        float half = (float)(speed * pass / 2.0);
        var scene = SpatialScene.CreateForSharedOutput();
        var emitter = scene.AddEmitter(Motif(scene), new SpatialEmitterOptions
        {
            Motion = new LinearMotion(new Vector3(-half, 0f, -4f), Vector3.UnitX, speed, length: 2f * half, end: LinearMotionEnd.Loop),
            DopplerEnabled = true,
            DistanceModel = new InverseDistanceModel(1f, 0.6f),
        });

        //Act
        using (new AudibleTestScope())
        using (var player = scene.Play())
        {
            Thread.Sleep(TimeSpan.FromSeconds(pass));
            emitter.DopplerEnabled = false;
            Thread.Sleep(TimeSpan.FromSeconds(pass));
            player.Stop();
        }

        //Assert
        scene.FramesRendered.Should().BeGreaterThan((long)(1.9 * pass * scene.SampleRate));
    }

    [Fact]
    public void the_head_turns_while_the_motif_stays_put()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: the motif 2 m ahead; the head makes one full turn to the left
        var scene = SpatialScene.CreateForSharedOutput();
        double seconds = 4 * TestAudio.CloseEncountersDuration.TotalSeconds;
        scene.AddEmitter(Motif(scene), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -2f) });

        //Act
        using (new AudibleTestScope())
        using (var player = scene.Play())
        {
            var start = DateTime.UtcNow;
            double elapsed;
            while ((elapsed = (DateTime.UtcNow - start).TotalSeconds) < seconds)
            {
                scene.Listener.SetYawPitch((float)(360.0 * elapsed / seconds));
                Thread.Sleep(10);
            }
            player.Stop();
        }

        //Assert
        scene.FramesRendered.Should().BeGreaterThan((long)(seconds * 0.9 * scene.SampleRate));
    }

    private static void PlayFor(SpatialScene scene, double seconds)
    {
        using var audible = new AudibleTestScope();
        using var player = scene.Play();
        Thread.Sleep(TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(200));
        player.Stop();
    }

    private static SpatialSignals.ArraySource Motif(SpatialScene scene) =>
        new SpatialSignals.ArraySource(TestAudio.BuildCloseEncountersSamples(scene.SampleRate, 1), loop: true, rate: scene.SampleRate);
}
