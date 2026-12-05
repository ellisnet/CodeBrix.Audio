using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// <see cref="AcousticLocation"/>: the three ways to describe one (direct values, a physical room, an
/// impulse response), the checks, and the derive-a-modified-copy helpers.
/// </summary>
public class AcousticLocationTests
{
    [Fact]
    public void a_location_from_a_room_uses_the_rooms_eyring_decay_and_geometry()
    {
        //Arrange
        var room = new AcousticRoom(12f, 6f, 20f, new AcousticSurfaces(AcousticMaterial.Carpet, AcousticMaterial.Plaster, AcousticMaterial.Brick));

        //Act
        var location = AcousticLocation.FromRoom("Test hall " + Guid.NewGuid(), room);
        var expected = room.ComputeDecayTimes(DecayFormula.Eyring);

        //Assert
        location.Kind.Should().Be(AcousticLocationKind.Parametric);
        location.Room.Should().BeSameAs(room);
        location.DecayTimes.Mid.Should().BeApproximately(expected.Mid, 1e-5f);
        location.DecayTimes.High.Should().BeApproximately(expected.High, 1e-5f);
        location.PreDelaySeconds.Should().BeApproximately(room.MeanFreePath / 343f, 1e-5f);
        location.RoomSize.Should().Be(new Vector3(12f, 6f, 20f));
        location.Surfaces.Should().BeSameAs(room.Surfaces);
        location.SurfaceReflection(2).Mid.Should().BeApproximately(AcousticMaterial.Carpet.SpecularReflection.Mid, 1e-6f);
    }

    [Fact]
    public void sabine_and_eyring_give_different_locations_for_an_absorbent_room()
    {
        //Arrange
        var room = new AcousticRoom(5f, 3f, 5f, AcousticSurfaces.All(AcousticMaterial.AcousticTile));

        //Act
        var sabine = AcousticLocation.FromRoom("s" + Guid.NewGuid(), room, DecayFormula.Sabine);
        var eyring = AcousticLocation.FromRoom("e" + Guid.NewGuid(), room, DecayFormula.Eyring);

        //Assert
        eyring.DecayTimes.High.Should().BeLessThan(sabine.DecayTimes.High);
    }

    [Fact]
    public void a_small_hard_room_gets_resonances_at_its_axial_modes()
    {
        //Arrange
        var room = new AcousticRoom(3.5f, 2.4f, 5.3f, AcousticSurfaces.All(AcousticMaterial.Concrete));

        //Act
        var location = AcousticLocation.FromRoom("modes " + Guid.NewGuid(), room);
        var modes = room.AxialModeFrequencies(160f).Where(f => f >= 30f).Take(4).ToArray();

        //Assert
        location.Resonances.Select(r => r.FrequencyHz).Should().Equal(modes);
        location.Resonances.Should().OnlyContain(r => r.Gain > 0f && r.Q >= 2f);
    }

    [Fact]
    public void direct_values_are_copied_and_checked()
    {
        //Arrange
        var parameters = new AcousticLocationParameters { DecayTimes = new AcousticBands(2f, 1.5f, 1f), WetLevel = 0.7f };
        parameters.Echoes.Add(new AcousticEcho(0.3f, 0.4f));

        //Act
        var location = AcousticLocation.Create("direct " + Guid.NewGuid(), parameters);
        parameters.WetLevel = 0.1f;
        parameters.Echoes.Clear();

        //Assert
        location.WetLevel.Should().Be(0.7f);
        location.Echoes.Should().HaveCount(1);
        location.RoomSize.X.Should().BeGreaterThan(0f);
        FluentActions.Invoking(() => AcousticLocation.Create("bad", new AcousticLocationParameters { DecayTimes = new AcousticBands(0f, 1f, 1f) }))
            .Should().Throw<ArgumentOutOfRangeException>().WithMessage("*DecayTimes*");
        FluentActions.Invoking(() => AcousticLocation.Create("bad", new AcousticLocationParameters { WetLevel = 3f }))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => AcousticLocation.Create("", new AcousticLocationParameters())).Should().Throw<ArgumentException>();
        var tooMany = new AcousticLocationParameters();
        for (var i = 0; i < 9; i++)
        {
            tooMany.Echoes.Add(new AcousticEcho(0.1f + i * 0.1f, 0.1f));
        }

