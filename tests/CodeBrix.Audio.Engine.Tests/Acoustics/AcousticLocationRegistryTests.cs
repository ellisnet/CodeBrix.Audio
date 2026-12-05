using System;
using System.Linq;
using System.Threading.Tasks;
using CodeBrix.Audio.Engine.Acoustics;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests.Acoustics;

/// <summary>
/// <see cref="AcousticLocationRegistry"/>: built-ins listed and protected, custom names round-trip,
/// case-insensitivity, thread safety. Every custom name carries a Guid suffix: the registry is
/// process-wide, and tests run in parallel.
/// </summary>
public class AcousticLocationRegistryTests
{
    [Fact]
    public void every_built_in_is_listed_first_in_order()
    {
        //Act
        var names = AcousticLocationRegistry.Names;

        //Assert
        names.Take(AcousticLocations.All.Count).Should().Equal(AcousticLocations.All.Select(l => l.Name));
        names.Should().Contain(new[] { "None", "Cathedral", "Canyon", "Underwater", "Tiled bathroom", "Car interior" });
        foreach (var location in AcousticLocations.All)
        {
            AcousticLocationRegistry.Get(location.Name).Should().BeSameAs(location);
            AcousticLocationRegistry.IsBuiltIn(location.Name).Should().BeTrue();
        }
    }

    [Fact]
    public void registering_a_built_in_name_throws_whatever_the_case()
    {
        //Arrange
        var copy = AcousticLocations.Cathedral.WithName("CATHEDRAL");

        //Act + Assert
        FluentActions.Invoking(() => AcousticLocationRegistry.Register(copy))
            .Should().Throw<InvalidOperationException>().WithMessage("*built-in*");
        FluentActions.Invoking(() => AcousticLocationRegistry.Unregister("cathedral"))
            .Should().Throw<InvalidOperationException>();
        AcousticLocationRegistry.Get("Cathedral").Should().BeSameAs(AcousticLocations.Cathedral);
    }

    [Fact]
    public void the_heard_from_inside_built_ins_are_listed_and_protected()
    {
        //Arrange
        var names = AcousticLocationRegistry.Names;

        //Act + Assert
        foreach (var location in AcousticLocations.HeardFromInside)
        {
            names.Should().Contain(location.Name);
            AcousticLocationRegistry.Get(location.Name.ToUpperInvariant()).Should().BeSameAs(location);
            AcousticLocationRegistry.IsBuiltIn(location.Name).Should().BeTrue();
            var copy = location.WithBarrier(null, location.Name.ToLowerInvariant());
            FluentActions.Invoking(() => AcousticLocationRegistry.Register(copy))
                .Should().Throw<InvalidOperationException>().WithMessage("*built-in*");
            FluentActions.Invoking(() => AcousticLocationRegistry.Unregister(location.Name))
                .Should().Throw<InvalidOperationException>();
        }

        names.Should().Contain(new[] { "Next room through a wall", "Inside a closed car", "Under blankets", "In the womb", "Head under water" });
    }

    [Fact]
    public void registering_a_built_in_instance_again_is_a_no_op()
    {
        //Act + Assert
        FluentActions.Invoking(() => AcousticLocationRegistry.Register(AcousticLocations.Forest)).Should().NotThrow();
    }

    [Fact]
    public void a_custom_location_round_trips_by_name_case_insensitively()
    {
        //Arrange
        var name = "Wine cellar " + Guid.NewGuid();
        var cellar = AcousticLocations.SmallCave.WithName(name);

        //Act
        AcousticLocationRegistry.Register(cellar);
        AcousticLocationRegistry.Register(cellar);

        //Assert
        AcousticLocationRegistry.Get(name.ToUpperInvariant()).Should().BeSameAs(cellar);
        AcousticLocationRegistry.TryGet(name.ToLowerInvariant(), out var found).Should().BeTrue();
        found.Should().BeSameAs(cellar);
        AcousticLocationRegistry.IsRegistered(name).Should().BeTrue();
        AcousticLocationRegistry.IsBuiltIn(name).Should().BeFalse();
        AcousticLocationRegistry.Names.Should().Contain(name);
        AcousticLocationRegistry.Unregister(name).Should().BeTrue();
        AcousticLocationRegistry.IsRegistered(name).Should().BeFalse();
        AcousticLocationRegistry.Unregister(name).Should().BeFalse();
    }

    [Fact]
    public void a_different_location_under_a_taken_custom_name_throws()
    {
        //Arrange
        var name = "Barn " + Guid.NewGuid();
        AcousticLocationRegistry.Register(AcousticLocations.LargeRoom.WithName(name));

        //Act + Assert
        FluentActions.Invoking(() => AcousticLocationRegistry.Register(AcousticLocations.Church.WithName(name.ToUpperInvariant())))
            .Should().Throw<InvalidOperationException>().WithMessage("*different*");
        AcousticLocationRegistry.Unregister(name);
    }

    [Fact]
    public void an_unknown_name_fails_clearly()
    {
        //Act + Assert
        AcousticLocationRegistry.TryGet("No such place " + Guid.NewGuid(), out _).Should().BeFalse();
        FluentActions.Invoking(() => AcousticLocationRegistry.Get("No such place " + Guid.NewGuid()))
            .Should().Throw<InvalidOperationException>().WithMessage("*Cathedral*");
        FluentActions.Invoking(() => AcousticLocationRegistry.Get(" ")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => AcousticLocationRegistry.Register(null)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void registration_and_lookup_are_safe_from_many_threads_at_once()
    {
        //Arrange
        var suffix = Guid.NewGuid().ToString();
        var locations = Enumerable.Range(0, 200)
            .Select(i => AcousticLocations.MediumRoom.WithName($"Parallel {i} {suffix}"))
            .ToArray();

        //Act
        Parallel.For(0, locations.Length, i =>
        {
            AcousticLocationRegistry.Register(locations[i]);
            AcousticLocationRegistry.Register(locations[i]);
            _ = AcousticLocationRegistry.Names;
            _ = AcousticLocationRegistry.Get("cathedral");
            AcousticLocationRegistry.Get(locations[i].Name.ToUpperInvariant());
        });

        //Assert
        foreach (var location in locations)
        {
            AcousticLocationRegistry.Get(location.Name).Should().BeSameAs(location);
            AcousticLocationRegistry.Unregister(location.Name).Should().BeTrue();
        }
    }
}
