using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// The acoustic locations' tests that MAKE A SOUND - listen on HEADPHONES. Opt-in via
/// CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS=1; skipped otherwise.
/// </summary>
/// <remarks>
/// Each plays the Close Encounters motif every audible test in this suite plays: once through a few
/// contrasting locations in turn (a plain location effect), and once from an emitter in a scene that
/// moves from a small room into a cathedral. The motif should sound clean; what changes is the place.
/// </remarks>
[Collection("SharedAudioOutput")]
public sealed class AcousticLocationAudibleTests : IDisposable
{
    private const string PlaybackEnvVar = "CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS";

    private static bool PlaybackTestsEnabled =>
        Environment.GetEnvironmentVariable(PlaybackEnvVar) == "1";

    /// <summary>Resets the process-wide shared output before each test for isolation.</summary>
    public AcousticLocationAudibleTests() => SharedAudioOutput.Shutdown();

    /// <summary>Resets the process-wide shared output after each test for isolation.</summary>
    public void Dispose() => SharedAudioOutput.Shutdown();

    [Fact]
    public void the_motif_plays_in_a_closet_a_tiled_bathroom_a_concert_hall_and_a_canyon()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange
        int rate = SharedAudioOutput.SampleRate > 0 ? SharedAudioOutput.SampleRate : 48000;
        double motif = TestAudio.CloseEncountersDuration.TotalSeconds;
        var source = new SpatialSignals.ArraySource(TestAudio.BuildCloseEncountersSamples(rate, 1), loop: true, rate: rate);
        var effect = new AcousticLocationSampleProvider(source, AcousticLocations.Closet, crossfadeSeconds: 0.3);
        AcousticLocation[] places = [AcousticLocations.Closet, AcousticLocations.TiledBathroom, AcousticLocations.ConcertHall, AcousticLocations.Canyon];

        //Act
        using (new AudibleTestScope())
        using (var player = new WaveOutEvent())
        {
            player.Init(effect);
            player.Play();
            foreach (var place in places)
            {
                effect.Location = place;
                Thread.Sleep(TimeSpan.FromSeconds(motif + 1.0));
            }

            player.Stop();
        }

        //Assert
        effect.Location.Should().BeSameAs(AcousticLocations.Canyon);
    }

    [Fact]
    public void the_motif_walks_from_a_small_room_into_a_cathedral()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange: the motif 3 m ahead; the scene moves from a small room to a cathedral half-way.
        var scene = SpatialScene.CreateForSharedOutput(new SpatialSceneOptions { Location = AcousticLocations.SmallRoom, LocationCrossfadeSeconds = 1.5 });
        double seconds = 4 * TestAudio.CloseEncountersDuration.TotalSeconds;
        scene.AddEmitter(new SpatialSignals.ArraySource(TestAudio.BuildCloseEncountersSamples(scene.SampleRate, 1), loop: true, rate: scene.SampleRate),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(3f, (float)seconds) });

        //Act
        using (new AudibleTestScope())
        using (var player = scene.Play())
        {
            Thread.Sleep(TimeSpan.FromSeconds(seconds / 2));
            scene.Location = AcousticLocations.Cathedral;
            Thread.Sleep(TimeSpan.FromSeconds(seconds / 2 + 3.0));
            player.Stop();
        }

        //Assert
        scene.FramesRendered.Should().BeGreaterThan((long)(seconds * scene.SampleRate));
    }
}
