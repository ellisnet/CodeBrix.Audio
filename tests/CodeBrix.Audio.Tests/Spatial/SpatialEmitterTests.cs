using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

public class SpatialEmitterTests
{
    private const int Rate = SpatialSignals.Rate;
    private const float C = 343f;

    // ----- Doppler -----

    [Theory]
    [InlineData(20f)]
    [InlineData(40f)]
    public void Doppler_an_approaching_source_is_raised_by_c_over_c_minus_v(float speed)
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(Tone(1000.0), new SpatialEmitterOptions
        {
            Motion = LinearMotion.Inward(Vector3.Zero, -Vector3.UnitZ, speed, startDistance: 160f, stopDistance: 1f),
            DopplerEnabled = true,
            DistanceModel = DistanceModel.None,
        });

        //Act
        double measured = MeasuredFrequency(scene, 1.0, 2.5);

        //Assert
        (measured / 1000.0).Should().BeApproximately(C / (C - speed), 2e-4);
    }

    [Fact]
    public void Doppler_a_receding_source_is_lowered_by_c_over_c_plus_v()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(Tone(1000.0), new SpatialEmitterOptions
        {
            Motion = LinearMotion.Outward(Vector3.Zero, new Vector3(1f, 0f, -1f), 25f, startDistance: 2f),
            DopplerEnabled = true,
            DistanceModel = DistanceModel.None,
        });

        //Act
        double measured = MeasuredFrequency(scene, 1.0, 2.5);

        //Assert
        (measured / 1000.0).Should().BeApproximately(C / (C + 25f), 2e-4);
    }

    [Fact]
    public void Doppler_a_listener_moving_towards_a_still_source_hears_c_plus_v_over_c()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.Listener.Motion = new LinearMotion(Vector3.Zero, -Vector3.UnitZ, 15f);
        scene.AddEmitter(Tone(1000.0), new SpatialEmitterOptions
        {
            Position = new Vector3(0f, 0f, -150f),
            DopplerEnabled = true,
            DistanceModel = DistanceModel.None,
        });

        //Act
        double measured = MeasuredFrequency(scene, 1.0, 2.5);

        //Assert
        (measured / 1000.0).Should().BeApproximately((C + 15f) / C, 2e-4);
    }

    [Fact]
    public void Doppler_the_pitch_shift_is_clamped_to_the_maximum_ratio()
    {
        //Arrange
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { DopplerMaxPitchRatio = 1.03f });
        scene.AddEmitter(Tone(1000.0), new SpatialEmitterOptions
        {
            Motion = LinearMotion.Inward(Vector3.Zero, -Vector3.UnitZ, 30f, startDistance: 160f, stopDistance: 1f),
            DopplerEnabled = true,
            DistanceModel = DistanceModel.None,
        });

        //Act
        double measured = MeasuredFrequency(scene, 1.0, 2.5);

        //Assert
        (measured / 1000.0).Should().BeApproximately(1.03, 2e-4);
    }

    [Fact]
    public void Doppler_off_leaves_the_pitch_alone()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(Tone(1000.0), new SpatialEmitterOptions
        {
            Motion = LinearMotion.Inward(Vector3.Zero, -Vector3.UnitZ, 30f, startDistance: 160f, stopDistance: 1f),
            DistanceModel = DistanceModel.None,
        });

        //Act
        double measured = MeasuredFrequency(scene, 1.0, 2.5);

        //Assert
        measured.Should().BeApproximately(1000.0, 0.05);
    }

    [Fact]
    public void Doppler_off_is_bit_identical_to_never_having_had_a_Doppler_path()
    {
        //Arrange
        SpatialScene Build(bool toggled)
        {
            var scene = new SpatialScene(Rate);
            var emitter = scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(9000, 5), loop: true), new SpatialEmitterOptions
            {
                Motion = new OrbitMotion(new Vector3(0f, 0f, -3f), 4f, 200f),
            });
            if (toggled)
            {
                emitter.DopplerEnabled = true;
                emitter.DopplerEnabled = false;
            }
            return scene;
        }

        //Act
        var never = SpatialSignals.Render(Build(false), Rate);
        var switchedOff = SpatialSignals.Render(Build(true), Rate);

        //Assert
        switchedOff.Should().Equal(never);
    }

    [Fact]
    public void Doppler_switching_on_while_playing_does_not_click()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var emitter = scene.AddEmitter(Tone(200.0), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -0.5f) });
        SpatialSignals.Render(scene, 4800);

        //Act
        emitter.DopplerEnabled = true;
        var left = SpatialSignals.Channel(SpatialSignals.Render(scene, 9600), 0);

        //Assert: windowed RMS never jumps up (the delayed path fades in)
        for (int w = 1; w < 40; w++)
        {
            double previous = SpatialSignals.Rms(left.AsSpan((w - 1) * 240, 240));
            double current = SpatialSignals.Rms(left.AsSpan(w * 240, 240));
            current.Should().BeLessThan(previous * 1.6 + 1e-3);
        }
    }

    // ----- Occlusion and transmission -----

    [Fact]
    public void Occlusion_zero_leaves_the_sound_unchanged()
    {
        //Arrange & Act
        var clear = SpatialSignals.Render(NoiseScene(new SpatialEmitterOptions { Position = new Vector3(1f, 0f, -2f) }), 9600);
        var zero = SpatialSignals.Render(NoiseScene(new SpatialEmitterOptions
        {
            Position = new Vector3(1f, 0f, -2f),
            Occlusion = 0f,
            Transmission = new ThreeBandGains(0.1f, 0.1f, 0.1f),
        }), 9600);

        //Assert
        zero.Should().Equal(clear);
    }

    [Fact]
    public void Occlusion_one_with_no_transmission_silences_the_direct_sound()
    {
        //Arrange
        var scene = NoiseScene(new SpatialEmitterOptions { Position = new Vector3(1f, 0f, -2f), Occlusion = 1f });

        //Act
        var output = SpatialSignals.Render(scene, 9600);

        //Assert: nothing but the -400 dB denormal guard the recursive filters add to their inputs
        output.Should().OnlyContain(v => Math.Abs(v) < 1e-15f);
    }

    [Fact]
    public void Transmission_gains_apply_per_band()
    {
        //Arrange
        double Level(double frequency, float occlusion)
        {
            var scene = new SpatialScene(Rate);
            scene.AddEmitter(Tone(frequency), new SpatialEmitterOptions
            {
                Position = new Vector3(0f, 0f, -1f),
                Occlusion = occlusion,
                Transmission = new ThreeBandGains(1f, 0f, 0f),
            });
            return SpatialSignals.Rms(SpatialSignals.Channel(SpatialSignals.Render(scene, 9600), 0).AsSpan(4800));
        }

        //Act
        double low = SpatialSignals.Db(Level(100.0, 1f) / Level(100.0, 0f));
        double high = SpatialSignals.Db(Level(8000.0, 1f) / Level(8000.0, 0f));

        //Assert
        low.Should().BeApproximately(0.0, 0.5);
        high.Should().BeLessThan(-18.0);
    }

    [Fact]
    public void Occlusion_changes_glide_rather_than_jump()
    {
        //Arrange
        var scene = NoiseScene(new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f) });
        var emitter = scene.Emitters[0];
        var before = SpatialSignals.Channel(SpatialSignals.Render(scene, 4800), 0);

        //Act
        emitter.Occlusion = 1f;
        var after = SpatialSignals.Channel(SpatialSignals.Render(scene, Rate / 2), 0);

        //Assert
        double start = SpatialSignals.Rms(before.AsSpan(2400));
        SpatialSignals.Rms(after.AsSpan(0, 480)).Should().BeGreaterThan(start * 0.7);
        SpatialSignals.Rms(after.AsSpan(4800, 480)).Should().BeInRange(start * 0.1, start * 0.6);
        SpatialSignals.Rms(after.AsSpan(after.Length - 2400)).Should().BeLessThan(start * 0.01);
    }

    // ----- Spatial blend -----

    [Fact]
    public void SpatialBlend_zero_plays_the_source_unplaced_in_both_ears()
    {
        //Arrange
        var noise = SpatialSignals.Noise(4800, 8);
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(new SpatialSignals.ArraySource(noise, loop: true), new SpatialEmitterOptions
        {
            Position = new Vector3(30f, 5f, 2f),
            SpatialBlend = 0f,
            Gain = 0.5f,
        });

        //Act
        var output = SpatialSignals.Render(scene, 4800);

        //Assert: unchanged but for the gain and the head model's constant latency (20 frames)
        for (int i = 0; i < 4700; i++)
        {
            output[2 * (i + 20)].Should().Be(noise[i] * 0.5f);
            output[2 * (i + 20) + 1].Should().Be(noise[i] * 0.5f);
        }
    }

    [Fact]
    public void SpatialBlend_one_is_the_plain_spatialised_sound()
    {
        //Act
        var plain = SpatialSignals.Render(NoiseScene(new SpatialEmitterOptions { Position = new Vector3(3f, 0f, 1f) }), 9600);
        var blended = SpatialSignals.Render(NoiseScene(new SpatialEmitterOptions { Position = new Vector3(3f, 0f, 1f), SpatialBlend = 1f }), 9600);

        //Assert
        blended.Should().Equal(plain);
        Math.Abs(SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(plain, 1)) / SpatialSignals.Rms(SpatialSignals.Channel(plain, 0))))
            .Should().BeGreaterThan(6.0);
    }

    [Fact]
    public void SpatialBlend_crossfades_smoothly_from_placed_to_unplaced()
    {
        //Arrange
        var scene = NoiseScene(new SpatialEmitterOptions { Position = new Vector3(1f, 0f, 0f) });
        var emitter = scene.Emitters[0];
        SpatialSignals.Render(scene, 4800);

        //Act
        emitter.SpatialBlend = 0f;
        var output = SpatialSignals.Render(scene, Rate);
        var left = SpatialSignals.Channel(output, 0);
        var right = SpatialSignals.Channel(output, 1);

        //Assert
        double previousIld = double.MaxValue;
        for (int w = 0; w < 20; w++)
        {
            var l = left.AsSpan(w * 480, 480);
            var r = right.AsSpan(w * 480, 480);
            double ild = SpatialSignals.Db(SpatialSignals.Rms(r) / SpatialSignals.Rms(l));
            ild.Should().BeLessThan(previousIld + 0.5);
            previousIld = ild;
        }
        double finalIld = SpatialSignals.Db(SpatialSignals.Rms(right.AsSpan(Rate - 4800)) / SpatialSignals.Rms(left.AsSpan(Rate - 4800)));
        finalIld.Should().BeApproximately(0.0, 0.01);
    }

    private static SpatialSignals.ArraySource Tone(double frequency) =>
        new SpatialSignals.ArraySource(SpatialSignals.Sine(frequency, Rate), loop: true);

    private static SpatialScene NoiseScene(SpatialEmitterOptions options)
    {
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 6), loop: true), options);
        return scene;
    }

    private static double MeasuredFrequency(SpatialScene scene, double fromSeconds, double toSeconds)
    {
        var output = SpatialSignals.Channel(SpatialSignals.Render(scene, (int)(toSeconds * Rate)), 0);
        int from = (int)(fromSeconds * Rate);
        return SpatialSignals.ZeroCrossingFrequency(output.AsSpan(from));
    }
}
