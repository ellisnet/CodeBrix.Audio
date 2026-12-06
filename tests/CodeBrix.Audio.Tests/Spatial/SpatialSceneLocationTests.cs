using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Tests.Utils;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// Acoustic locations in a <see cref="SpatialScene"/>: one shared reverb per location, the
/// direct-to-reverberant balance growing with distance, per-emitter overrides, a location change
/// crossfading without a level jump, and the scene's determinism, block-size independence and
/// allocation-free rendering holding with a location active - and with a location's BARRIER (a sound
/// heard from inside something) active, in every output mode.
/// </summary>
public class SpatialSceneLocationTests
{
    private const int Rate = SpatialSignals.Rate;

    [Fact]
    public void a_scene_with_a_location_still_renders_bit_identically_every_time()
    {
        //Arrange + Act
        var a = SpatialSignals.Render(BusyScene(AcousticLocations.Church), Rate);
        var b = SpatialSignals.Render(BusyScene(AcousticLocations.Church), Rate);

        //Assert
        a.Should().Equal(b);
        SpatialSignals.Rms(a).Should().BeGreaterThan(0.0);
    }

    [Fact]
    public void a_scene_with_a_location_does_not_depend_on_how_it_is_read()
    {
        //Arrange + Act
        var big = SpatialSignals.Render(BusyScene(AcousticLocations.Canyon), Rate, 4096);
        var odd = SpatialSignals.Render(BusyScene(AcousticLocations.Canyon), Rate, 37);

        //Assert
        odd.Should().Equal(big);
    }

