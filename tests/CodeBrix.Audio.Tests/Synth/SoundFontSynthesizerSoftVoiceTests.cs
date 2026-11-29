using System;
using CodeBrix.Audio.Synth;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Synth;

/// <summary>
/// Soft voices in the SoundFont synthesizer: a note whose own gain is under -60 dB is still mixed, a
/// moderate note still reaches the reverb, the end of a written CC11 fade is still heard, and loud
/// material renders exactly as it always did.
/// </summary>
/// <remarks>
/// A voice's mix gain used to be tested against the envelope's -60 dB threshold, so a soft note in
/// softly written music, and the last seconds of every closing fade, were never mixed although their
/// voices kept running. The mix now skips only what is under <see cref="SoundFontMath.MixGainFloor"/>.
/// Reverb and chorus are off where a level is compared, so the expected values are plain arithmetic.
/// </remarks>
public class SoundFontSynthesizerSoftVoiceTests
{
    private const int Rate = 44100;

    [Fact]
    public void a_note_with_low_channel_volume_and_expression_is_still_mixed()
    {
        //Arrange - CC7 and CC11 at 20 put the voice about 64 dB under the same note at full controllers,
        // and its mix gain (about 2e-4) under the old -60 dB gate.
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);

        //Act
        var loud = SustainRms(soundFont, velocity: 100, volume: 127, expression: 127);
        var soft = SustainRms(soundFont, velocity: 100, volume: 20, expression: 20);

