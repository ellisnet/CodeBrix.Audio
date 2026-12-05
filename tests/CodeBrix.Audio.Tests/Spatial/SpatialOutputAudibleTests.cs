using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// The speaker, Ambisonic, virtual-surround and perspective-correction features that MAKE A SOUND -
/// listen on HEADPHONES. Opt-in via CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS=1; skipped otherwise.
/// </summary>
/// <remarks>
/// Each plays the Close Encounters motif. What to listen for: a 5.1 bed folded down to headphones whose
/// sound walks round the virtual speakers; an Ambisonic field that stays put while the "head" turns (so it
/// swings from one ear round to the other); the Ambisonic-bus scene orbiting like the direct one; and the
/// perspective correction pulling a sound at the picture's edge in towards the front.
/// </remarks>
[Collection("SharedAudioOutput")]
public sealed class SpatialOutputAudibleTests : IDisposable
{
    private const string PlaybackEnvVar = "CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS";

    private static bool PlaybackTestsEnabled =>
        Environment.GetEnvironmentVariable(PlaybackEnvVar) == "1";

    /// <summary>Resets the process-wide shared output before each test for isolation.</summary>
    public SpatialOutputAudibleTests() => SharedAudioOutput.Shutdown();

    /// <summary>Resets the process-wide shared output after each test for isolation.</summary>
    public void Dispose() => SharedAudioOutput.Shutdown();

    [Fact]
    public void a_5_1_bed_walks_round_the_virtual_speakers()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: the motif in L, C, R, Rs, Ls in turn (one repetition each)
        int rate = 48000;
        var motif = TestAudio.BuildCloseEncountersSamples(rate, 1);
        int[] order = [0, 2, 1, 5, 4];
        var bed = new float[motif.Length * order.Length * 6];
        for (int step = 0; step < order.Length; step++)
        {
            for (int f = 0; f < motif.Length; f++)
            {
                bed[((step * motif.Length) + f) * 6 + order[step]] = motif[f];
            }
        }
        var provider = new VirtualSurroundSampleProvider(new SpatialSignals.ArraySource(bed, rate: rate, channels: 6));

        //Act
        PlayFor(provider, motif.Length * order.Length / (double)rate);

        //Assert
        provider.Layout.Should().BeSameAs(SpeakerLayout.Surround51);
    }

    [Fact]
    public void an_ambisonic_field_stays_put_while_the_head_turns()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: the motif encoded straight ahead; the head turns once round in four repetitions
        int rate = 48000;
        var encoder = new AmbisonicEncoder(new SpatialSignals.ArraySource(TestAudio.BuildCloseEncountersSamples(rate, 1), loop: true, rate: rate), 3);
        var playback = new AmbisonicPlayback(encoder);
        double seconds = 4 * TestAudio.CloseEncountersDuration.TotalSeconds;

        //Act
        using (new AudibleTestScope())
        {
            using var player = new WaveOutEvent();
            player.Init(playback);
            player.Play();
            var start = DateTime.UtcNow;
            while ((DateTime.UtcNow - start).TotalSeconds < seconds)
            {
                float turn = (float)((DateTime.UtcNow - start).TotalSeconds / seconds) * 2f * MathF.PI;
                playback.ListenerOrientation = Quaternion.CreateFromYawPitchRoll(turn, 0f, 0f);
                Thread.Sleep(10);
            }
            player.Stop();
        }

        //Assert
        playback.Order.Should().Be(3);
    }

    [Fact]
    public void the_ambisonic_bus_scene_orbits_the_head()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange
        var scene = SpatialScene.CreateForSharedOutput(new SpatialSceneOptions { OutputMode = SpatialOutputMode.AmbisonicHeadphones });
        double seconds = 4 * TestAudio.CloseEncountersDuration.TotalSeconds;
        scene.AddEmitter(Motif(scene), new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(1.5f, (float)seconds) });

        //Act
        PlayFor(scene, seconds);

        //Assert
        scene.FramesRendered.Should().BeGreaterThan((long)(seconds * scene.SampleRate));
    }

    [Fact]
    public void perspective_correction_pulls_the_picture_edge_in_to_the_screen_edge()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: a source at 45 degrees right (the edge of a 90-degree picture); correction off, then on
        var scene = SpatialScene.CreateForSharedOutput();
        scene.AddEmitter(Motif(scene), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, -2f) });
        double seconds = TestAudio.CloseEncountersDuration.TotalSeconds;

        //Act
        using (new AudibleTestScope())
        {
            using var player = scene.Play();
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            scene.Listener.PerspectiveCorrection = new PerspectiveCorrection(90f, 1f, 20f);
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            player.Stop();
        }

        //Assert
        scene.Listener.PerspectiveCorrection.Should().NotBeNull();
    }

    private static void PlayFor(ISampleProvider provider, double seconds)
    {
        using var audible = new AudibleTestScope();
        using var player = new WaveOutEvent();
        player.Init(provider);
        player.Play();
        Thread.Sleep(TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(200));
        player.Stop();
    }

    private static SpatialSignals.ArraySource Motif(SpatialScene scene) =>
        new SpatialSignals.ArraySource(TestAudio.BuildCloseEncountersSamples(scene.SampleRate, 1), loop: true, rate: scene.SampleRate);
}
