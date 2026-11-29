using System;
using CodeBrix.Audio.Synth.Sfz;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth.Sfz;

/// <summary>
/// Soft voices in the SFZ synthesizer: a region far below full scale, a very soft velocity and the end
/// of a controller fade are all still mixed, and a loud region keeps its exact level. The sample is a
/// constant, so every level here is arithmetic.
/// </summary>
/// <remarks>
/// A voice's mix gain used to be tested against the envelope's -60 dB threshold, and a voice whose
/// velocity gain alone was under it was ended before it started. Both now use
/// <see cref="CodeBrix.Audio.Synth.SoundFontMath.MixGainFloor"/>.
/// </remarks>
public class SfzSoftVoiceTests
{
    private const int Rate = 44100;

    [Fact]
    public void a_region_seventy_decibels_down_is_still_mixed()
    {
        //Arrange
        using var fixture = SfzTestInstruments.Create();
        fixture.WriteConstantWav("dc.wav", 1f, Rate, Rate);
        var instrument = fixture.Load("""
            <region> sample=dc.wav key=60 loop_mode=loop_continuous
            <region> sample=dc.wav key=62 volume=-70 loop_mode=loop_continuous
            """);

        //Act
        var reference = LevelOfNote(instrument, key: 60, velocity: 127);
        var faint = LevelOfNote(instrument, key: 62, velocity: 127);

        //Assert - minus seventy decibels is 3.162e-4 of the reference.
        reference.Should().BeGreaterThan(0.2f);
        faint.Should().BeApproximately(reference * 3.1623e-4f, reference * 3.1623e-4f * 0.01f);
    }

    [Fact]
    public void a_note_of_velocity_three_is_still_heard()
    {
        //Arrange - the default velocity response is (velocity / 127) squared: about -65 dB at three.
        using var fixture = SfzTestInstruments.Create();
        fixture.WriteConstantWav("dc.wav", 1f, Rate, Rate);
        var instrument = fixture.Load("<region> sample=dc.wav loop_mode=loop_continuous");

        //Act
        var full = LevelOfNote(instrument, key: 60, velocity: 127);
        var faint = LevelOfNote(instrument, key: 60, velocity: 3);

        //Assert
        var expected = full * (3f / 127f) * (3f / 127f);
        faint.Should().BeApproximately(expected, expected * 0.01f);
    }

    [Fact]
    public void the_end_of_a_controller_fade_is_heard_until_the_note_ends()
    {
        //Arrange - a fader on CC11 over a region at -30 dB, taken from 127 down to 1. The old gate
        // silenced the voice once the controller fell below 12.
        using var fixture = SfzTestInstruments.Create();
        fixture.WriteConstantWav("dc.wav", 1f, Rate, Rate);
        var instrument = fixture.Load(
            "<region> sample=dc.wav volume=-30 amplitude_oncc11=100 loop_mode=loop_continuous");
        var synthesizer = new SfzSynthesizer(instrument, Rate);
        synthesizer.ProcessMidiMessage(0, 0xB0, 11, 127);
        synthesizer.NoteOn(0, 60, 127);
        var fullLevel = Render(synthesizer, 448);
        var silentSteps = 0;
        var lastLevel = 0f;

        //Act - one controller step every 448 frames (about 10 ms).
        for (var value = 126; value >= 1; value--)
        {
            synthesizer.ProcessMidiMessage(0, 0xB0, 11, value);
            lastLevel = Render(synthesizer, 448);
            if (lastLevel == 0f)
            {
                silentSteps++;
            }
        }

        //Assert - the fader is linear, so at CC11 1 the level is 1/127 of the level at 127.
        silentSteps.Should().Be(0);
        var expected = fullLevel / 127f;
        lastLevel.Should().BeApproximately(expected, expected * 0.02f);
        synthesizer.ActiveVoiceCount.Should().Be(1);
    }

    // Plays one held note and returns the level of its last block: the sample is a constant, so the
    // level IS the voice's gain once the attack is done.
    private static float LevelOfNote(SfzInstrument instrument, int key, int velocity)
    {
        var synthesizer = new SfzSynthesizer(instrument, Rate);
        synthesizer.NoteOn(0, key, velocity);
        return Render(synthesizer, 448);
    }

    // Renders a span of whole blocks and returns the left channel's final sample.
    private static float Render(SfzSynthesizer synthesizer, int frames)
    {
        var left = new float[frames];
        var right = new float[frames];
        synthesizer.Render(left, right);
        return MathF.Abs(left[frames - 1]);
    }
}
