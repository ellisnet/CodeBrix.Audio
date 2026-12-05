using System;
using System.Linq;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Wave.SampleProviders;

public class PlaybackVariationTests
{
    private static PlaybackVariation Wide(ulong seed) => new PlaybackVariation(seed)
    {
        MinPitchCents = -150,
        MaxPitchCents = 50,
        MinGainDb = -6,
        MaxGainDb = 1.5,
        MinStartOffsetSeconds = 0.001,
        MaxStartOffsetSeconds = 0.004,
    };

    [Fact]
    public void Draw_reproduces_exactly_from_the_same_seed()
    {
        //Arrange
        var first = Wide(2026);
        var second = Wide(2026);

        //Act
        var a = Enumerable.Range(0, 50).Select(_ => first.Draw()).ToArray();
        var b = Enumerable.Range(0, 50).Select(_ => second.Draw()).ToArray();

        //Assert
        a.Should().Equal(b);
    }

    [Fact]
    public void Draw_differs_between_seeds()
    {
        //Arrange
        var first = Wide(1);
        var second = Wide(2);

        //Act
        var a = Enumerable.Range(0, 20).Select(_ => first.Draw()).ToArray();
        var b = Enumerable.Range(0, 20).Select(_ => second.Draw()).ToArray();

        //Assert
        a.Zip(b).Count(pair => pair.First == pair.Second).Should().Be(0);
    }

    [Fact]
    public void Draw_stays_within_every_range_and_reaches_across_it()
    {
        //Arrange
        var variation = Wide(77);

        //Act
        var draws = Enumerable.Range(0, 2000).Select(_ => variation.Draw()).ToArray();

        //Assert
        draws.Should().OnlyContain(d => d.PitchCents >= -150 && d.PitchCents < 50);
        draws.Should().OnlyContain(d => d.GainDb >= -6 && d.GainDb < 1.5);
        draws.Should().OnlyContain(d => d.StartOffsetSeconds >= 0.001 && d.StartOffsetSeconds < 0.004);
        draws.Min(d => d.PitchCents).Should().BeLessThan(-145);
        draws.Max(d => d.PitchCents).Should().BeGreaterThan(45);
        draws.Min(d => d.GainDb).Should().BeLessThan(-5.9);
        draws.Max(d => d.GainDb).Should().BeGreaterThan(1.4);
    }

    [Fact]
    public void Reset_starts_the_sequence_again()
    {
        //Arrange
        var variation = Wide(5);
        var before = Enumerable.Range(0, 10).Select(_ => variation.Draw()).ToArray();

        //Act
        variation.Reset();
        var after = Enumerable.Range(0, 10).Select(_ => variation.Draw()).ToArray();

        //Assert
        after.Should().Equal(before);
    }

    [Fact]
    public void Draw_rejects_an_inverted_range()
    {
        //Arrange
        var variation = new PlaybackVariation(1) { MinGainDb = 3, MaxGainDb = -3 };

        //Act
        Action act = () => variation.Draw();

        //Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void a_varied_play_combines_the_draw_with_its_own_rate_gain_and_start()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(new float[48000], 48000);
        var options = new SamplePlaybackOptions { Rate = 2.0, Gain = 0.5f, StartOffsetSeconds = 0.1, Variation = Wide(31) };
        var expected = Wide(31).Draw();

        //Act
        var play = new SamplePlayback(buffer, 48000, options);

        //Assert
        play.Rate.Should().BeApproximately(2.0 * PitchRatio.FromCents(expected.PitchCents), 1e-12);
        play.Gain.Should().BeApproximately((float)(0.5 * Math.Pow(10.0, expected.GainDb / 20.0)), 1e-6f);
        play.StartOffsetSeconds.Should().BeApproximately(0.1 + expected.StartOffsetSeconds, 1e-12);
    }

    [Fact]
    public void varied_plays_from_the_same_seed_render_identically()
    {
        //Arrange
        var buffer = SampleBuffer.FromSamples(SamplePlaybackSignals.Noise(4800, 4), 44100);
        float[] Render(ulong seed)
        {
            var pool = new SamplePlaybackPool(48000, 2);
            var options = new SamplePlaybackOptions { Variation = Wide(seed) };
            for (int i = 0; i < 8; i++)
            {
                options.DelaySeconds = i * 0.03;
                pool.Play(buffer, options);
            }
            return SamplePlaybackSignals.ReadExactly(pool, 2 * 48000 / 2, 512);
        }

        //Act
        var first = Render(9);
        var again = Render(9);
        var other = Render(10);

        //Assert
        again.Should().Equal(first);
        other.Should().NotEqual(first);
    }
}
