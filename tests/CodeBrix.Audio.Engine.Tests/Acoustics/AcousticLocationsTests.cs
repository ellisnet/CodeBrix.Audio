using System;
using System.Globalization;
using System.Linq;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Dsp;
using SilverAssertions;
using Xunit;
using static CodeBrix.Audio.Engine.Tests.Acoustics.AcousticTestSignals;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// Every built-in location, checked by analysis (they cannot be listened to here): it renders, finite
/// and bounded; its tail carries its wet level; its measured decay per band is near what it asks for;
/// the smooth-tail ones show no strong isolated modal peak in their tail spectrum. The heard-from-inside
/// ones also show their barrier's cut and level in the spectrum of a broadband input through the whole
/// plain effect. The tables it prints (run with --output Detailed) are the ones in the hand-over reports.
/// </summary>
public class AcousticLocationsTests
{
    public static TheoryData<string> BuiltInNames()
    {
        var data = new TheoryData<string>();
        foreach (var location in AcousticLocations.All.Skip(1))
        {
            data.Add(location.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(BuiltInNames))]
    public void a_built_in_location_renders_bounded_and_decays_as_it_says(string name)
    {
        //Arrange
        var location = AcousticLocationRegistry.Get(name);
        var frames = (int)(Math.Min(location.DecayTimes.Max * 1.3 + 0.4, 12.0) * Rate);

        //Act - the full plain effect (early reflections and all), and the tank alone for the decay.
        var full = ImpulseResponse(location, frames, channels: 2, earlyReflections: true);
        var tankOnly = ImpulseResponse(location.With(p => { p.Echoes.Clear(); p.Resonances.Clear(); p.EarlyReflectionLevel = 0f; }), frames);
        var measured = ReverbDecayAnalysis.DecayTimes(tankOnly[0], Rate, location.LowCrossoverHz, location.HighCrossoverHz);
        var tailLevel = Db(Math.Sqrt(Energy(tankOnly[0])) / location.WetLevel);
        var peak = full.Max(channel => channel.Max(MathF.Abs));
        var noise = Render(new ReverbLocationStages(location, Rate, 2, true), Noise(2 * Rate, 1, 0.5f), 2);

        //Assert
        full.Should().OnlyContain(channel => channel.All(float.IsFinite));
        Energy(full[0]).Should().BeGreaterThan(0.0);
        peak.Should().BeLessThan(2f);
        noise.Should().OnlyContain(channel => channel.All(v => float.IsFinite(v) && MathF.Abs(v) < 4f));
        tailLevel.Should().BeInRange(-1.5, 1.5);
        measured.Low.Should().BeApproximately(location.DecayTimes.Low, location.DecayTimes.Low * Tolerance(location.DecayTimes.Low));
        measured.Mid.Should().BeApproximately(location.DecayTimes.Mid, location.DecayTimes.Mid * Tolerance(location.DecayTimes.Mid));
        measured.High.Should().BeApproximately(location.DecayTimes.High, location.DecayTimes.High * Tolerance(location.DecayTimes.High));

        TestContext.Current.TestOutputHelper?.WriteLine(Row(location, measured, tailLevel, peak, ModalPeak(tankOnly[0], location)));
    }

    [Theory]
    [InlineData("Cathedral")]
    [InlineData("Large cave")]
    [InlineData("Concert hall")]
    [InlineData("Church")]
    [InlineData("Large hall")]
    [InlineData("Arena")]
    public void a_smooth_tail_has_no_strong_isolated_modal_peak(string name)
    {
        //Arrange
        var location = AcousticLocationRegistry.Get(name).With(p => { p.Echoes.Clear(); p.EarlyReflectionLevel = 0f; });

        //Act
        var tank = ImpulseResponse(location, (int)(1.6 * Rate));
        var peakAboveMedian = ModalPeak(tank[0], location);

        //Assert - decaying noise peaks about 11 dB above its local median over this many bins by
        // chance; a ringing mode stands far higher.
        peakAboveMedian.Should().BeLessThan(16.0);
    }

    [Fact]
    public void the_underwater_location_muffles_the_direct_sound_and_suggests_waters_speed_of_sound()
    {
        //Act
        var underwater = AcousticLocations.Underwater;

        //Assert
        underwater.DryBands.High.Should().BeLessThan(0.1f);
        underwater.DryBands.Mid.Should().BeLessThan(0.5f);
        underwater.SpeedOfSound.Should().BeInRange(1400f, 1550f);
    }

    [Fact]
    public void the_echoing_locations_have_echoes_and_the_rooms_do_not()
    {
        //Assert
        AcousticLocations.Canyon.Echoes.Should().NotBeEmpty();
        AcousticLocations.LargeCave.Echoes.Should().NotBeEmpty();
        AcousticLocations.Cathedral.Echoes.Should().BeEmpty();
        AcousticLocations.Canyon.Echoes[0].DelaySeconds.Should().BeApproximately(2f * 40f / 343f, 0.002f);
    }

    public static TheoryData<string> HeardFromInsideNames()
    {
        var data = new TheoryData<string>();
        foreach (var location in AcousticLocations.HeardFromInside)
        {
            data.Add(location.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(HeardFromInsideNames))]
    public void a_heard_from_inside_location_cuts_a_broadband_sound_as_its_barrier_says(string name)
    {
        //Arrange - white noise (every band at the same level) through the whole plain effect - barrier,
        // direct sound, early reflections, tail - and through the same space without the barrier.
        var location = AcousticLocationRegistry.Get(name);
        var barrier = location.Barrier!.Value;
        var input = Noise(4 * Rate, 21);
        float[] Through(AcousticLocation l)
        {
            var output = (float[])input.Clone();
            var processor = new AcousticLocationProcessor(Rate, 1);
            processor.SetLocation(l);
            processor.Process(output, 1);
            return output.AsSpan(Rate).ToArray(); // the steady part
        }

        //Act
        var walled = Through(location);
        var open = Through(location.WithBarrier(null));
        var reference = input.AsSpan(Rate).ToArray();
        double BarrierGain(double hz) => ThirdOctaveDb(walled, hz) - ThirdOctaveDb(open, hz);
        double TotalGain(double hz) => ThirdOctaveDb(walled, hz) - ThirdOctaveDb(reference, hz);
        var tankOnly = ImpulseResponse(location.With(p => { p.Echoes.Clear(); p.Resonances.Clear(); p.EarlyReflectionLevel = 0f; }),
            (int)((location.DecayTimes.Max * 1.3 + 0.4) * Rate));
        var measured = ReverbDecayAnalysis.DecayTimes(tankOnly[0], Rate, location.LowCrossoverHz, location.HighCrossoverHz);

        //Assert - finite and bounded; and what the barrier takes away - the walled output's spectrum over
        // the open one's, so the space's own colour cancels - is the barrier's design response (cutoff,
        // slope, drop and panel resonance) within 2 dB, from a quarter of the cutoff to four times it,
        // wherever that is above -60 dB.
        walled.Should().OnlyContain(v => float.IsFinite(v));
        walled.Max(MathF.Abs).Should().BeLessThan(2f);
        foreach (var ratio in new[] { 0.25, 0.5, 1.0, 2.0, 4.0 })
        {
            var hz = barrier.CutoffHz * ratio;
            var design = Db(AcousticBarrierFilter.DesignMagnitude(barrier, hz, Rate));
            if (hz < 40.0 || hz > 16000.0 || design < -60.0)
            {
                continue;
            }

            BarrierGain(hz).Should().BeApproximately(design, 2.0, "at {0} Hz", hz);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(HeardRow(location, barrier, measured, BarrierGain, TotalGain));
    }

    [Fact]
    public void the_heard_from_inside_locations_come_last_in_all_each_with_a_barrier()
    {
        //Assert - the first 28 are as they were (no barrier), the sixteen follow.
        AcousticLocations.All.Count.Should().Be(28 + 16);
        AcousticLocations.HeardFromInside.Count.Should().Be(16);
        AcousticLocations.All.Skip(28).Should().Equal(AcousticLocations.HeardFromInside);
        AcousticLocations.All.Take(28).Should().OnlyContain(l => l.Barrier == null);
        AcousticLocations.HeardFromInside.Should().OnlyContain(l => l.Barrier != null);
        AcousticLocations.CarInterior.Barrier.Should().BeNull();
        AcousticLocations.Underwater.Barrier.Should().BeNull();
    }

    [Fact]
    public void heavier_barriers_cut_more_than_light_ones()
    {
        //Assert - the mass-law ordering the values were chosen by.
        var slab = AcousticLocations.NeighboursThroughCeiling.Barrier!.Value;
        var wall = AcousticLocations.NextRoomThroughWall.Barrier!.Value;
        var door = AcousticLocations.ThroughClosedDoor.Barrier!.Value;
        var tent = AcousticLocations.InsideTent.Barrier!.Value;
        slab.CutoffHz.Should().BeLessThan(wall.CutoffHz);
        wall.CutoffHz.Should().BeLessThan(door.CutoffHz);
        door.CutoffHz.Should().BeLessThan(tent.CutoffHz);
        slab.LevelDropDecibels.Should().BeGreaterThan(wall.LevelDropDecibels);
        wall.LevelDropDecibels.Should().BeGreaterThan(door.LevelDropDecibels);
        door.LevelDropDecibels.Should().BeGreaterThan(tent.LevelDropDecibels);
        ((int)slab.Slope).Should().BeGreaterThan((int)tent.Slope);
    }

    [Fact]
    public void every_built_in_is_defined_physically()
    {
        //Assert
        foreach (var location in AcousticLocations.All.Skip(1))
        {
            location.Room.Should().NotBeNull("{0} is defined from a room", location.Name);
            location.Kind.Should().Be(AcousticLocationKind.Parametric);
        }
    }

    // Short decays are measured on few passes round the tank and less precisely.
    private static float Tolerance(float seconds) => seconds < 0.6f ? 0.25f : 0.15f;

    // The tallest peak of the tail's power spectrum (200 Hz to 6 kHz) above the median of the third of
    // an octave round it, dB.
    private static double ModalPeak(float[] response, AcousticLocation location)
    {
        const int size = 32768;
        var start = (int)(Math.Min(0.25, location.DecayTimes.Mid * 0.1) * Rate);
        if (start + size > response.Length)
        {
            start = Math.Max(0, response.Length - size);
        }

        var frame = new float[size];
        Array.Copy(response, start, frame, 0, Math.Min(size, response.Length - start));
        var spectrum = new FloatComplex[size / 2 + 1];
        new RealFft(size).Forward(frame, spectrum);
        var power = spectrum.Select(c => (double)c.X * c.X + (double)c.Y * c.Y).ToArray();
        var binHz = (double)Rate / size;
        var worst = 0.0;
        for (var k = (int)(200 / binHz); k < (int)(6000 / binHz); k++)
        {
            var lo = (int)(k / 1.12);
            var hi = (int)(k * 1.12);
            var neighbourhood = power.Skip(lo).Take(hi - lo + 1).OrderBy(p => p).ToArray();
            var median = neighbourhood[neighbourhood.Length / 2];
            worst = Math.Max(worst, 10.0 * Math.Log10(power[k] / Math.Max(median, 1e-30)));
        }

        return worst;
    }

    private static string HeardRow(AcousticLocation l, AcousticBarrier b, AcousticBands measured, Func<double, double> barrierGain, Func<double, double> totalGain)
    {
        string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        string G(Func<double, double> gain) => string.Join(" ",
            new[] { 63.0, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0 }.Select(hz => gain(hz).ToString("+0;-0;0", CultureInfo.InvariantCulture)));
        var resonance = b.HasPanelResonance ? $"{b.PanelResonanceHz:0} Hz Q {b.PanelResonanceQ:0.0#} +{b.PanelResonanceGainDecibels:0.#} dB" : "-";
        return $"| {l.Name} | {b.CutoffHz:0} Hz {b.SlopeDecibelsPerOctave} dB/oct -{b.LevelDropDecibels:0.#} dB | {resonance} | " +
            $"{F(l.DecayTimes.Low)} {F(l.DecayTimes.Mid)} {F(l.DecayTimes.High)} | {F(measured.Low)} {F(measured.Mid)} {F(measured.High)} | " +
            $"{G(barrierGain)} | {G(totalGain)} |";
    }

    private static string Row(AcousticLocation l, AcousticBands measured, double tailLevel, float peak, double modal)
    {
        var room = l.Room!;
        string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        return $"| {l.Name} | {room.Width:0.#} x {room.Height:0.#} x {room.Depth:0.#} | " +
            $"{room.Surfaces.Floor.Name} / {room.Surfaces.Ceiling.Name} / {room.Surfaces.Left.Name}, {room.Surfaces.Front.Name}, {room.Surfaces.Back.Name} | " +
            $"{F(l.DecayTimes.Low)} {F(l.DecayTimes.Mid)} {F(l.DecayTimes.High)} | {F(measured.Low)} {F(measured.Mid)} {F(measured.High)} | " +
            $"pre {l.PreDelaySeconds * 1000:0} ms | wet {F(l.WetLevel)} ({tailLevel:+0.0;-0.0;0.0} dB) | peak {peak:0.000} | modal {modal:0.0} dB | " +
            $"echoes {l.Echoes.Count} | modes {l.Resonances.Count} |";
    }
}
