using System;
using CodeBrix.Audio.Synth.DecentSampler;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth.DecentSampler.Engine;

/// <summary>
/// Soft voices in the Decent Sampler synthesizer: a group far below full scale and the end of a
/// controller fade are still mixed, and a full-level zone keeps its exact level. The sample is a
/// constant, so every level here is arithmetic.
/// </summary>
/// <remarks>
/// A voice's mix gain used to be tested against the envelope's -60 dB threshold, so a voice whose gain
/// was under it was never mixed although it kept running. The mix now skips only what is under
/// <see cref="CodeBrix.Audio.Synth.SoundFontMath.MixGainFloor"/>.
/// </remarks>
public class DecentSamplerSoftVoiceTests
{
    private const string TwoGroupPreset = """
        <DecentSampler>
          <groups>
            <group><sample path="Samples/one.wav" rootNote="60" loNote="60" hiNote="60" /></group>
            <group volume="-70dB"><sample path="Samples/one.wav" rootNote="62" loNote="62" hiNote="62" /></group>
          </groups>
        </DecentSampler>
        """;

    private const string FaderPreset = """
        <DecentSampler>
          <groups>
            <group><sample path="Samples/one.wav" rootNote="60" loNote="0" hiNote="127" /></group>
          </groups>
          <midi>
            <cc number="11">
              <binding type="amp" level="group" position="0" parameter="AMP_VOLUME" translation="linear"
                       translationOutputMin="0" translationOutputMax="0.01" />
            </cc>
          </midi>
        </DecentSampler>
        """;

    [Fact]
    public void a_group_seventy_decibels_down_is_still_mixed()
    {
        //Arrange
        using var fixtures = DecentSamplerEngineFixtures.Create();
        fixtures.WriteConstantWav("Samples/one.wav", value: 1.0f);
        using var instrument = fixtures.LoadPreset(TwoGroupPreset);

        //Act
        var full = LevelOfNote(instrument, 60);
        var faint = LevelOfNote(instrument, 62);

        //Assert - unity master volume: the full zone is the sample's 1.0, and -70 dB is 3.162e-4.
        full.Should().BeApproximately(1.0, 0.002);
        faint.Should().BeApproximately(3.1623e-4, 3.1623e-6);
    }

    [Fact]
    public void the_end_of_a_controller_fade_is_heard_until_the_note_ends()
    {
        //Arrange - CC11 drives the group volume from 0 to 0.01 (-40 dB at the top), and the fade takes
        // it from 127 down to 1. The old gate silenced the voice once the controller fell below 13.
        using var fixtures = DecentSamplerEngineFixtures.Create();
        fixtures.WriteConstantWav("Samples/one.wav", value: 1.0f, frames: 3 * DecentSamplerEngineFixtures.SampleRate);
        using var instrument = fixtures.LoadPreset(FaderPreset);
        var synthesizer = DecentSamplerRenderProbe.Synthesizer(instrument);
        synthesizer.ProcessMidiMessage(0, 0xB0, 11, 127);
        synthesizer.NoteOn(0, 60, 127);
        var (top, _) = DecentSamplerRenderProbe.RenderBlocks(synthesizer, 7);
        var silentSteps = 0;
        var lastLevel = 0.0;

        //Act - one controller step every seven blocks (about 10 ms).
        for (var value = 126; value >= 1; value--)
        {
            synthesizer.ProcessMidiMessage(0, 0xB0, 11, value);
            var (left, _) = DecentSamplerRenderProbe.RenderBlocks(synthesizer, 7);
            lastLevel = Math.Abs(left[^1]);
            if (lastLevel == 0.0)
            {
                silentSteps++;
            }
        }

        //Assert - the translation is linear, so at CC11 1 the level is 1/127 of the level at 127.
        ((double)Math.Abs(top[^1])).Should().BeApproximately(0.01, 0.0002);
        silentSteps.Should().Be(0);
        lastLevel.Should().BeApproximately(0.01 / 127.0, 0.01 / 127.0 * 0.02);
        synthesizer.ActiveVoiceCount.Should().Be(1);
    }

    // Plays one held note and measures the RMS of four blocks after the first four.
    private static double LevelOfNote(DecentSamplerInstrument instrument, int key)
    {
        var synthesizer = DecentSamplerRenderProbe.Synthesizer(instrument);
        synthesizer.NoteOn(0, key, 127);
        DecentSamplerRenderProbe.RenderBlocks(synthesizer, 4);
        var (left, _) = DecentSamplerRenderProbe.RenderBlocks(synthesizer, 4);
        return DecentSamplerRenderProbe.Rms(left);
    }
}
