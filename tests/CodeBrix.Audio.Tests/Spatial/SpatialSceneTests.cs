using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Models;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Tests.Utils;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

public class SpatialSceneTests
{
    private const int Rate = SpatialSignals.Rate;

    [Fact]
    public void the_scene_is_a_stereo_float_provider_at_its_rate_that_never_ends()
    {
        //Arrange
        var scene = new SpatialScene(44100);
        var buffer = Enumerable.Repeat(1f, 1001).ToArray();

        //Act
        int read = scene.Read(buffer);

        //Assert
        scene.WaveFormat.SampleRate.Should().Be(44100);
        scene.WaveFormat.Channels.Should().Be(2);
        scene.WaveFormat.Encoding.Should().Be(WaveFormatEncoding.IeeeFloat);
        read.Should().Be(1001);
        buffer.Should().OnlyContain(v => v == 0f);
        scene.FramesRendered.Should().Be(500);
    }

    [Fact]
    public void the_same_scene_renders_bit_identically_every_time()
    {
        //Act
        var first = SpatialSignals.Render(BuildBusyScene(), Rate * 2);
        var second = SpatialSignals.Render(BuildBusyScene(), Rate * 2);

        //Assert
        second.Should().Equal(first);
        first.Should().Contain(v => v != 0f);
    }

    [Fact]
    public void the_output_does_not_depend_on_how_the_scene_is_read()
    {
        //Act
        var reference = SpatialSignals.Render(BuildBusyScene(), Rate * 2, 64);
        var odd = SpatialSignals.Render(BuildBusyScene(), Rate * 2, 441);
        var large = SpatialSignals.Render(BuildBusyScene(), Rate * 2, 4096);
        var tiny = SpatialSignals.Render(BuildBusyScene(), Rate * 2, 7);

        //Assert
        odd.Should().Equal(reference);
        large.Should().Equal(reference);
        tiny.Should().Equal(reference);
    }

    [Fact]
    public void AddEmitter_rejects_a_source_at_another_sample_rate()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var source = new SpatialSignals.ArraySource(new float[100], rate: 44100);