    [Fact]
    public void reading_a_scene_with_locations_allocates_nothing_in_steady_state()
    {
        //Arrange - the busy scene in a location, one emitter in another.
        var scene = SpatialSceneTests.BuildBusyScene();
        scene.Location = AcousticLocations.ConcertHall;
        scene.Emitters[2].Location = AcousticLocations.TiledBathroom;
        var block = new float[2 * 512];
        for (var i = 0; i < 20; i++)
        {
            scene.Read(block);
        }

        Action fiftyReads = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                scene.Read(block);
            }
        };

        //Act
        var allocated = AllocationProbe.LowestBytes(fiftyReads);

        //Assert
        allocated.Should().Be(0);
        scene.LocationBusCount.Should().Be(2);
    }

    [Fact]
    public void every_emitter_in_a_location_shares_one_reverb()
    {
        //Arrange
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LargeHall });

        //Act
        for (var i = 0; i < 8; i++)
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4000, (ulong)i), loop: true),
                new SpatialEmitterOptions { Position = new Vector3(i - 4f, 0f, -3f) });
        }

        SpatialSignals.Render(scene, 4800);

        //Assert
        scene.LocationBusCount.Should().Be(1);
        scene.Location.Should().BeSameAs(AcousticLocations.LargeHall);
    }

    [Fact]
    public void a_reverb_send_of_zero_renders_exactly_what_the_scene_renders_without_a_location()
    {
        //Arrange
        var plain = new SpatialScene(Rate);
        var located = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.Cathedral });
        foreach (var scene in new[] { plain, located })
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 9), loop: true),
                new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 2f), ReverbSend = 0f });
        }

        //Act
        var a = SpatialSignals.Render(plain, Rate / 2);
        var b = SpatialSignals.Render(located, Rate / 2);

        //Assert
        b.Should().Equal(a);
    }

    [Fact]
    public void the_further_the_emitter_the_more_of_the_room_is_heard()
    {
        //Arrange - the same emitter at 1 m and at 8 m, rendered dry and in a room; the room's share is
        // what the location adds.
        double ReverberantToDirect(float distance)
        {
            var dry = new SpatialScene(Rate);
            var room = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LargeHall.WithEarlyReflectionLevel(0f) });
            foreach (var scene in new[] { dry, room })
            {
                scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 4), loop: true),
                    new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -distance) });
            }

            var direct = SpatialSignals.Render(dry, 3 * Rate);
            var total = SpatialSignals.Render(room, 3 * Rate);
            var reverberant = new float[total.Length];
            for (var i = 0; i < total.Length; i++)
            {
                reverberant[i] = total[i] - direct[i];
            }

            return SpatialSignals.Rms(reverberant.AsSpan(2 * Rate * 2)) / SpatialSignals.Rms(direct.AsSpan(2 * Rate * 2));
        }

        //Act
        var near = ReverberantToDirect(1f);
        var far = ReverberantToDirect(8f);

        //Assert - the direct sound falls as 1/d while the reverberant field does not: about 8 times
        // (18 dB) more room relative to the direct sound at 8 m.
        SpatialSignals.Db(far / near).Should().BeInRange(14.0, 22.0);
    }

    [Fact]
    public void an_emitter_can_have_a_location_of_its_own()
    {
        //Arrange - a dry scene; one emitter heard in a stairwell.
        var plain = new SpatialScene(Rate);
        var overridden = new SpatialScene(Rate);
        plain.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4800, 5)), new SpatialEmitterOptions { Position = new Vector3(0, 0, -2f) });
        var emitter = overridden.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(4800, 5)),
            new SpatialEmitterOptions { Position = new Vector3(0, 0, -2f), Location = AcousticLocations.Stairwell, RemoveWhenSourceEnds = false });

        //Act
        var a = SpatialSignals.Render(plain, Rate);
        var b = SpatialSignals.Render(overridden, Rate);

        //Assert - the stairwell's tail is still ringing long after the 0.1 s burst.
        emitter.Location.Should().BeSameAs(AcousticLocations.Stairwell);
        SpatialSignals.Rms(a.AsSpan(2 * Rate / 2)).Should().Be(0.0);
        SpatialSignals.Rms(b.AsSpan(2 * Rate / 2)).Should().BeGreaterThan(1e-4);
    }

    [Fact]
    public void a_dry_override_keeps_an_emitter_out_of_the_scenes_location()
    {
        //Arrange
        var plain = new SpatialScene(Rate);
        var located = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.Cathedral });
        plain.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(9000, 6), loop: true), new SpatialEmitterOptions { Position = new Vector3(1, 0, -2f) });
        located.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(9000, 6), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(1, 0, -2f), Location = AcousticLocation.None });

        //Act + Assert
        SpatialSignals.Render(located, Rate / 2).Should().Equal(SpatialSignals.Render(plain, Rate / 2));
    }

    [Fact]
    public void changing_the_scenes_location_crossfades_without_a_level_jump()
    {
        //Arrange - steady noise 6 m away, from a living room into a large cave at 2 s.
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LivingRoom, LocationCrossfadeSeconds = 1.0 });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 7), loop: true), new SpatialEmitterOptions { Position = new Vector3(0, 0, -6f) });
        var output = new float[2 * 6 * Rate];

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            if (offset == 2 * 2 * Rate)
            {
                scene.Location = AcousticLocations.LargeCave;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        //Assert - 20 ms RMS windows: no neighbour-to-neighbour step over 1.5 dB.
        var left = SpatialSignals.Channel(output, 0);
        var window = Rate / 50;
        for (var w = 26; w < left.Length / window; w++)
        {
            var a = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan((w - 1) * window, window)));
            var b = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan(w * window, window)));
            Math.Abs(b - a).Should().BeLessThan(1.5, "window {0}", w);
        }
    }

    [Fact]
    public void under_water_the_direct_sound_is_muffled()
    {
        //Arrange
        var air = new SpatialScene(Rate);
        var water = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.Underwater.WithWetLevel(0f).WithEarlyReflectionLevel(0f) });
        foreach (var scene in new[] { air, water })
        {
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(6000.0, Rate), loop: true),
                new SpatialEmitterOptions { Position = new Vector3(0, 0, -2f) });
        }

        //Act
        var a = SpatialSignals.Render(air, Rate / 2);
        var b = SpatialSignals.Render(water, Rate / 2);

        //Assert
        SpatialSignals.Db(SpatialSignals.Rms(b.AsSpan(Rate / 2)) / SpatialSignals.Rms(a.AsSpan(Rate / 2))).Should().BeLessThan(-12.0);
    }

    [Fact]
    public void the_early_reflections_follow_the_emitters_position()
    {
        //Arrange - an emitter close to the left wall of a small hall against one in the middle;
        // early reflections only (no tail).
        var location = AcousticLocations.SmallHall.WithWetLevel(0f);
        double LeftOverRight(Vector3 position)
        {
            var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = location });
            var dry = new SpatialScene(Rate);
            foreach (var s in new[] { scene, dry })
            {
                s.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(Rate, 8), loop: true), new SpatialEmitterOptions { Position = position });
            }

            var total = SpatialSignals.Render(scene, Rate);
            var direct = SpatialSignals.Render(dry, Rate);
            var reflections = new float[total.Length];
            for (var i = 0; i < total.Length; i++)
            {
                reflections[i] = total[i] - direct[i];
            }

            return SpatialSignals.Rms(SpatialSignals.Channel(reflections, 0)) / SpatialSignals.Rms(SpatialSignals.Channel(reflections, 1));
        }

        //Act - the listener stands near the middle of the 12 m wide hall (x = 0 here).
        var centre = LeftOverRight(new Vector3(0f, 0f, -3f));
        var nearLeftWall = LeftOverRight(new Vector3(-5f, 0f, -3f));

        //Assert - the reflections differ, and lean further left with the source by the left wall.
        nearLeftWall.Should().NotBe(centre);
        nearLeftWall.Should().BeGreaterThan(centre);
    }

    [Fact]
    public void a_location_without_a_barrier_renders_exactly_as_before()
    {
        //Arrange
        var barrier = new AcousticBarrier(400f, AcousticBarrierSlope.DecibelsPerOctave24, 12f);
        var room = AcousticLocations.MediumRoom;

        //Act
        var plain = SpatialSignals.Render(BusyScene(room), Rate);
        var cleared = SpatialSignals.Render(BusyScene(room.WithBarrier(barrier).WithBarrier(null)), Rate);
        var walled = SpatialSignals.Render(BusyScene(room.WithBarrier(barrier)), Rate);

        //Assert
        cleared.Should().Equal(plain);
        walled.Should().NotEqual(plain);
    }

    [Fact]
    public void the_barrier_muffles_the_direct_sound_and_what_feeds_the_reverb()
    {
        //Arrange - a low and a high tone together, 3 m away in a large hall, with and without a steep
        // barrier; the room's share is the whole minus the same scene with no reverb or reflections.
        var tones = new float[Rate];
        var low = SpatialSignals.Sine(200.0, Rate);
        var high = SpatialSignals.Sine(5000.0, Rate);
        for (var i = 0; i < tones.Length; i++)
        {
            tones[i] = low[i] + high[i];
        }

        double[] HighOverLow(AcousticLocation location)
        {
            float[] Render(AcousticLocation l)
            {
                var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = l });
                scene.AddEmitter(new SpatialSignals.ArraySource(tones, loop: true), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, -3f) });
                return SpatialSignals.Channel(SpatialSignals.Render(scene, 3 * Rate), 0).AsSpan(2 * Rate).ToArray();
            }

            var total = Render(location);
            var direct = Render(location.WithWetLevel(0f).WithEarlyReflectionLevel(0f));
            var room = new float[total.Length];
            for (var i = 0; i < room.Length; i++)
            {
                room[i] = total[i] - direct[i];
            }

            return new[]
            {
                SpatialSignals.Db(SpatialSignals.Magnitude(direct, 5000.0) / SpatialSignals.Magnitude(direct, 200.0)),
                SpatialSignals.Db(SpatialSignals.Magnitude(room, 5000.0) / SpatialSignals.Magnitude(room, 200.0)),
            };
        }

        var hall = AcousticLocations.LargeHall;
        var walled = hall.WithBarrier(new AcousticBarrier(600f, AcousticBarrierSlope.DecibelsPerOctave24, 0f));

        //Act
        var open = HighOverLow(hall);
        var behind = HighOverLow(walled);

        //Assert - 24 dB/octave from 600 Hz is about 72 dB down at 5 kHz: the direct sound and the room's
        // share both lose most of it.
        (open[0] - behind[0]).Should().BeGreaterThan(55.0);
        (open[1] - behind[1]).Should().BeGreaterThan(40.0);
    }

    [Fact]
    public void an_emitters_own_location_brings_its_barrier_and_occlusion_still_works_on_top()
    {
        //Arrange - a dry scene; a 3 kHz tone heard through a door (the emitter's own location), with and
        // without the door's barrier, then also half occluded.
        double Level(AcousticLocation location, float occlusion)
        {
            var scene = new SpatialScene(Rate);
            scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(3000.0, Rate), loop: true), new SpatialEmitterOptions
            {
                Position = new Vector3(0f, 0f, -2f),
                Location = location.WithWetLevel(0f).WithEarlyReflectionLevel(0f),
                Occlusion = occlusion,
                Transmission = new ThreeBandGains(0.5f, 0.5f, 0.5f),
            });
            return SpatialSignals.Rms(SpatialSignals.Channel(SpatialSignals.Render(scene, Rate), 0).AsSpan(Rate / 2));
        }

        var door = AcousticLocations.ThroughClosedDoor;

        //Act
        var open = Level(door.WithBarrier(null), 0f);
        var closed = Level(door, 0f);
        var closedAndOccluded = Level(door, 1f);

        //Assert - about 16 + 21 dB through the door at 3 kHz; full occlusion through a transmission of 0.5
        // takes 6 dB more.
        SpatialSignals.Db(closed / open).Should().BeInRange(-42.0, -32.0);
        SpatialSignals.Db(closedAndOccluded / closed).Should().BeApproximately(-6.0, 0.5);
    }

    [Fact]
    public void changing_into_and_out_of_a_barrier_location_does_not_click()
    {
        //Arrange - two low tones (which pass the wall, so their level can be followed) 3 m away in a
        // living room; at 2 s the next room through a wall, at 4.5 s back.
        var tones = new float[Rate];
        var a = SpatialSignals.Sine(110.0, Rate, amplitude: 0.25f);
        var b = SpatialSignals.Sine(165.0, Rate, amplitude: 0.25f);
        for (var i = 0; i < tones.Length; i++)
        {
            tones[i] = a[i] + b[i];
        }

        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LivingRoom });
        scene.AddEmitter(new SpatialSignals.ArraySource(tones, loop: true), new SpatialEmitterOptions { Position = new Vector3(0, 0, -3f) });
        var output = new float[2 * 7 * Rate];

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            if (offset == 2 * 2 * Rate)
            {
                scene.Location = AcousticLocations.NextRoomThroughWall;
            }

            if (offset == 2 * 9 * Rate / 2)
            {
                scene.Location = AcousticLocations.LivingRoom;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        var left = SpatialSignals.Channel(output, 0);

        //Assert - 20 ms RMS windows: no neighbour-to-neighbour step over 1.5 dB, though the level falls
        // by several dB and comes back.
        var window = Rate / 50;
        var levels = new double[left.Length / window];
        for (var w = 0; w < levels.Length; w++)
        {
            levels[w] = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan(w * window, window)));
        }

        for (var w = 26; w < levels.Length; w++)
        {
            Math.Abs(levels[w] - levels[w - 1]).Should().BeLessThan(1.5, "window {0}", w);
        }

        (levels[95] - levels[215]).Should().BeGreaterThan(5.0);

        // No click: in the high-passed signal (a second difference - the tones are some 70 dB down there)
        // no 5 ms window during or after either change rises more than 6 dB above the loudest before.
        var residual = new float[left.Length];
        for (var i = 2; i < left.Length; i++)
        {
            residual[i] = left[i] - 2f * left[i - 1] + left[i - 2];
        }

        var fine = Rate / 200;
        var before = double.MinValue;
        for (var w = 40; w < 400; w++)
        {
            before = Math.Max(before, SpatialSignals.Db(SpatialSignals.Rms(residual.AsSpan(w * fine, fine))));
        }

        for (var w = 400; w < left.Length / fine; w++)
        {
            SpatialSignals.Db(SpatialSignals.Rms(residual.AsSpan(w * fine, fine))).Should().BeLessThan(before + 6.0, "5 ms window {0}", w);
        }
    }

    [Theory]
    [InlineData(SpatialOutputMode.Headphones)]
    [InlineData(SpatialOutputMode.Speakers)]
    [InlineData(SpatialOutputMode.AmbisonicHeadphones)]
    public void with_a_barrier_location_the_scene_is_deterministic_block_size_independent_and_allocation_free(SpatialOutputMode mode)
    {
        //Arrange - the busy scene inside a closed car, one emitter heard through a wall instead.
        SpatialScene Build()
        {
            var options = new SpatialSceneOptions { Location = AcousticLocations.InsideClosedCar, SubBlockFrames = 32, OutputMode = mode };
            if (mode == SpatialOutputMode.Speakers)
            {
                options.SpeakerLayout = CodeBrix.Audio.Engine.Components.SpeakerLayout.Surround51;
            }

            var scene = BusyScene(options);
            scene.Emitters[1].Location = AcousticLocations.NextRoomThroughWall;
            return scene;
        }

        //Act
        var first = RenderAny(Build(), Rate, 512);
        var again = RenderAny(Build(), Rate, 512);
        var odd = RenderAny(Build(), Rate, 37);
        var steady = Build();
        var block = new float[steady.WaveFormat.Channels * 512];
        for (var i = 0; i < 20; i++)
        {
            steady.Read(block);
        }

        Action fiftyReads = () =>
        {
            for (var i = 0; i < 50; i++)
            {
                steady.Read(block);
            }
        };
        var allocated = AllocationProbe.LowestBytes(fiftyReads);

        //Assert
        first.Should().Contain(v => v != 0f);
        first.Should().OnlyContain(v => float.IsFinite(v));
        again.Should().Equal(first);
        odd.Should().Equal(first);
        allocated.Should().Be(0);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void a_second_location_change_during_a_crossfade_does_not_click_or_jump(double atPortion)
    {
        //Arrange - two low tones 3 m away in a living room; at 2 s into a tiled bathroom whose direct
        // sound is muffled to a quarter, and part-way through that crossfade on into a medium room. The
        // fade under way must carry on from where it had got to - the direct-sound filter, the early
        // reflections and the reverb sends - while the newest location fades in.
        var muffled = AcousticLocations.TiledBathroom.WithDryBands(new AcousticBands(0.25f, 0.25f, 0.25f), "Muffled bathroom");
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LivingRoom, LocationCrossfadeSeconds = 1.0 });
        scene.AddEmitter(new SpatialSignals.ArraySource(TwoLowTones(), loop: true), new SpatialEmitterOptions { Position = new Vector3(0, 0, -3f) });
        var secondAt = 2 * (2 * Rate + (int)Math.Round(atPortion * Rate / 480) * 480);
        var output = new float[2 * 6 * Rate];

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            if (offset == 2 * 2 * Rate)
            {
                scene.Location = muffled;
            }

            if (offset == secondAt)
            {
                scene.Location = AcousticLocations.MediumRoom;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        //Assert
        ShouldChangeSmoothly(SpatialSignals.Channel(output, 0));
    }

    [Fact]
    public void changing_into_a_much_larger_room_does_not_click()
    {
        //Arrange - two low tones 3 m away in a small room; at 2 s into a cathedral, whose early
        // reflections reach much further back than the small room's - the emitter's reflection lines
        // grow, and the sound they hold must carry on through the change.
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.SmallRoom, LocationCrossfadeSeconds = 1.0 });
        scene.AddEmitter(new SpatialSignals.ArraySource(TwoLowTones(), loop: true), new SpatialEmitterOptions { Position = new Vector3(0, 0, -3f) });
        var output = new float[2 * 5 * Rate];

        //Act
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            if (offset == 2 * 2 * Rate)
            {
                scene.Location = AcousticLocations.Cathedral;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        //Assert
        ShouldChangeSmoothly(SpatialSignals.Channel(output, 0));
    }

    [Fact]
    public void any_number_of_rapid_location_changes_stays_click_free()
    {
        //Arrange - the same tones; from 2 s the scene's location changes every 60 ms through a dozen
        // locations (some twice, some with barriers), then rests. An emitter of its own location does
        // the same through the emitter's override.
        var muffled = AcousticLocations.TiledBathroom.WithDryBands(new AcousticBands(0.25f, 0.25f, 0.25f), "Muffled bathroom");
        var sequence = new[]
        {
            muffled, AcousticLocations.SmallHall, AcousticLocations.Cathedral, AcousticLocations.NextRoomThroughWall,
            AcousticLocations.LivingRoom, muffled, AcousticLocations.Underwater, AcousticLocations.Stairwell,
            AcousticLocations.SmallHall, AcousticLocations.ThroughClosedDoor, AcousticLocations.LargeCave, AcousticLocations.LivingRoom,
        };
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LivingRoom, LocationCrossfadeSeconds = 1.0 });
        scene.AddEmitter(new SpatialSignals.ArraySource(TwoLowTones(), loop: true), new SpatialEmitterOptions { Position = new Vector3(0, 0, -3f) });
        var own = scene.AddEmitter(new SpatialSignals.ArraySource(TwoLowTones(), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(2f, 0, -2f), Location = AcousticLocations.LivingRoom });
        var output = new float[2 * 7 * Rate];

        //Act
        var changes = 0;
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            var frame = offset / 2;
            if (frame >= 2 * Rate && changes < sequence.Length && (frame - 2 * Rate) % (6 * 480) == 0)
            {
                scene.Location = sequence[changes];
                own.Location = sequence[sequence.Length - 1 - changes];
                changes++;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        //Assert - every change was taken, nothing clicked, and the emitters hold no more than their fixed
        // pool of fading locations.
        changes.Should().Be(sequence.Length);
        ShouldChangeSmoothly(SpatialSignals.Channel(output, 0), levelStepDb: 3.0);
        scene.Emitters[0].ActiveLocationCount.Should().Be(1);
        own.ActiveLocationCount.Should().Be(1);
    }

    [Fact]
    public void an_uninterrupted_location_change_still_renders_its_pinned_values()
    {
        //Arrange + Act - a busy scene: the scene's location changes at 0.5 s, one emitter's own at 2 s
        // (into a barrier location) and another's at 2.5 s (to none), each crossfade left to finish.
        var left = SpatialSignals.Channel(RenderPinnedChanges(), 0);

        //Assert - the values recorded before fades in progress were carried over (that rework left a
        // single, uninterrupted change bit-identical on the machine that recorded them). The total is
        // fenced RELATIVELY, not against PinnedRender.SumTolerance: this is the one pinned render long
        // enough, and offset enough, for one-ulp differences to accumulate rather than cancel. See
        // PinnedRender.ShouldStillSumTo.
        CodeBrix.Audio.Tests.Synth.PinnedRender.ShouldStillRender(left, 4801, PinnedChangeValues);
        CodeBrix.Audio.Tests.Synth.PinnedRender.ShouldStillSumTo(left, PinnedChangeSum);
    }

    private static readonly double[] PinnedChangeValues =
    {
        1.7425871192244813E-05d, -0.2672397792339325d, -0.5979320406913757d, 0.26991862058639526d, -0.2040722817182541d,
        0.13513965904712677d, -0.4487694203853607d, 0.5129789113998413d, 0.11746414005756378d, -0.24461707472801208d,
        -0.15223143994808197d, 0.4078142046928406d, -0.5030989646911621d, 0.032741203904151917d, 0.7978742718696594d,
        0.4795660674571991d, -0.3150066137313843d, 0.2297362983226776d, 0.16264751553535461d, -0.5215091705322266d,
        -0.4044594168663025d, -0.14187267422676086d, -0.48632121086120605d, 0.3270905315876007d, -0.23046566545963287d,
        0.2658633589744568d, -0.39654427766799927d, 0.13968442380428314d, -0.9552874565124512d, 0.9267492294311523d,
        -0.46662062406539917d, 0.08404532074928284d, 0.08225318044424057d, 0.15281718969345093d, -0.219391867518425d,
    };

    // About 1.95 of room, which is 3e-5 of the 64,992 this render sums to in magnitude. Measured on
    // this render: one ulp on a single input sample moves the total by 0.044, and the libm spread
    // between two machines by 0.119, while a 0.1% gain change moves it by 4.3 and one cent of detune
    // by 45. See MAINTAINER-README, "PINNED RENDERS AND THE PLATFORM MATHS LIBRARY".
    private const double PinnedChangeSum = -3821.554937700261;

    private static float[] RenderPinnedChanges()
    {
        var scene = new SpatialScene(Rate, new SpatialSceneOptions { Location = AcousticLocations.LivingRoom, SubBlockFrames = 32 });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 1), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(3f, 2f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(440.0, 9000), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(2f, 0f, -5f) });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(5000, 2), loop: true),
            new SpatialEmitterOptions { Motion = new LinearMotion(new Vector3(-6f, 0f, -2f), Vector3.UnitX, 3f), ReverbSend = 0.5f });
        var output = new float[2 * 7 * Rate / 2];
        for (var offset = 0; offset < output.Length; offset += 2 * 480)
        {
            var frame = offset / 2;
            if (frame == Rate / 2)
            {
                scene.Location = AcousticLocations.TiledBathroom;
            }

            if (frame == 2 * Rate)
            {
                scene.Emitters[1].Location = AcousticLocations.NextRoomThroughWall;
            }

            if (frame == 5 * Rate / 2)
            {
                scene.Emitters[2].Location = AcousticLocation.None;
            }

            scene.Read(output.AsSpan(offset, 2 * 480));
        }

        return output;
    }

    // Two low tones, which every location here lets through, so the level can be followed window by window.
    private static float[] TwoLowTones()
    {
        var tones = new float[Rate];
        var a = SpatialSignals.Sine(110.0, Rate, amplitude: 0.25f);
        var b = SpatialSignals.Sine(165.0, Rate, amplitude: 0.25f);
        for (var i = 0; i < tones.Length; i++)
        {
            tones[i] = a[i] + b[i];
        }

        return tones;
    }

    // From 0.5 s on, no 20 ms RMS window steps more than the given dB from its neighbour; and no click:
    // in the high-passed signal (a second difference - the tones are some 70 dB down there) no 5 ms
    // window from 2 s on rises more than 6 dB above the loudest window of the steady state before the
    // changes (0.2 to 2 s) or after them (the last second).
    private static void ShouldChangeSmoothly(float[] left, double levelStepDb = 1.5)
    {
        var window = Rate / 50;
        for (var w = 26; w < left.Length / window; w++)
        {
            var a = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan((w - 1) * window, window)));
            var b = SpatialSignals.Db(SpatialSignals.Rms(left.AsSpan(w * window, window)));
            Math.Abs(b - a).Should().BeLessThan(levelStepDb, "window {0}", w);
        }

        var residual = new float[left.Length];
        for (var i = 2; i < left.Length; i++)
        {
            residual[i] = left[i] - 2f * left[i - 1] + left[i - 2];
        }

        var fine = Rate / 200;
        var before = double.MinValue;
        var windows = left.Length / fine;
        for (var w = 40; w < windows; w++)
        {
            if (w < 400 || w >= windows - 200)
            {
                before = Math.Max(before, SpatialSignals.Db(SpatialSignals.Rms(residual.AsSpan(w * fine, fine))));
            }
        }

        for (var w = 400; w < windows; w++)
        {
            SpatialSignals.Db(SpatialSignals.Rms(residual.AsSpan(w * fine, fine))).Should().BeLessThan(before + 6.0, "5 ms window {0}", w);
        }
    }

    // Any channel count, read in blocks of the given number of frames.
    private static float[] RenderAny(SpatialScene scene, int frames, int blockFrames)
    {
        var channels = scene.WaveFormat.Channels;
        var output = new float[frames * channels];
        var done = 0;
        while (done < frames)
        {
            var count = Math.Min(blockFrames, frames - done);
            scene.Read(output.AsSpan(done * channels, count * channels));
            done += count;
        }

        return output;
    }

    // Three emitters, moving, one with Doppler; the scene in a location.
    private static SpatialScene BusyScene(AcousticLocation location) =>
        BusyScene(new SpatialSceneOptions { Location = location, SubBlockFrames = 32 });

    private static SpatialScene BusyScene(SpatialSceneOptions options)
    {
        var scene = new SpatialScene(Rate, options);
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(7000, 1), loop: true),
            new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(3f, 2f), DopplerEnabled = true });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Sine(440.0, 9000), loop: true),
            new SpatialEmitterOptions { Position = new Vector3(2f, 0f, -5f) });
        scene.AddEmitter(new SpatialSignals.ArraySource(SpatialSignals.Noise(5000, 2), loop: true),
            new SpatialEmitterOptions { Motion = new LinearMotion(new Vector3(-6f, 0f, -2f), Vector3.UnitX, 3f), ReverbSend = 0.5f });
        return scene;
    }
}