        //Assert - the channel gain is (volume x expression) squared, so the ratio is (20 / 127) ^ 4.
        var ratio = Math.Pow(20.0 / 127.0, 4);
        loud.Should().BeGreaterThan(0.05);
        soft.Should().BeApproximately(loud * ratio, loud * ratio * 0.02);
    }

    [Fact]
    public void a_note_of_velocity_three_is_still_heard()
    {
        //Arrange - the velocity alone puts this note's gain at (3 / 127) squared, about -65 dB.
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);

        //Act
        var full = SustainRms(soundFont, velocity: 127, volume: 127, expression: 127);
        var faint = SustainRms(soundFont, velocity: 3, volume: 127, expression: 127);

        //Assert
        var ratio = Math.Pow(3.0 / 127.0, 2);
        faint.Should().BeApproximately(full * ratio, full * ratio * 0.02);
    }

    [Fact]
    public void the_end_of_a_cc11_fade_is_heard_until_the_note_ends()
    {
        //Arrange - a held note fading from CC11 127 to 10 over about 1.2 s. Under the old gate the voice
        // fell silent once CC11 dropped below 28, the last fifth of a second before the written end.
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);
        var synthesizer = new SoundFontSynthesizer(soundFont, Settings());
        synthesizer.ProcessMidiMessage(0, 0xB0, 7, 64);
        synthesizer.NoteOn(0, 60, 64);
        var block = new float[synthesizer.BlockSize];
        var right = new float[synthesizer.BlockSize];
        var blocksPerStep = Rate / 100 / synthesizer.BlockSize + 1;
        var silentBlocks = 0;
        var lastPeak = 0f;

        //Act - one controller step about every 10 ms, the way a written fade arrives.
        for (var value = 127; value >= 10; value--)
        {
            synthesizer.ProcessMidiMessage(0, 0xB0, 11, value);
            for (var i = 0; i < blocksPerStep; i++)
            {
                synthesizer.Render(block, right);
                lastPeak = Peak(block);
                if (lastPeak == 0f)
                {
                    silentBlocks++;
                }
            }
        }

        //Assert - CC7 64, CC11 10 and velocity 64: the last gain is about 2e-4, still mixed.
        silentBlocks.Should().Be(0);
        lastPeak.Should().BeGreaterThan(1e-5f);
        synthesizer.ActiveVoiceCount.Should().Be(1);
    }

    [Fact]
    public void a_moderate_note_still_reaches_the_reverb()
    {
        //Arrange - default settings, so reverb is on with the default send of 40. The reverb send gain is
        // the reverb's own 0.015 input gain x the send x the voice's left-plus-right gain, about 6.5e-4
        // for this mezzo-piano note: the old gate kept every such voice out of the reverb entirely.
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);
        var synthesizer = new SoundFontSynthesizer(soundFont, Rate);
        synthesizer.ProcessMidiMessage(0, 0xB0, 7, 100);
        synthesizer.ProcessMidiMessage(0, 0xB0, 11, 100);
        synthesizer.NoteOn(0, 60, 64);
        synthesizer.Render(new float[Rate / 2], new float[Rate / 2]);
        synthesizer.NoteOff(0, 60);
        synthesizer.Render(new float[Rate / 5], new float[Rate / 5]);
        var left = new float[Rate * 3 / 10];
        var right = new float[Rate * 3 / 10];

        //Act - 0.2 to 0.5 s after the release, when the voice itself is long gone.
        synthesizer.Render(left, right);

        //Assert - the reverb tail is all that is left, and it is there (about 2.7e-3 at its peak).
        synthesizer.ActiveVoiceCount.Should().Be(0);
        MathF.Max(Peak(left), Peak(right)).Should().BeGreaterThan(1e-3f);
    }

    [Fact]
    public void a_loud_chord_renders_what_it_always_did()
    {
        //Arrange - default settings (reverb and chorus on) and a mezzo-forte chord; every gain in it is
        // far above both thresholds, so the fix must leave it untouched. The values were taken from the
        // published package before the fix (CodeBrix.Audio.Core 1.0.312.48).
        var soundFont = SynthTestAssets.LoadSoundFont(SynthTestAssets.TestSoundFontName);
        var synthesizer = new SoundFontSynthesizer(soundFont, Rate);
        synthesizer.NoteOn(0, 60, 100);
        synthesizer.NoteOn(0, 64, 100);
        synthesizer.NoteOn(0, 67, 100);
        var left = new float[Rate / 2];
        var right = new float[Rate / 2];

        //Act
        synthesizer.Render(left, right);

        //Assert
        PinnedRender.ShouldStillRender(left, 1050,
        [
            0, 0.06854515, -0.10058533, -0.080310784, 0.07610907, 0.066469796, 0.066370405,
            -0.028645277, -0.17538911, -0.0027915388, 0.14015031, -0.015385324, -0.011271518,
            0.063395835, -0.04928973, -0.05154156, -0.02325954, -0.042919137, 0.12572692,
            0.13836806, -0.13300888,
        ]);
        PinnedRender.ShouldStillRender(right, 1050,
        [
            0, 0.06855173, -0.100897506, -0.07906576, 0.05715965, 0.042666666, 0.085485496,
            0.0012146542, -0.16831538, 0.0014513992, 0.1250199, -0.028836427, -0.003323844,
            0.06357909, -0.028344212, -0.02117371, -0.035772465, -0.0810499, 0.117436916,
            0.14227398, -0.11293048,
        ]);
        PinnedRender.Sum(left).Should().BeApproximately(-0.3103261408978142, PinnedRender.SumTolerance);
        PinnedRender.Sum(right).Should().BeApproximately(-0.5484335655928589, PinnedRender.SumTolerance);
    }

    private static SoundFontSynthesizerSettings Settings() =>
        new(Rate) { EnableReverbAndChorus = false };

    // Plays one held note and measures the RMS of its second quarter-second, well past the attack.
    private static double SustainRms(SoundFont soundFont, int velocity, int volume, int expression)
    {
        var synthesizer = new SoundFontSynthesizer(soundFont, Settings());
        synthesizer.ProcessMidiMessage(0, 0xB0, 7, volume);
        synthesizer.ProcessMidiMessage(0, 0xB0, 11, expression);
        synthesizer.NoteOn(0, 60, velocity);
        var left = new float[Rate / 2];
        var right = new float[Rate / 2];
        synthesizer.Render(left, right);

        var sum = 0.0;
        for (var i = Rate / 4; i < left.Length; i++)
        {
            sum += (double)left[i] * left[i];
        }

        return Math.Sqrt(sum / (left.Length - Rate / 4));
    }

    private static float Peak(float[] samples)
    {
        var peak = 0f;
        foreach (var sample in samples)
        {
            peak = MathF.Max(peak, MathF.Abs(sample));
        }

        return peak;
    }
}
