using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Tests.Utils;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary><see cref="SpatialOutputMode.AmbisonicHeadphones"/>: every emitter through one Ambisonic bus, decoded binaurally.</summary>
public class SpatialSceneAmbisonicTests
{
    private const int Rate = SpatialSignals.Rate;

    private static SpatialScene Scene(int order = 3, AcousticLocation location = null) => new SpatialScene(Rate, new SpatialSceneOptions
    {
        OutputMode = SpatialOutputMode.AmbisonicHeadphones,
        AmbisonicOrder = order,
        Location = location,
    });

    private static double IldDb(float[] stereo) =>
        SpatialSignals.Db(SpatialSignals.Rms(SpatialSignals.Channel(stereo, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(stereo, 1)));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void emitters_are_lateralised_through_the_bus(int order)
    {
        //Arrange
        var left = Scene(order);
        left.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 1), loop: true), new SpatialEmitterOptions { Position = new Vector3(-2f, 0f, 0f) });
        var right = Scene(order);
        right.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 1), loop: true), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, 0f) });

        //Act
        var l = SpatialSignals.Render(left, Rate / 2);
        var r = SpatialSignals.Render(right, Rate / 2);

        //Assert
        left.WaveFormat.Channels.Should().Be(2);
        IldDb(l).Should().BeGreaterThan(4.0);
        IldDb(r).Should().BeLessThan(-4.0);
    }

    [Fact]
    public void the_bus_scene_is_deterministic_independent_of_reads_and_allocates_nothing()
    {
        //Arrange
        SpatialScene Build()
        {
            var scene = Scene(3, AcousticLocations.SmallHall);
            for (int i = 0; i < 12; i++)
            {
                scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(3000 + i * 100, (ulong)i + 1), loop: true), new SpatialEmitterOptions
                {
                    Motion = OrbitMotion.AroundListener(1f + i * 0.3f, 1f + i * 0.2f, height: i % 3 - 1f),
                    SpatialBlend = i == 5 ? 0.5f : 1f,
                    Gain = 0.3f,
                });
            }
            return scene;
        }

        //Act
        var a = SpatialSignals.Render(Build(), Rate / 2, 64);
        var b = SpatialSignals.Render(Build(), Rate / 2, 441);
        var scene = Build();
        var block = new float[2 * 512];
        for (int i = 0; i < 20; i++)
        {
            scene.Read(block);
        }
        Action reads = () =>
        {
            for (int i = 0; i < 20; i++)
            {
                scene.Read(block);
            }
        };
        long allocated = AllocationProbe.LowestBytes(reads);

        //Assert
        b.Should().Equal(a);
        a.Should().Contain(v => v != 0f);
        allocated.Should().Be(0);
    }

    [Fact]
    public void changing_the_head_model_in_the_bus_mode_keeps_playing()
    {
        //Arrange
        var scene = Scene(2);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(300.0, Rate), loop: true), new SpatialEmitterOptions { Position = new Vector3(1f, 0f, -1f) });
        SpatialSignals.Render(scene, 4800);

        //Act
        scene.Hrtf = new AnalyticHeadModel(new AnalyticHeadModelOptions { HeadRadius = 0.1f });
        var output = SpatialSignals.Render(scene, Rate / 2);

        //Assert
        output.Should().OnlyContain(v => float.IsFinite(v));
        SpatialSignals.Rms(output.AsSpan(Rate / 2)).Should().BeGreaterThan(0.01);
    }
}
