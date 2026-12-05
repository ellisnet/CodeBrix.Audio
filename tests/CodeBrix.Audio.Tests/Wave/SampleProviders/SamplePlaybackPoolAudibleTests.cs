using System;
using System.Threading;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

/// <summary>
/// The variable-rate player's one test that MAKES A SOUND. Opt-in via
/// CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS=1; skipped otherwise.
/// </summary>
/// <remarks>
/// It plays the Close Encounters motif every audible test in this suite plays, but from ONE
/// recording of ONE note: each of the five tones is that note played at a different rate. The
/// recording is made at 44.1 kHz and the pool runs at 48 kHz, so the rate compensation is heard as
/// well - every tone at the right pitch means both are right. Each tone is two plays of the same
/// buffer started together, in unison (louder, still one clean statement), and the tones are
/// spaced by start delays counted in output samples rather than by sleeping, so the rhythm is the
/// player's own.
/// </remarks>
[Collection("SharedAudioOutput")]
public sealed class SamplePlaybackPoolAudibleTests : IDisposable
{
    private const string PlaybackEnvVar = "CODEBRIX_AUDIO_RUN_PLAYBACK_TESTS";

    private const double RecordedTone = 523.25; // C5, the motif's last tone, so that one plays at rate 1

    private static bool PlaybackTestsEnabled =>
        Environment.GetEnvironmentVariable(PlaybackEnvVar) == "1";

    /// <summary>Resets the process-wide shared output before each test for isolation.</summary>
    public SamplePlaybackPoolAudibleTests() => SharedAudioOutput.Shutdown();

    /// <summary>Resets the process-wide shared output after each test for isolation.</summary>
    public void Dispose() => SharedAudioOutput.Shutdown();

    [Fact]
    public void plays_the_close_encounters_motif_from_one_note_at_five_rates()
    {
        Assert.SkipUnless(PlaybackTestsEnabled,
            $"Set {PlaybackEnvVar}=1 to run the tests that open a real audio device and make sound.");

        //Arrange
        var note = SampleBuffer.FromSamples(BuildNote(44100), 44100);
        var pool = new SamplePlaybackPool(48000, 2);
        var options = new SamplePlaybackOptions { Gain = 0.45f };
        double start = 0.0;
        foreach (var tone in TestAudio.CloseEncountersTones)
        {
            options.Rate = tone / RecordedTone;
            options.DelaySeconds = start;
            pool.Play(note, options);
            pool.Play(note, options);
            start += TestAudio.CloseEncountersNoteSeconds / options.Rate + TestAudio.CloseEncountersGapSeconds;
        }

        using var audible = new AudibleTestScope();
        using var output = new WaveOutEvent();
        output.Init(pool);

        //Act
        output.Play();
        Thread.Sleep(TimeSpan.FromSeconds(start) + TimeSpan.FromMilliseconds(400));
        output.Stop();

        //Assert
        pool.ActiveCount.Should().Be(0); // every play ran to its end and was recycled
        pool.DroppedPlayCount.Should().Be(0);
        pool.FramesRendered.Should().BeGreaterThan((long)(start * 48000));
    }

    // One tone of the motif's length, with the same short fades its renderings use.
    private static float[] BuildNote(int sampleRate)
    {
        int frames = (int)(sampleRate * TestAudio.CloseEncountersNoteSeconds);
        int fadeFrames = Math.Max(1, sampleRate / 100);
        var samples = new float[frames];
        for (int n = 0; n < frames; n++)
        {
            double envelope = Math.Min(1.0, Math.Min(n, frames - 1 - n) / (double)fadeFrames);
            samples[n] = (float)(0.4 * envelope * Math.Sin(2.0 * Math.PI * RecordedTone * n / sampleRate));
        }
        return samples;
    }
}
