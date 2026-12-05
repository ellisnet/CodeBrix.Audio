using System;
using System.Text.Json;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// <see cref="AcousticLocationJsonConverter"/> with barriers: a built-in heard-from-inside location saves
/// by name; a custom location's barrier round-trips by value; a location without one writes no barrier
/// and loads without one; a saved location from before barriers existed loads unchanged; an invalid
/// saved barrier fails clearly.
/// </summary>
public class AcousticLocationJsonConverterTests
{
    [Fact]
    public void a_built_in_heard_from_inside_location_is_saved_by_name()
    {
        //Act
        var json = JsonSerializer.Serialize(AcousticLocations.InsideClosedCar);
        var loaded = JsonSerializer.Deserialize<AcousticLocation>(json);

        //Assert
        json.Should().Be("\"Inside a closed car\"");
        loaded.Should().BeSameAs(AcousticLocations.InsideClosedCar);
    }

    [Fact]
    public void a_custom_locations_barrier_round_trips_by_value()
    {
        //Arrange
        var barrier = new AcousticBarrier(420f, AcousticBarrierSlope.DecibelsPerOctave18, 13.5f, 95f, 1.25f, 3.5f);
        var custom = AcousticLocations.LivingRoom.WithBarrier(barrier, "Lounge next door " + Guid.NewGuid());

        //Act
        var json = JsonSerializer.Serialize(custom);
        var loaded = JsonSerializer.Deserialize<AcousticLocation>(json);

        //Assert
        json.Should().Contain("\"barrier\"").And.Contain("\"slopeDecibelsPerOctave\":18");
        loaded.Name.Should().Be(custom.Name);
        loaded.Barrier.Should().Be(barrier);
        loaded.DecayTimes.Should().Be(custom.DecayTimes);
    }

    [Fact]
    public void every_built_in_barrier_round_trips_by_value()
    {
        foreach (var location in AcousticLocations.HeardFromInside)
        {
            //Arrange - a copy under another name is saved by value.
            var copy = location.WithName(location.Name + " (copy)");

            //Act
            var loaded = JsonSerializer.Deserialize<AcousticLocation>(JsonSerializer.Serialize(copy));

            //Assert
            loaded.Barrier.Should().Be(location.Barrier, location.Name);
        }
    }

    [Fact]
    public void a_location_without_a_barrier_writes_none_and_loads_without_one()
    {
        //Arrange
        var custom = AcousticLocations.Church.WithName("Chapel " + Guid.NewGuid());

        //Act
        var json = JsonSerializer.Serialize(custom);
        var loaded = JsonSerializer.Deserialize<AcousticLocation>(json);

        //Assert
        json.Should().NotContain("barrier");
        loaded.Barrier.Should().BeNull();
    }

    [Fact]
    public void a_location_saved_before_barriers_existed_loads_unchanged()
    {
        //Arrange - a by-value location as it was written before this property existed.
        const string json = "{\"name\":\"Old room\",\"preDelaySeconds\":0.02,\"decayTimes\":{\"low\":1.2,\"mid\":1,\"high\":0.7}," +
            "\"wetLevel\":0.4,\"dryBands\":{\"low\":1,\"mid\":1,\"high\":1},\"speedOfSound\":343}";

        //Act
        var loaded = JsonSerializer.Deserialize<AcousticLocation>(json);

        //Assert
        loaded.Name.Should().Be("Old room");
        loaded.Barrier.Should().BeNull();
        loaded.WetLevel.Should().Be(0.4f);
        loaded.DecayTimes.Should().Be(new AcousticBands(1.2f, 1f, 0.7f));
    }

    [Fact]
    public void an_invalid_saved_barrier_fails_clearly()
    {
        //Arrange - a slope that is not 6, 12, 18 or 24.
        const string json = "{\"name\":\"Odd\",\"barrier\":{\"cutoffHz\":500,\"slopeDecibelsPerOctave\":9}}";

        //Act + Assert
        FluentActions.Invoking(() => JsonSerializer.Deserialize<AcousticLocation>(json))
            .Should().Throw<JsonException>().WithMessage("*Odd*");
    }
}
