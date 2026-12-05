using System;
using System.Linq;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

public class SamplePlaybackTests
{
    [Theory]
    [InlineData(SampleInterpolation.CatmullRom, 1)]
    [InlineData(SampleInterpolation.CatmullRom, 2)]
    [InlineData(SampleInterpolation.WindowedSinc, 1)]
    [InlineData(SampleInterpolation.WindowedSinc, 2)]
    public void Read_at_rate_one_copies_the_recording_exactly(SampleInterpolation interpolation, int channels)
    {
        //Arrange
        var source = SamplePlaybackSignals.Noise(44100 * channels, 11);
        var buffer = SampleBuffer.FromSamples(source, 44100, channels);
        var play = new SamplePlayback(buffer, 44100, new SamplePlaybackOptions { Interpolation = interpolation });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 1000);

        //Assert
        output.Should().Equal(source);
        play.IsFinished.Should().BeTrue();
        play.WaveFormat.Channels.Should().Be(channels);
        play.WaveFormat.SampleRate.Should().Be(44100);
    }

    [Fact]
    public void Read_at_rate_two_reads_every_other_sample()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(1000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = 2.0 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 64);

        //Assert
        output.Should().HaveCount(500);
        output.Should().Equal(Enumerable.Range(0, 500).Select(n => (float)(2 * n)).ToArray());
    }

    [Fact]
    public void Read_at_rate_one_half_lands_between_samples()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(1000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = 0.5 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 64);

        //Assert
        // Twice as long, and on a straight line Catmull-Rom is exact: sample n sits at n / 2. The
        // first and last two samples see the silence beyond the ends and are left out.
        output.Should().HaveCount(2000);
        for (int n = 2; n < 1996; n++)
        {
            output[n].Should().BeApproximately(n / 2f, 1e-3f);
        }
    }

    [Theory]
    [InlineData(24000, 48000)]
    [InlineData(22050, 44100)]
    public void Read_folds_a_lower_recording_rate_into_the_play_rate(int recordingRate, int outputRate)
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(1000), recordingRate);
        var play = new SamplePlayback(buffer, outputRate);

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 333);

        //Assert
        output.Should().HaveCount(2000);
        output[700].Should().BeApproximately(350f, 1e-3f);
        output[701].Should().BeApproximately(350.5f, 1e-3f);
    }

    [Fact]
    public void Read_folds_a_higher_recording_rate_into_the_play_rate_exactly_at_a_whole_ratio()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(1000), 96000);
        var play = new SamplePlayback(buffer, 48000);

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 100);

        //Assert
        output.Should().Equal(Enumerable.Range(0, 500).Select(n => (float)(2 * n)).ToArray());
    }

    [Fact]
    public void Read_plays_a_recording_at_another_rate_at_its_recorded_pitch()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(1000.0, 44100, 44100), 44100);
        var play = new SamplePlayback(buffer, 48000);

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 512);
        var spectrum = SamplePlaybackSignals.Spectrum(output, 4000, 32768, 48000);

        //Assert
        output.Length.Should().BeInRange(47999, 48001);
        spectrum.PeakFrequency.Should().BeApproximately(1000.0, 48000.0 / 32768);
    }

    [Fact]
    public void Read_applies_gain_exactly_at_rate_one()
    {
        //Arrange
        var source = SamplePlaybackSignals.Noise(4000, 5);
        var buffer = SampleBuffer.FromSamples(source, 44100);
        var play = new SamplePlayback(buffer, 44100, new SamplePlaybackOptions { Gain = 0.5f });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 256);

        //Assert
        output.Should().Equal(source.Select(value => value * 0.5f).ToArray());
    }

    [Fact]
    public void Read_starts_at_the_start_offset()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(48000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { StartOffsetSeconds = 0.5 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 1024);

        //Assert
        output.Should().HaveCount(24000);
        output[0].Should().Be(24000f);
        output[^1].Should().Be(47999f);
    }

    [Fact]
    public void Read_waits_out_the_delay_in_silence_then_plays()
    {
        //Arrange
        var source = SamplePlaybackSignals.Noise(1000, 9);
        var buffer = SampleBuffer.FromSamples(source, 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { DelaySeconds = 0.01 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 100);

        //Assert
        output.Should().HaveCount(480 + 1000);
        output.Take(480).Should().OnlyContain(value => value == 0f);
        output.Skip(480).ToArray().Should().Equal(source);
    }

    [Fact]
    public void Read_of_a_chosen_channel_is_mono()
    {
        //Arrange
        var stereo = new float[2000];
        for (int i = 0; i < 1000; i++)
        {
            stereo[2 * i] = i;
            stereo[2 * i + 1] = -i;
        }
        var buffer = SampleBuffer.FromSamples(stereo, 44100, 2);
        var play = new SamplePlayback(buffer, 44100, new SamplePlaybackOptions { Channel = 1 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 128);

        //Assert
        play.WaveFormat.Channels.Should().Be(1);
        output.Should().Equal(Enumerable.Range(0, 1000).Select(i => (float)-i).ToArray());
    }

    [Fact]
    public void Constructor_rejects_a_channel_the_recording_does_not_have()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[100], 44100, 2);

        //Act
        Action act = () => _ = new SamplePlayback(buffer, 44100, new SamplePlaybackOptions { Channel = 2 });

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Constructor_rejects_a_rate_that_is_not_positive(double rate)
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[100], 44100);

        //Act
        Action act = () => _ = new SamplePlayback(buffer, 44100, new SamplePlaybackOptions { Rate = rate });

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(50, 50)]
    [InlineData(60, 40)]
    [InlineData(0, 101)]
    public void Constructor_rejects_inconsistent_loop_points(int loopStart, int? loopEnd)
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[100], 44100);
        var options = new SamplePlaybackOptions { Loop = true, LoopStartFrame = loopStart, LoopEndFrame = loopEnd };

        //Act
        Action act = () => _ = new SamplePlayback(buffer, 44100, options);

        //Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Read_of_a_loop_returns_to_the_loop_start_at_the_loop_end()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(100), 48000);
        var options = new SamplePlaybackOptions { Loop = true, LoopStartFrame = 20, LoopEndFrame = 60 };
        var play = new SamplePlayback(buffer, 48000, options);

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 37, maxSamples: 300);

        //Assert
        var expected = Enumerable.Range(0, 300).Select(n => (float)(n < 60 ? n : 20 + (n - 60) % 40)).ToArray();
        output.Should().Equal(expected);
        play.IsFinished.Should().BeFalse();
    }

    [Theory]
    [InlineData(SampleInterpolation.CatmullRom)]
    [InlineData(SampleInterpolation.WindowedSinc)]
    public void Read_of_a_loop_is_seamless_across_the_loop_point(SampleInterpolation interpolation)
    {
        //Arrange
        // A 100 Hz sine at 48 kHz has a period of exactly 480 samples. Looping nine whole periods
        // must sound exactly like a longer recording of the same sine, transposed alike: any seam
        // would show as a difference at each wrap.
        const int period = 480;
        var longSine = SamplePlaybackSignals.Sine(100.0, 48000, 200 * period);
        var looped = SampleBuffer.FromSamples(longSine.AsSpan(0, 12 * period), 48000);
        var unlooped = SampleBuffer.FromSamples(longSine, 48000);
        double rate = PitchRatio.FromSemitones(3, 37);
        var loopOptions = new SamplePlaybackOptions
        {
            Rate = rate, Interpolation = interpolation, Loop = true, LoopStartFrame = 2 * period, LoopEndFrame = 11 * period,
        };
        var loopPlay = new SamplePlayback(looped, 48000, loopOptions);
        var straightPlay = new SamplePlayback(unlooped, 48000, new SamplePlaybackOptions { Rate = rate, Interpolation = interpolation });

        //Act
        var loopOutput = SamplePlaybackSignals.ReadAll(loopPlay, 500, maxSamples: 40000);
        var straightOutput = SamplePlaybackSignals.ReadAll(straightPlay, 500, maxSamples: 40000);

        //Assert
        for (int n = 1000; n < 40000; n++)
        {
            loopOutput[n].Should().BeApproximately(straightOutput[n], 1e-4f);
        }
    }

    [Theory]
    [InlineData(SampleInterpolation.CatmullRom, 1000.0, -80.0)]
    [InlineData(SampleInterpolation.WindowedSinc, 1000.0, -95.0)]
    [InlineData(SampleInterpolation.WindowedSinc, 6000.0, -95.0)]
    public void Read_of_a_transposed_sine_is_a_clean_sine_at_the_new_pitch(SampleInterpolation interpolation, double frequency, double spuriousLimitDb)
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(frequency, 48000, 96000), 48000);
        double rate = PitchRatio.FromSemitones(2, 30);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = rate, Interpolation = interpolation });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 512);
        var spectrum = SamplePlaybackSignals.Spectrum(output, 2048, 32768, 48000);
        TestContext.Current.TestOutputHelper?.WriteLine($"{interpolation} {frequency} Hz: spurious {spectrum.SpuriousDb:F1} dB");

        //Assert
        spectrum.PeakFrequency.Should().BeApproximately(frequency * rate, 2.0 * 48000 / 32768);
        spectrum.SpuriousDb.Should().BeLessThan(spuriousLimitDb);
    }

    [Fact]
    public void Read_with_windowed_sinc_is_cleaner_than_catmull_rom_for_bright_material()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(9000.0, 48000, 96000), 48000);
        double rate = PitchRatio.FromSemitones(5);
        var cubic = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = rate });
        var sinc = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = rate, Interpolation = SampleInterpolation.WindowedSinc });

        //Act
        var cubicSpectrum = SamplePlaybackSignals.Spectrum(SamplePlaybackSignals.ReadAll(cubic, 512), 2048, 32768, 48000);
        var sincSpectrum = SamplePlaybackSignals.Spectrum(SamplePlaybackSignals.ReadAll(sinc, 512), 2048, 32768, 48000);
        TestContext.Current.TestOutputHelper?.WriteLine($"Catmull-Rom {cubicSpectrum.SpuriousDb:F1} dB, windowed sinc {sincSpectrum.SpuriousDb:F1} dB");

        //Assert
        sincSpectrum.SpuriousDb.Should().BeLessThan(cubicSpectrum.SpuriousDb - 20.0);
    }

    [Fact]
    public void Read_with_windowed_sinc_removes_content_that_would_fold_back()
    {
        //Arrange
        // 18 kHz at 1.5x would be 27 kHz, above the 24 kHz output Nyquist. Catmull-Rom folds it back
        // to 21 kHz; the windowed sinc's cutoff follows the rate down and removes it.
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(18000.0, 48000, 96000), 48000);
        var cubic = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = 1.5 });
        var sinc = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Rate = 1.5, Interpolation = SampleInterpolation.WindowedSinc });
        var reference = SamplePlaybackSignals.Spectrum(SamplePlaybackSignals.Sine(1000.0, 48000, 40000), 2048, 32768, 48000).PeakMagnitude;

        //Act
        double cubicDb = SamplePlaybackSignals.StrongestBinDb(SamplePlaybackSignals.ReadAll(cubic, 512), 2048, 32768, reference);
        double sincDb = SamplePlaybackSignals.StrongestBinDb(SamplePlaybackSignals.ReadAll(sinc, 512), 2048, 32768, reference);
        TestContext.Current.TestOutputHelper?.WriteLine($"folded: Catmull-Rom {cubicDb:F1} dB, windowed sinc {sincDb:F1} dB");

        //Assert
        cubicDb.Should().BeGreaterThan(-30.0);
        sincDb.Should().BeLessThan(-70.0);
    }

    [Fact]
    public void Stop_with_a_fade_ends_without_a_click()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(480.0, 48000, 48000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Loop = true });
        var steady = SamplePlaybackSignals.ReadExactly(play, 4800, 480);

        //Act
        play.Stop(0.02);
        var tail = SamplePlaybackSignals.ReadAll(play, 480);

        //Assert
        // Clicks are measured by the RMS of the second difference over 1 ms windows: a steady sine
        // gives a small, even value; a jump in the waveform gives a large one.
        tail.Length.Should().Be(960);
        var whole = steady.Concat(tail).ToArray();
        var roughness = SamplePlaybackSignals.WindowedRms(SamplePlaybackSignals.SecondDifference(whole), 48);
        double steadyRoughness = roughness.Skip(2).Take(90).Max();
        roughness.Skip(100).Should().OnlyContain(value => value <= steadyRoughness * 1.1);

        // 480 Hz has a period of exactly 100 samples, so 100-sample windows measure the envelope
        // alone: it must fall in every window, to near silence.
        var level = SamplePlaybackSignals.WindowedRms(tail, 100);
        for (int w = 1; w < level.Length; w++)
        {
            level[w].Should().BeLessThan(level[w - 1]);
        }
        level[^1].Should().BeLessThan(level[0] * 0.1);
        play.IsFinished.Should().BeTrue();
        play.Read(new float[100]).Should().Be(0);
    }

    [Fact]
    public void Stop_without_a_fade_does_click_which_is_why_the_fade_exists()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(480.0, 48000, 48000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Loop = true });
        var steady = SamplePlaybackSignals.ReadExactly(play, 4810, 4810);

        //Act
        play.Stop(0.0);
        var tail = new float[480];
        int read = play.Read(tail);

        //Assert
        read.Should().Be(0);
        var whole = steady.Concat(tail).ToArray();
        var roughness = SamplePlaybackSignals.WindowedRms(SamplePlaybackSignals.SecondDifference(whole.AsSpan(10)), 48);
        double steadyRoughness = roughness.Take(90).Max();
        roughness.Skip(100).First().Should().BeGreaterThan(steadyRoughness * 3.0);
    }

    [Fact]
    public void Gain_change_glides_rather_than_jumping()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Sine(480.0, 48000, 48000), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { Loop = true });
        var before = SamplePlaybackSignals.ReadExactly(play, 4800, 480);

        //Act
        play.Gain = 0.25f;
        var after = SamplePlaybackSignals.ReadExactly(play, 4800, 480);

        //Assert
        var whole = before.Concat(after).ToArray();
        var roughness = SamplePlaybackSignals.WindowedRms(SamplePlaybackSignals.SecondDifference(whole), 48);
        double steadyRoughness = roughness.Skip(2).Take(90).Max();
        roughness.Skip(100).Should().OnlyContain(value => value <= steadyRoughness * 1.1);
        SamplePlaybackSignals.WindowedRms(after.AsSpan(2400), 2400)[0].Should().BeApproximately(0.25 * 0.5 / Math.Sqrt(2.0), 0.002);
        play.Gain.Should().Be(0.25f);
    }

    [Fact]
    public void Rate_change_takes_effect_from_the_next_block()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Ramp(10000), 48000);
        var play = new SamplePlayback(buffer, 48000);
        var first = SamplePlaybackSignals.ReadExactly(play, 100, 100);

        //Act
        play.Rate = 2.0;
        var second = SamplePlaybackSignals.ReadExactly(play, 100, 100);

        //Assert
        first[^1].Should().Be(99f);
        second[0].Should().Be(100f);
        second[1].Should().Be(102f);
        play.Rate.Should().Be(2.0);
    }

    [Fact]
    public void Read_fades_in_over_the_fade_in_time()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(Enumerable.Repeat(1f, 4800).ToArray(), 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { FadeInSeconds = 0.01 });

        //Act
        var output = SamplePlaybackSignals.ReadAll(play, 100);

        //Assert
        output[0].Should().Be(0f);
        output[240].Should().BeApproximately(0.5f, 1e-3f);
        for (int i = 1; i < 480; i++)
        {
            output[i].Should().BeGreaterThan(output[i - 1]);
        }
        output.Skip(480).Should().OnlyContain(value => value == 1f);
    }

    [Fact]
    public void Read_of_a_start_beyond_the_end_plays_nothing()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[480], 48000);
        var play = new SamplePlayback(buffer, 48000, new SamplePlaybackOptions { StartOffsetSeconds = 1.0 });

        //Act
        int read = play.Read(new float[100]);

        //Assert
        read.Should().Be(0);
        play.IsFinished.Should().BeTrue();
    }
}