        FluentActions.Invoking(() => AcousticLocation.Create("bad", tooMany)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void with_helpers_derive_a_modified_copy_and_leave_the_original()
    {
        //Arrange
        var cathedral = AcousticLocations.Cathedral;

        //Act
        var darker = cathedral.WithDecayScale(new AcousticBands(1f, 1f, 0.6f), "Darker cathedral " + Guid.NewGuid());
        var drier = cathedral.WithWetLevel(0.2f);

        //Assert
        darker.DecayTimes.High.Should().BeApproximately(cathedral.DecayTimes.High * 0.6f, 1e-5f);
        darker.DecayTimes.Mid.Should().Be(cathedral.DecayTimes.Mid);
        darker.Name.Should().StartWith("Darker cathedral");
        darker.Room.Should().BeSameAs(cathedral.Room);
        drier.Name.Should().Be(cathedral.Name);
        drier.WetLevel.Should().Be(0.2f);
        cathedral.WetLevel.Should().NotBe(0.2f);
        cathedral.WithEchoes(new AcousticEcho(0.5f, 0.3f)).Echoes.Should().HaveCount(1);
        cathedral.WithResonances().Resonances.Should().BeEmpty();
        cathedral.WithDryBands(new AcousticBands(1f, 0.5f, 0.1f)).DryBands.High.Should().Be(0.1f);
        cathedral.WithPositions(new Vector3(5f, 1.5f, 10f), new Vector3(5f, 1.5f, 20f)).DefaultListener.Should().Be(new Vector3(5f, 1.5f, 20f));
    }

    [Fact]
    public void an_impulse_response_makes_a_convolution_or_hybrid_location()
    {
        //Arrange
        var ir = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(1.2f, 1f, 0.5f), 48000);

        //Act
        var convolution = AcousticLocation.FromImpulseResponse("conv " + Guid.NewGuid(), ir);
        var hybrid = AcousticLocation.FromImpulseResponse("hyb " + Guid.NewGuid(), ir, 0.08f);
        var fromParametric = AcousticLocations.ConcertHall.WithImpulseResponse(ir, 0.1f, "hall with ir " + Guid.NewGuid());

        //Assert
        convolution.Kind.Should().Be(AcousticLocationKind.Convolution);
        hybrid.Kind.Should().Be(AcousticLocationKind.Hybrid);
        hybrid.HybridTransitionSeconds.Should().Be(0.08f);
        fromParametric.Kind.Should().Be(AcousticLocationKind.Hybrid);
        fromParametric.DecayTimes.Should().Be(AcousticLocations.ConcertHall.DecayTimes);
    }

    [Fact]
    public void none_is_the_dry_location()
    {
        //Act + Assert
        AcousticLocation.None.Kind.Should().Be(AcousticLocationKind.None);
        AcousticLocations.None.Should().BeSameAs(AcousticLocation.None);
        AcousticLocations.All[0].Should().BeSameAs(AcousticLocation.None);
    }

    [Fact]
    public void a_synthetic_impulse_response_is_reproducible_and_decays_as_asked()
    {
        //Arrange + Act
        var a = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(1.5f, 1f, 0.4f), 48000, stereo: true, seed: 3);
        var b = AcousticImpulseResponse.CreateSynthetic(new AcousticBands(1.5f, 1f, 0.4f), 48000, stereo: true, seed: 3);
        var measured = ReverbDecayAnalysis.DecayTimes(a.CopyChannel(0), 48000);

        //Assert
        a.CopyChannel(1).Should().Equal(b.CopyChannel(1));
        a.CopyChannel(0).Should().NotEqual(a.CopyChannel(1));
        measured.Mid.Should().BeApproximately(1f, 0.25f); // its bands are broad one-pole splits, so the mid band hears some of the longer low
        measured.High.Should().BeApproximately(0.4f, 0.08f);
    }

    [Fact]
    public void trimming_an_impulse_response_drops_its_start()
    {
        //Arrange
        var samples = Enumerable.Range(0, 1000).Select(i => 1f).ToArray();
        var ir = AcousticImpulseResponse.FromSamples(samples, 48000);

        //Act
        var trimmed = ir.TrimStart(100 / 48000.0);

        //Assert
        trimmed.Length.Should().Be(900);
        trimmed.CopyChannel(0)[0].Should().BeLessThan(0.1f);
        trimmed.CopyChannel(0)[899].Should().Be(1f);
        FluentActions.Invoking(() => AcousticImpulseResponse.FromSamples(new float[10], 48000)).Should().Throw<ArgumentException>();
    }
}
