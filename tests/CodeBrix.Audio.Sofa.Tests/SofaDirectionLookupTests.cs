using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CodeBrix.Audio.Sofa.Tests.Fixtures;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Audio.Sofa.Tests;

public class SofaDirectionLookupTests
{
    // ------------------------------------------------------------------ grids

    private static SofaCartesianCoordinate At(double azimuth, double elevation, double radius = 1.5)
        => SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(azimuth, elevation, radius));

    /// <summary>A regular grid: elevation rings every 10 degrees from <paramref name="lowest"/> to 80, 10-degree azimuth steps, plus the top pole.</summary>
    private static SofaCartesianCoordinate[] Grid(double lowest, double radius = 1.5, bool bottomPole = false)
    {
        List<SofaCartesianCoordinate> points = new List<SofaCartesianCoordinate>();
        for (double elevation = lowest; elevation <= 80; elevation += 10)
        {
            for (double azimuth = 0; azimuth < 360; azimuth += 10)
            {
                points.Add(At(azimuth, elevation, radius));
            }
        }
        points.Add(At(0, 90, radius));
        if (bottomPole)
        {
            points.Add(At(0, -90, radius));
        }
        return points.ToArray();
    }

    private static SofaCartesianCoordinate[] FullSphere() => Grid(-80, bottomPole: true);

    private static SofaCartesianCoordinate[] Ring() => Enumerable.Range(0, 72).Select(i => At(i * 5.0, 0)).ToArray();

    private static Vector3 World(double azimuth, double elevation) => SofaCoordinates.ToWorld(new SofaSphericalCoordinate(azimuth, elevation, 1));

    private static IEnumerable<Vector3> RandomDirections(int count, int seed)
    {
        Random random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            Vector3 v;
            do
            {
                v = new Vector3((float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1), (float)(random.NextDouble() * 2 - 1));
            }
            while (v.LengthSquared() < 0.01f || v.LengthSquared() > 1f);
            yield return Vector3.Normalize(v);
        }
    }

    private static Vector3 WorldOf(SofaCartesianCoordinate p) => Vector3.Normalize(SofaCoordinates.ToWorld(p));

    private static (int[] Indices, float[] Weights) Weights(SofaDirectionLookup lookup, Vector3 direction, double? distance = null)
    {
        int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        int count = distance.HasValue ? lookup.Interpolate(direction, distance.Value, indices, weights) : lookup.Interpolate(direction, indices, weights);
        return (indices.Take(count).ToArray(), weights.Take(count).ToArray());
    }

    // ------------------------------------------------------------------ full sphere

    [Fact]
    public void FindNearest_returns_each_measurement_for_its_own_direction()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = FullSphere();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        int[] found = grid.Select(p => lookup.FindNearest(WorldOf(p))).ToArray();

        //Assert
        found.Should().Equal(Enumerable.Range(0, grid.Length));
    }

    [Fact]
    public void FindNearest_agrees_with_a_brute_force_search()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = Grid(-40);
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        foreach (Vector3 q in RandomDirections(3000, 1))
        {
            int found = lookup.FindNearest(q);
            float best = grid.Max(p => Vector3.Dot(WorldOf(p), q));

            //Assert
            Vector3.Dot(WorldOf(grid[found]), q).Should().BeGreaterThanOrEqualTo(best - 1e-6f);
        }
    }

    [Fact]
    public void Interpolate_gives_weight_one_at_a_measured_direction()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = FullSphere();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        (int[] indices, float[] weights) = Weights(lookup, WorldOf(grid[100]));

        //Assert
        indices[0].Should().Be(100);
        weights[0].Should().BeApproximately(1f, 1e-6f);
    }

    [Fact]
    public void Interpolate_weights_are_non_negative_sum_to_one_and_point_at_the_query()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = FullSphere();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        foreach (Vector3 q in RandomDirections(3000, 2))
        {
            (int[] indices, float[] weights) = Weights(lookup, q);
            Vector3 blend = Vector3.Zero;
            for (int i = 0; i < indices.Length; i++)
            {
                blend += weights[i] * WorldOf(grid[indices[i]]);
            }

            //Assert
            indices.Length.Should().BeInRange(1, 3);
            weights.Should().OnlyContain(w => w >= 0f);
            weights.Sum().Should().BeApproximately(1f, 1e-5f);
            Vector3.Dot(Vector3.Normalize(blend), q).Should().BeGreaterThan(0.9995f);
        }
    }

    [Fact]
    public void Interpolate_halfway_between_two_measurements_weighs_them_equally()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(FullSphere());

        //Act
        (int[] indices, float[] weights) = Weights(lookup, World(5, 0));

        //Assert
        indices.Length.Should().Be(2);
        weights[0].Should().BeApproximately(0.5f, 1e-4f);
        weights[1].Should().BeApproximately(0.5f, 1e-4f);
    }

    [Fact]
    public void Interpolate_is_deterministic_and_allocation_free()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(Grid(-40));
        Vector3[] queries = RandomDirections(2000, 3).ToArray();
        int[] indices = new int[SofaDirectionLookup.MaxInterpolationPoints];
        float[] weights = new float[SofaDirectionLookup.MaxInterpolationPoints];
        int[] first = new int[queries.Length];
        float[] firstWeights = new float[queries.Length];
        for (int i = 0; i < queries.Length; i++)
        {
            lookup.Interpolate(queries[i], indices, weights);
            first[i] = indices[0];
            firstWeights[i] = weights[0];
        }
        bool same = true;

        //Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < queries.Length; i++)
        {
            lookup.Interpolate(queries[i], 1.5, indices, weights);
            same &= indices[0] == first[i] && weights[0] == firstWeights[i];
            lookup.FindNearest(queries[i]);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        //Assert
        allocated.Should().Be(0);
        same.Should().BeTrue();
    }

    // ------------------------------------------------------------------ incomplete grids

    [Fact]
    public void Interpolate_below_the_lowest_measured_elevation_clamps_to_the_edge()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = Grid(-40);
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        foreach ((double azimuth, double elevation) in new[] { (0.0, -90.0), (33.0, -70.0), (200.0, -50.0), (95.0, -41.0) })
        {
            (int[] indices, float[] weights) = Weights(lookup, World(azimuth, elevation));

            //Assert
            indices.Length.Should().BeInRange(1, 2);
            weights.Sum().Should().BeApproximately(1f, 1e-5f);
            foreach (int index in indices)
            {
                SofaCoordinates.ToSpherical(grid[index]).Elevation.Should().BeApproximately(-40, 1e-9);
            }
        }
    }

    [Fact]
    public void Interpolate_below_the_grid_keeps_the_azimuth()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = Grid(-40);
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        (int[] indices, float[] weights) = Weights(lookup, World(125, -65));

        //Assert
        indices.Select(i => Math.Round(SofaCoordinates.ToSpherical(grid[i]).Azimuth, 6)).OrderBy(a => a).Should().Equal(120.0, 130.0);
        weights[0].Should().BeApproximately(0.5f, 0.02f);
    }

    [Fact]
    public void Interpolate_on_a_horizontal_ring_blends_the_two_neighbours()
    {
        //Arrange
        SofaCartesianCoordinate[] ring = Ring();
        SofaDirectionLookup lookup = new SofaDirectionLookup(ring);

        //Act
        (int[] indices, float[] weights) = Weights(lookup, World(91, 0));
        (int[] upIndices, float[] upWeights) = Weights(lookup, World(91, 60));

        //Assert
        indices.Should().Equal(18, 19);
        weights[0].Should().BeApproximately(0.8f, 1e-4f);
        weights[1].Should().BeApproximately(0.2f, 1e-4f);
        upIndices.Should().Equal(18, 19);
        upWeights[0].Should().BeApproximately(0.8f, 1e-4f);
    }

    [Fact]
    public void FindNearest_on_a_ring_wraps_around_zero()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(Ring());

        //Act
        int near359 = lookup.FindNearest(World(359, 10));
        int near357 = lookup.FindNearest(World(356.5, -5));

        //Assert
        near359.Should().Be(0);
        near357.Should().Be(71);
    }

    [Fact]
    public void Interpolate_on_a_frontal_arc_clamps_outside_the_arc()
    {
        //Arrange
        SofaCartesianCoordinate[] arc = Enumerable.Range(0, 19).Select(i => At(-90 + i * 10.0, 0)).ToArray();
        SofaDirectionLookup lookup = new SofaDirectionLookup(arc);

        //Act
        (int[] behind, float[] behindWeights) = Weights(lookup, World(170, 0));
        (int[] front, float[] frontWeights) = Weights(lookup, World(5, 0));

        //Assert
        behind.Should().Equal(18);
        behindWeights[0].Should().Be(1f);
        front.Length.Should().Be(2);
        frontWeights.Sum().Should().BeApproximately(1f, 1e-6f);
    }

    [Fact]
    public void FindNearest_with_two_directions_picks_the_closer()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(new[] { At(90, 0), At(270, 0) });

        //Act
        int left = lookup.FindNearest(World(60, 30));
        (int[] indices, float[] weights) = Weights(lookup, World(250, 0));

        //Assert
        left.Should().Be(0);
        indices.Should().Equal(1);
        weights[0].Should().Be(1f);
    }

    [Fact]
    public void FindNearest_merges_coincident_directions()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = FullSphere().Concat(new[] { At(45, 90), At(90, 90) }).ToArray();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        int up = lookup.FindNearest(World(0, 90));

        //Assert
        SofaCoordinates.ToSpherical(grid[up]).Elevation.Should().BeApproximately(90, 1e-9);
    }

    // ------------------------------------------------------------------ several distances

    [Fact]
    public void Shells_are_found_per_distance()
    {
        //Arrange
        SofaCartesianCoordinate[] grid = Grid(-40, 0.5).Concat(Grid(-40, 2.0)).Concat(Grid(-40, 1.0).Take(100)).ToArray();

        //Act
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Assert
        lookup.ShellCount.Should().Be(3);
        lookup.GetShellRadius(0).Should().BeApproximately(0.5, 1e-9);
        lookup.GetShellRadius(1).Should().BeApproximately(1.0, 1e-9);
        lookup.GetShellRadius(2).Should().BeApproximately(2.0, 1e-9);
        lookup.GetShellMeasurementCount(1).Should().Be(100);
        lookup.PrimaryShell.Should().Be(0);
    }

    [Fact]
    public void FindNearest_with_a_distance_uses_the_nearest_shell()
    {
        //Arrange
        SofaCartesianCoordinate[] near = Grid(-40, 0.5);
        SofaCartesianCoordinate[] grid = near.Concat(Grid(-40, 2.0)).ToArray();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        int close = lookup.FindNearest(World(30, 20), 0.6);
        int far = lookup.FindNearest(World(30, 20), 1.9);

        //Assert
        grid[close].Length.Should().BeApproximately(0.5, 1e-9);
        grid[far].Length.Should().BeApproximately(2.0, 1e-9);
        far.Should().Be(close + near.Length);
    }

    [Fact]
    public void Interpolate_with_a_distance_blends_the_two_shells_around_it()
    {
        //Arrange
        SofaCartesianCoordinate[] near = Grid(-40, 0.5);
        SofaCartesianCoordinate[] grid = near.Concat(Grid(-40, 2.0)).ToArray();
        SofaDirectionLookup lookup = new SofaDirectionLookup(grid);

        //Act
        (int[] indices, float[] weights) = Weights(lookup, World(25, 15), 1.25);
        (int[] inside, float[] insideWeights) = Weights(lookup, World(25, 15), 0.2);

        //Assert
        indices.Length.Should().BeInRange(2, 6);
        weights.Sum().Should().BeApproximately(1f, 1e-5f);
        indices.Where(i => i < near.Length).Sum(i => weights[Array.IndexOf(indices, i)]).Should().BeApproximately(0.5f, 1e-5f);
        inside.Should().OnlyContain(i => i < near.Length);
        insideWeights.Sum().Should().BeApproximately(1f, 1e-5f);
    }

    // ------------------------------------------------------------------ arguments and files

    [Fact]
    public void Interpolate_requires_room_for_six_pairs()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(Ring());

        //Act
        Action call = () => lookup.Interpolate(Vector3.UnitX, new int[3], new float[3]);

        //Assert
        call.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void FindNearest_treats_a_zero_direction_as_straight_ahead()
        => new SofaDirectionLookup(Ring()).FindNearest(Vector3.Zero).Should().Be(0);

    [Fact]
    public void FindNearest_accepts_sofa_spherical_directions()
    {
        //Arrange
        SofaDirectionLookup lookup = new SofaDirectionLookup(Ring());

        //Act
        int index = lookup.FindNearest(new SofaSphericalCoordinate(-89, 0, 0));

        //Assert
        index.Should().Be(54);
    }

    [Fact]
    public void CreateDirectionLookup_builds_over_the_file_measurements()
    {
        //Arrange
        SofaFile file = new SofaFixture().Open();

        //Act
        SofaDirectionLookup lookup = file.CreateDirectionLookup();

        //Assert
        lookup.MeasurementCount.Should().Be(file.MeasurementCount);
        for (int m = 0; m < file.MeasurementCount; m++)
        {
            lookup.FindNearest(file.GetSourceWorldDirection(m)).Should().Be(m);
        }
    }

    [Fact]
    public void Constructor_rejects_sources_all_at_the_listener()
    {
        //Act
        Action build = () => new SofaDirectionLookup(new[] { new SofaCartesianCoordinate(0, 0, 0) });

        //Assert
        build.Should().Throw<SofaFormatException>();
    }
}