        //Act
        Action act = () => scene.AddEmitter(source);

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage("*44100 Hz*48000 Hz*SampleBuffer*");
    }

    [Fact]
    public void AddEmitter_plays_a_recording_at_another_rate_through_the_variable_rate_player()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var buffer = SampleBuffer.FromSamples(SpatialSignals.Sine(441.0, 44100, 44100), 44100);
        scene.Listener.Position = Vector3.Zero;

        //Act
        scene.AddEmitter(buffer, new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f) });
        var output = SpatialSignals.Channel(SpatialSignals.Render(scene, Rate / 2), 0);

        //Assert: still 441 Hz at the scene's 48 kHz
        SpatialSignals.ZeroCrossingFrequency(output.AsSpan(4800)).Should().BeApproximately(441.0, 0.5);
    }

    [Fact]
    public void a_multichannel_source_is_averaged_or_one_channel_is_chosen()
    {
        //Arrange
        var stereo = new float[2 * 4800];
        for (int i = 0; i < 4800; i++)
        {
            stereo[2 * i] = 0.5f;
            stereo[2 * i + 1] = -0.25f;
        }
        var averaged = new SpatialScene(Rate);
        averaged.AddEmitter(new SpatialSignals.ArraySource(stereo, loop: true, channels: 2), new SpatialEmitterOptions { SpatialBlend = 0f });
        var chosen = new SpatialScene(Rate);
        chosen.AddEmitter(new SpatialSignals.ArraySource(stereo, loop: true, channels: 2), new SpatialEmitterOptions { SpatialBlend = 0f, SourceChannel = 1 });

        //Act
        var a = SpatialSignals.Render(averaged, 2000);
        var c = SpatialSignals.Render(chosen, 2000);

        //Assert
        a[2 * 1000].Should().BeApproximately(0.125f, 1e-6f);
        c[2 * 1000 + 1].Should().BeApproximately(-0.25f, 1e-6f);
    }

    [Fact]
    public void an_emitter_whose_source_ends_removes_itself_after_its_tail()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var once = scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(300.0, 1000)));
        var kept = scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(300.0, 1000)), new SpatialEmitterOptions { RemoveWhenSourceEnds = false });

        //Act
        SpatialSignals.Render(scene, 4800);

        //Assert
        once.HasSourceEnded.Should().BeTrue();
        once.IsRemoved.Should().BeTrue();
        kept.HasSourceEnded.Should().BeTrue();
        kept.IsRemoved.Should().BeFalse();
        scene.Emitters.Should().ContainSingle().Which.Should().BeSameAs(kept);
    }

    [Fact]
    public void an_ended_emitter_that_stays_can_still_be_removed()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var kept = scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(300.0, 1000)), new SpatialEmitterOptions { RemoveWhenSourceEnds = false });
        SpatialSignals.Render(scene, 4800);

        //Act
        kept.Remove(0.01);
        SpatialSignals.Render(scene, 960);

        //Assert
        kept.IsRemoved.Should().BeTrue();
        scene.Emitters.Should().BeEmpty();
    }

    [Fact]
    public void Remove_fades_the_emitter_out_and_takes_it_out_of_the_scene()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var emitter = scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(200.0, Rate), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f) });
        SpatialSignals.Render(scene, 4800);

        //Act
        scene.RemoveEmitter(emitter, 0.02).Should().BeTrue();
        var fade = SpatialSignals.Channel(SpatialSignals.Render(scene, 4800), 0);

        //Assert
        double before = SpatialSignals.Rms(fade.AsSpan(0, 240));
        double during = SpatialSignals.Rms(fade.AsSpan(480, 240));
        double after = SpatialSignals.Rms(fade.AsSpan(2400));
        during.Should().BeLessThan(before);
        during.Should().BeGreaterThan(0.0);
        after.Should().Be(0.0);
        emitter.IsRemoved.Should().BeTrue();
        scene.RemoveEmitter(emitter).Should().BeFalse();
    }

    [Fact]
    public void a_paused_emitter_is_silent_and_does_not_read_its_source()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var source = new SpatialSignals.ArraySource(SpatialSignals.Sine(200.0, Rate), loop: true);
        var emitter = scene.AddEmitter(source, new SpatialEmitterOptions { Position = new Vector3(1f, 0f, 0f) });
        SpatialSignals.Render(scene, 960);

        //Act
        emitter.IsPaused = true;
        SpatialSignals.Render(scene, 4800);
        int readsWhilePaused = source.Reads;
        var silent = SpatialSignals.Render(scene, 4800);
        int readsAfter = source.Reads;
        emitter.IsPaused = false;
        var resumed = SpatialSignals.Render(scene, 4800);

        //Assert
        silent.Should().OnlyContain(v => v == 0f);
        readsAfter.Should().Be(readsWhilePaused);
        SpatialSignals.Rms(resumed.AsSpan(2000)).Should().BeGreaterThan(0.05);
    }

    [Fact]
    public void turning_the_head_keeps_the_sound_fixed_in_the_room()
    {
        //Arrange: a sound to the listener's left (-X)
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 9), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(-3f, 0f, 0f) });

        //Act
        var facingAhead = SpatialSignals.Render(scene, 9600);
        scene.Listener.SetYawPitch(90f); // now facing -X: the sound is in front
        SpatialSignals.Render(scene, 4800);
        var facingIt = SpatialSignals.Render(scene, 9600);
        scene.Listener.SetYawPitch(180f); // now facing +Z: the sound is on the right
        SpatialSignals.Render(scene, 4800);
        var facingBack = SpatialSignals.Render(scene, 9600);

        //Assert
        Ild(facingAhead).Should().BeGreaterThan(6.0);
        Math.Abs(Ild(facingIt)).Should().BeLessThan(0.5);
        Ild(facingBack).Should().BeLessThan(-6.0);
    }

    [Fact]
    public void an_orbit_around_the_listener_follows_the_listener()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.Listener.Position = new Vector3(100f, 0f, 0f);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 4), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 4f) });

        //Act: a quarter turn in, the sound is on the listener's right
        SpatialSignals.Render(scene, Rate - 4800);
        var right = SpatialSignals.Render(scene, 9600);

        //Assert
        Ild(right).Should().BeLessThan(-6.0);
        SpatialSignals.Rms(right).Should().BeGreaterThan(0.05);
    }

    [Fact]
    public void the_distance_model_sets_the_level()
    {
        //Arrange
        float Level(DistanceModel model)
        {
            var scene = new SpatialScene(Rate);
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 2), loop: true),
                new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -4f), DistanceModel = model });
            return (float)SpatialSignals.Rms(SpatialSignals.Render(scene, 9600).AsSpan(2000));
        }

        //Act
        float half = Level(DistanceModel.FromFunction(_ => 0.5f));
        float full = Level(DistanceModel.FromFunction(_ => 1f));
        float inverse = Level(new InverseDistanceModel(1f));

        //Assert
        (half / full).Should().BeApproximately(0.5f, 1e-4f);
        (inverse / full).Should().BeApproximately(0.25f, 1e-4f);
    }

    [Fact]
    public void a_cardioid_emitter_facing_away_is_much_quieter_than_facing_the_listener()
    {
        //Arrange
        double Level(EmitterOrientationMode mode, Quaternion orientation)
        {
            var scene = new SpatialScene(Rate);
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 2), loop: true), new SpatialEmitterOptions
            {
                Position = new Vector3(0f, 0f, -3f),
                Orientation = orientation,
                OrientationMode = mode,
                Directivity = new PolarDirectivity(0.5f, 2f),
            });
            return SpatialSignals.Rms(SpatialSignals.Render(scene, 9600).AsSpan(2000));
        }

        //Act: identity faces -Z, away from the listener at the origin
        double away = Level(EmitterOrientationMode.Fixed, Quaternion.Identity);
        double towards = Level(EmitterOrientationMode.Fixed, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));
        double faceListener = Level(EmitterOrientationMode.FaceListener, Quaternion.Identity);

        //Assert
        away.Should().BeLessThan(towards * 0.01);
        faceListener.Should().BeApproximately(towards, towards * 1e-3);
    }

    [Fact]
    public void the_master_gain_scales_the_output()
    {
        //Arrange
        SpatialScene Build(float gain)
        {
            var scene = new SpatialScene(Rate) { MasterGain = gain };
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 3), loop: true), new SpatialEmitterOptions { Position = new Vector3(1f, 0f, -1f) });
            return scene;
        }

        //Act
        var full = SpatialSignals.Render(Build(1f), 4800);
        var half = SpatialSignals.Render(Build(0.5f), 4800);

        //Assert
        for (int i = 0; i < full.Length; i++)
        {
            half[i].Should().BeApproximately(full[i] * 0.5f, 1e-6f);
        }
    }

    [Fact]
    public void changing_the_head_model_while_playing_crossfades_without_a_click()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(300.0, Rate), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(2f, 0f, -1f) });
        SpatialSignals.Render(scene, 4800);
        var darkHead = new AnalyticHeadModel(new AnalyticHeadModelOptions { HeadRadius = 0.12f, ShadowMinimumAlpha = 0.05f });

        //Act
        scene.Hrtf = darkHead;
        var output = SpatialSignals.Channel(SpatialSignals.Render(scene, 9600), 0);

        //Assert
        scene.Hrtf.Should().BeSameAs(darkHead);
        MaxStep(output).Should().BeLessThan(0.5 * 2.0 * Math.PI * 300.0 / Rate * 2.0);
        output.Should().OnlyContain(v => float.IsFinite(v));
    }

    [Fact]
    public async Task adding_and_removing_emitters_while_rendering_is_safe()
    {
        //Arrange
        var scene = new SpatialScene(Rate);
        var token = TestContext.Current.CancellationToken;
        var block = new float[2 * 256];
        using var done = new ManualResetEventSlim(false);
        var noise = SpatialSignals.Noise(4800, 11);

        //Act
        var control = Task.Run(() =>
        {
            for (int i = 0; i < 400; i++)
            {
                var emitter = scene.AddEmitter(new SpatialSignals.ArraySource(noise), new SpatialEmitterOptions
                {
                    Position = new Vector3(i % 5, 0f, -1f),
                    DopplerEnabled = i % 3 == 0,
                });
                emitter.Gain = 0.5f;
                emitter.Occlusion = (i % 4) / 4f;
                if (i % 2 == 0)
                {
                    emitter.Remove(0.001);
                }
                if (i % 50 == 0)
                {
                    scene.Hrtf = new AnalyticHeadModel(new AnalyticHeadModelOptions { HeadRadius = 0.08f + (i % 3) * 0.01f });
                }
            }
            done.Set();
        }, token);
        while (!done.IsSet)
        {
            scene.Read(block);
        }
        await control.WaitAsync(token);
        foreach (var emitter in scene.Emitters)
        {
            emitter.Remove(0.0);
        }
        for (int i = 0; i < 20; i++)
        {
            scene.Read(block);
        }

        //Assert
        control.IsCompletedSuccessfully.Should().BeTrue();
        scene.Emitters.Should().BeEmpty();
        block.Should().OnlyContain(v => v == 0f);
    }

    [Theory]
    [InlineData(SampleInterpolation.CatmullRom)]
    [InlineData(SampleInterpolation.WindowedSinc)]
    public void Read_allocates_nothing_in_steady_state(SampleInterpolation dopplerInterpolation)
    {
        //Arrange
        var scene = BuildBusyScene(dopplerInterpolation);
        var block = new float[2 * 512];
        for (int i = 0; i < 20; i++)
        {
            scene.Read(block);
        }
        Action fiftyReads = () =>
        {
            for (int i = 0; i < 50; i++)
            {
                scene.Read(block);
            }
        };

        //Act
        long allocated = AllocationProbe.LowestBytes(fiftyReads);

        //Assert
        allocated.Should().Be(0);
        scene.Emitters.Should().HaveCount(6);
    }

    // Six emitters using every feature: motions, Doppler, occlusion, directivity, a part blend.
    internal static SpatialScene BuildBusyScene(SampleInterpolation dopplerInterpolation = SampleInterpolation.CatmullRom)
    {
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { DopplerInterpolation = dopplerInterpolation });
        scene.Listener.Motion = new LinearMotion(Vector3.Zero, Vector3.UnitX, 0.5f);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 1), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 1.5f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(330.0, 9000), loop: true),
            new SpatialEmitterOptions { Motion = LinearMotion.Inward(Vector3.Zero, new Vector3(1f, 0f, -1f), 20f, 40f, 2f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(5000, 2), loop: true), new SpatialEmitterOptions
        {
            Position = new Vector3(-2f, 1f, 1f),
            Occlusion = 0.7f,
            Transmission = new ThreeBandGains(0.5f, 0.2f, 0.05f),
            Directivity = new ConeDirectivity(60f, 200f, 0.3f, 0.7f),
            OrientationMode = EmitterOrientationMode.FaceDirectionOfTravel,
        });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(550.0, 4000), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -1f), SpatialBlend = 0.4f });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(3000, 3), loop: true), new SpatialEmitterOptions
        {
            Motion = new WaypointPathMotion(new[]
            {
                new Waypoint(0.0, new Vector3(0f, 0f, -5f)),
                new Waypoint(0.7, new Vector3(5f, 2f, 0f)),
                new Waypoint(1.5, new Vector3(0f, 0f, -5f)),
            }, WaypointInterpolation.Smooth, loop: true),
            Directivity = PolarDirectivity.Cardioid,
            OrientationMode = EmitterOrientationMode.FaceListener,
            DopplerEnabled = true,
        });
        var stereo = new SpatialSignals.ArraySource(SpatialSignals.Noise(2 * 3000, 4), loop: true, channels: 2);
        scene.AddEmitter(stereo, new SpatialEmitterOptions { Position = new Vector3(3f, -1f, 2f), Gain = 0.7f });
        return scene;
    }

    // Left minus right level, dB.
    private static double Ild(float[] interleaved) =>
        SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(interleaved, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(interleaved, 1)));

    private static double MaxStep(float[] signal)
    {
        double max = 0.0;
        for (int i = 1; i < signal.Length; i++)
        {
            max = Math.Max(max, Math.Abs(signal[i] - signal[i - 1]));
        }
        return max;
    }
}
