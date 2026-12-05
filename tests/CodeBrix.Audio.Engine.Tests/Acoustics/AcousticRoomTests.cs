using System;
using System.Linq;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// <see cref="AcousticRoom"/>: the classical room maths - Sabine and Eyring per band, mean free path,
/// critical distance, axial modes - checked against the formulas worked by hand.
/// </summary>
public class AcousticRoomTests
{
    private static readonly AcousticMaterial A10 = new("ten percent", new AcousticBands(0.1f, 0.2f, 0.4f), 0.1f);
    private static readonly AcousticBands NoAir = AcousticBands.Zero;

    [Fact]
    public void volume_area_and_mean_free_path_follow_the_box()
    {
        //Arrange
        var room = new AcousticRoom(4f, 3f, 5f, AcousticSurfaces.All(A10), NoAir);

        //Act + Assert
        room.Volume.Should().BeApproximately(60f, 1e-4f);
        room.SurfaceArea.Should().BeApproximately(2f * (12f + 20f + 15f), 1e-4f);
        room.MeanFreePath.Should().BeApproximately(4f * 60f / 94f, 1e-5f);
    }

    [Fact]
    public void sabine_matches_the_formula_per_band()
    {
        //Arrange - 0.161 V / (S a), no air.
        var room = new AcousticRoom(4f, 3f, 5f, AcousticSurfaces.All(A10), NoAir);

        //Act
        var t = room.ComputeDecayTimes(DecayFormula.Sabine);

        //Assert
        t.Low.Should().BeApproximately(0.161f * 60f / (94f * 0.1f), 1e-4f);
        t.Mid.Should().BeApproximately(0.161f * 60f / (94f * 0.2f), 1e-4f);
        t.High.Should().BeApproximately(0.161f * 60f / (94f * 0.4f), 1e-4f);
    }

    [Fact]
    public void eyring_matches_the_formula_and_is_shorter_than_sabine()
    {
        //Arrange - 0.161 V / (-S ln(1 - a)), no air.
        var room = new AcousticRoom(4f, 3f, 5f, AcousticSurfaces.All(A10), NoAir);

        //Act
        var eyring = room.ComputeDecayTimes(DecayFormula.Eyring);
        var sabine = room.ComputeDecayTimes(DecayFormula.Sabine);

        //Assert
        eyring.Mid.Should().BeApproximately((float)(0.161 * 60 / (-94 * Math.Log(1 - 0.2))), 1e-4f);
        eyring.High.Should().BeApproximately((float)(0.161 * 60 / (-94 * Math.Log(1 - 0.4))), 1e-4f);
        eyring.Mid.Should().BeLessThan(sabine.Mid);
        eyring.High.Should().BeLessThan(sabine.High);
    }

    [Fact]
    public void mixed_surfaces_weight_absorption_by_area_and_air_adds_4mV()
    {
        //Arrange - floor (20 m2) absorbs 0.5 in the mid band, everything else 0.02; air m = 0.01.
        var floor = new AcousticMaterial("floor", new AcousticBands(0.5f, 0.5f, 0.5f), 0f);
        var hard = new AcousticMaterial("hard", new AcousticBands(0.02f, 0.02f, 0.02f), 0f);
        var room = new AcousticRoom(4f, 3f, 5f, new AcousticSurfaces(floor, hard, hard), new AcousticBands(0.01f, 0.01f, 0.01f));
        var area = 20f * 0.5f + 74f * 0.02f;

        //Act
        var t = room.ComputeDecayTimes(DecayFormula.Sabine);

        //Assert
        room.AbsorptionArea.Mid.Should().BeApproximately(area, 1e-4f);
        room.MeanAbsorption.Mid.Should().BeApproximately(area / 94f, 1e-5f);
        t.Mid.Should().BeApproximately(0.161f * 60f / (area + 4f * 0.01f * 60f), 1e-4f);
    }

    [Fact]
    public void a_room_that_absorbs_everything_has_no_eyring_decay()
    {
        //Arrange
        var room = new AcousticRoom(10f, 10f, 10f, AcousticSurfaces.All(AcousticMaterial.OpenAir));

        //Act
        var t = room.ComputeDecayTimes(DecayFormula.Eyring);

        //Assert
        t.Mid.Should().Be(0f);
    }

    [Fact]
    public void critical_distance_follows_volume_and_decay()
    {
        //Arrange
        var room = new AcousticRoom(10f, 5f, 20f, AcousticSurfaces.All(A10));

        //Act
        var d = room.CriticalDistance(2f);

        //Assert
        d.Should().BeApproximately(0.057f * MathF.Sqrt(1000f / 2f), 1e-4f);
        room.CriticalDistance(0f).Should().Be(float.PositiveInfinity);
    }

    [Fact]
    public void axial_modes_are_n_c_over_2L_in_order_and_skip_open_sides()
    {
        //Arrange - open ceiling: no height modes.
        var room = new AcousticRoom(3.43f, 2f, 6.86f, new AcousticSurfaces(A10, AcousticMaterial.OpenAir, A10));

        //Act
        var modes = room.AxialModeFrequencies(120f);

        //Assert - width 3.43 m: 50, 100 Hz; depth 6.86 m: 25, 50, 75, 100 Hz.
        modes.Should().Equal(new[] { 25f, 50f, 50f, 75f, 100f, 100f }, (a, b) => Math.Abs(a - b) < 0.01f);
    }

    [Fact]
    public void dimensions_and_air_are_checked()
    {
        //Act + Assert
        FluentActions.Invoking(() => new AcousticRoom(0f, 3f, 3f, AcousticSurfaces.All(A10))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new AcousticRoom(3f, 3f, 3f, null)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new AcousticRoom(3f, 3f, 3f, AcousticSurfaces.All(A10), new AcousticBands(-1f, 0f, 0f)))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void every_built_in_material_is_in_range_and_named_uniquely()
    {
        //Act
        var names = AcousticMaterial.BuiltIn.Select(m => m.Name).ToArray();

        //Assert
        names.Should().OnlyHaveUniqueItems();
        AcousticMaterial.BuiltIn.Should().HaveCount(20);
        foreach (var m in AcousticMaterial.BuiltIn)
        {
            m.Absorption.Min.Should().BeGreaterThanOrEqualTo(0f);
            m.Absorption.Max.Should().BeLessThanOrEqualTo(1f);
            m.SpecularReflection.Max.Should().BeLessThanOrEqualTo(1f);
        }
    }

    [Fact]
    public void a_custom_material_checks_its_coefficients()
    {
        //Act + Assert
        new AcousticMaterial("velvet", new AcousticBands(0.1f, 0.5f, 0.7f), 0.3f).SpecularReflection.Mid
            .Should().BeApproximately(MathF.Sqrt(0.5f * 0.7f), 1e-6f);
        FluentActions.Invoking(() => new AcousticMaterial("bad", new AcousticBands(0.1f, 1.5f, 0.7f), 0.3f))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new AcousticMaterial(" ", AcousticBands.Zero, 0f)).Should().Throw<ArgumentException>();
    }
}
