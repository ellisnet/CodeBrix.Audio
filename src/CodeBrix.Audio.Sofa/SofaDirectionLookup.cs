using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using CodeBrix.Audio.Sofa.Internal.Geometry;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// Finds, for any listener-relative direction, the nearest measurement of a SOFA file and the
/// interpolation weights over the measurements around it.
/// </summary>
/// <remarks>
/// <para>Built once (it triangulates the measurement directions: the spherical Delaunay
/// triangulation of each distance shell), then every query is deterministic, allocation-free and
/// cheap enough to run per audio sub-block for many sources. Instances are immutable and may be
/// queried from several threads at once.</para>
/// <para>Measurements at different distances form separate shells. Queries without a distance
/// use the <see cref="PrimaryShell"/> (the shell with the most measurements); queries with a
/// distance use the nearest shell for <c>FindNearest</c> and blend the two shells around the
/// distance for <c>Interpolate</c> (so up to <see cref="MaxInterpolationPoints"/> weights).</para>
/// <para>Incomplete grids behave sensibly: a direction outside the measured region (for example
/// below the lowest measured elevation) is clamped to the nearest edge of the region and
/// interpolated along that edge; a single horizontal ring interpolates between its two
/// neighbouring directions; one or two directions give the nearest one.</para>
/// <para>Interpolation weights are non-negative and sum to 1; they are written largest first.</para>
/// </remarks>
public sealed class SofaDirectionLookup
{
    /// <summary>The most (measurement, weight) pairs one interpolation query writes: three per shell, two shells.</summary>
    public const int MaxInterpolationPoints = 6;

    private readonly DirectionShell[] _shells;

    /// <summary>Builds the lookup over the listener-relative source positions of <paramref name="file"/>.</summary>
    /// <param name="file">An opened SOFA file.</param>
    public SofaDirectionLookup(SofaFile file)
        : this(RelativePositions(file))
    {
    }

    /// <summary>Builds the lookup over listener-relative positions in SOFA cartesian axes (metres); measurement i is position i.</summary>
    internal SofaDirectionLookup(SofaCartesianCoordinate[] positions)
    {
        if (positions == null)
        {
            throw new ArgumentNullException(nameof(positions));
        }
        MeasurementCount = positions.Length;
        List<(double Radius, int Index)> byRadius = new List<(double, int)>();
        for (int i = 0; i < positions.Length; i++)
        {
            double r = positions[i].Length;
            if (r > 1e-9 && !double.IsInfinity(r))
            {
                byRadius.Add((r, i));
            }
        }
        if (byRadius.Count == 0)
        {
            throw new SofaFormatException("Every source position coincides with the listener's position, so no measurement has a direction to look up.");
        }
        byRadius.Sort((a, b) => a.Radius != b.Radius ? a.Radius.CompareTo(b.Radius) : a.Index.CompareTo(b.Index));
        List<DirectionShell> shells = new List<DirectionShell>();
        int start = 0;
        while (start < byRadius.Count)
        {
            double first = byRadius[start].Radius;
            int end = start;
            double sum = 0;
            while (end < byRadius.Count && byRadius[end].Radius <= first * 1.01 + 0.005)
            {
                sum += byRadius[end].Radius;
                end++;
            }
            int count = end - start;
            List<(double Radius, int Index)> members = byRadius.GetRange(start, count);
            members.Sort((a, b) => a.Index.CompareTo(b.Index));
            Vec3d[] directions = new Vec3d[count];
            int[] measurements = new int[count];
            for (int k = 0; k < count; k++)
            {
                SofaCartesianCoordinate p = positions[members[k].Index];
                directions[k] = new Vec3d(p.X, p.Y, p.Z).Normalized();
                measurements[k] = members[k].Index;
            }
            shells.Add(new DirectionShell(sum / count, directions, measurements));
            start = end;
        }
        _shells = shells.ToArray();
        int primary = 0;
        for (int s = 1; s < _shells.Length; s++)
        {
            if (_shells[s].MeasurementCount > _shells[primary].MeasurementCount)
            {
                primary = s;
            }
        }
        PrimaryShell = primary;
    }

    private static SofaCartesianCoordinate[] RelativePositions(SofaFile file)
    {
        if (file == null)
        {
            throw new ArgumentNullException(nameof(file));
        }
        SofaCartesianCoordinate[] positions = new SofaCartesianCoordinate[file.MeasurementCount];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = file.GetSourceRelativePosition(i);
        }
        return positions;
    }

    /// <summary>Number of measurements the lookup was built over (M).</summary>
    public int MeasurementCount { get; }

    /// <summary>Number of distance shells (1 for a single-distance grid).</summary>
    public int ShellCount => _shells.Length;

    /// <summary>The shell used by queries that give no distance: the one with the most measurements.</summary>
    public int PrimaryShell { get; }

    /// <summary>The mean distance of a shell, in metres. Shells are ordered by increasing distance.</summary>
    /// <param name="shell">Shell index, 0 to <see cref="ShellCount"/> - 1.</param>
    /// <returns>The distance in metres.</returns>
    public double GetShellRadius(int shell) => Shell(shell).Radius;

    /// <summary>The number of measurements in a shell.</summary>
    /// <param name="shell">Shell index, 0 to <see cref="ShellCount"/> - 1.</param>
    /// <returns>The measurement count.</returns>
    public int GetShellMeasurementCount(int shell) => Shell(shell).MeasurementCount;

    /// <summary>The nearest measurement (in the primary shell) to a listener-relative direction in world axes (+X right, +Y up, -Z forward).</summary>
    /// <param name="worldDirection">The direction; it need not be normalised. A zero or non-finite vector means straight ahead.</param>
    /// <returns>The measurement index.</returns>
    public int FindNearest(Vector3 worldDirection) => _shells[PrimaryShell].Nearest(FromWorld(worldDirection));

    /// <summary>The nearest measurement to a listener-relative direction in world axes, in the shell whose distance is nearest to <paramref name="distance"/>.</summary>
    /// <param name="worldDirection">The direction; it need not be normalised. A zero or non-finite vector means straight ahead.</param>
    /// <param name="distance">The source distance in metres.</param>
    /// <returns>The measurement index.</returns>
    public int FindNearest(Vector3 worldDirection, double distance) => _shells[NearestShell(distance)].Nearest(FromWorld(worldDirection));

    /// <summary>The nearest measurement to a direction given in SOFA spherical coordinates; a positive radius selects the nearest shell, zero the primary shell.</summary>
    /// <param name="direction">Azimuth and elevation in degrees, radius in metres (or 0).</param>
    /// <returns>The measurement index.</returns>
    public int FindNearest(SofaSphericalCoordinate direction)
    {
        int shell = direction.Radius > 0 ? NearestShell(direction.Radius) : PrimaryShell;
        return _shells[shell].Nearest(FromSpherical(direction));
    }

    /// <summary>Interpolation weights (primary shell) for a listener-relative direction in world axes.</summary>
    /// <param name="worldDirection">The direction; it need not be normalised. A zero or non-finite vector means straight ahead.</param>
    /// <param name="measurements">Receives the measurement indices; at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <param name="weights">Receives the weights (non-negative, summing to 1); at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <returns>How many pairs were written (1 to 3).</returns>
    public int Interpolate(Vector3 worldDirection, Span<int> measurements, Span<float> weights)
    {
        CheckSpans(measurements, weights);
        return _shells[PrimaryShell].Interpolate(FromWorld(worldDirection), 1.0, measurements, weights);
    }

    /// <summary>Interpolation weights for a listener-relative direction in world axes at a distance: the two shells around the distance are blended linearly (the nearest shell alone outside their range).</summary>
    /// <param name="worldDirection">The direction; it need not be normalised. A zero or non-finite vector means straight ahead.</param>
    /// <param name="distance">The source distance in metres.</param>
    /// <param name="measurements">Receives the measurement indices; at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <param name="weights">Receives the weights (non-negative, summing to 1); at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <returns>How many pairs were written (1 to 6).</returns>
    public int Interpolate(Vector3 worldDirection, double distance, Span<int> measurements, Span<float> weights)
    {
        CheckSpans(measurements, weights);
        return InterpolateAt(FromWorld(worldDirection), distance, measurements, weights);
    }

    /// <summary>Interpolation weights for a direction in SOFA spherical coordinates; a positive radius blends the shells around it, zero uses the primary shell.</summary>
    /// <param name="direction">Azimuth and elevation in degrees, radius in metres (or 0).</param>
    /// <param name="measurements">Receives the measurement indices; at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <param name="weights">Receives the weights (non-negative, summing to 1); at least <see cref="MaxInterpolationPoints"/> long.</param>
    /// <returns>How many pairs were written (1 to 6).</returns>
    public int Interpolate(SofaSphericalCoordinate direction, Span<int> measurements, Span<float> weights)
    {
        CheckSpans(measurements, weights);
        Vec3d q = FromSpherical(direction);
        if (direction.Radius > 0)
        {
            return InterpolateAt(q, direction.Radius, measurements, weights);
        }
        return _shells[PrimaryShell].Interpolate(q, 1.0, measurements, weights);
    }

    private int InterpolateAt(Vec3d q, double distance, Span<int> measurements, Span<float> weights)
    {
        if (_shells.Length == 1 || double.IsNaN(distance))
        {
            return _shells[_shells.Length == 1 ? 0 : PrimaryShell].Interpolate(q, 1.0, measurements, weights);
        }
        if (distance <= _shells[0].Radius)
        {
            return _shells[0].Interpolate(q, 1.0, measurements, weights);
        }
        int last = _shells.Length - 1;
        if (distance >= _shells[last].Radius)
        {
            return _shells[last].Interpolate(q, 1.0, measurements, weights);
        }
        int lower = 0;
        while (lower + 1 < last && _shells[lower + 1].Radius <= distance)
        {
            lower++;
        }
        double t = (distance - _shells[lower].Radius) / (_shells[lower + 1].Radius - _shells[lower].Radius);
        int count = 0;
        if (t < 1.0)
        {
            count = _shells[lower].Interpolate(q, 1.0 - t, measurements, weights);
        }
        if (t > 0.0)
        {
            count += _shells[lower + 1].Interpolate(q, t, measurements.Slice(count), weights.Slice(count));
        }
        return count;
    }

    private int NearestShell(double distance)
    {
        if (double.IsNaN(distance))
        {
            return PrimaryShell;
        }
        int best = 0;
        double bestGap = double.PositiveInfinity;
        for (int s = 0; s < _shells.Length; s++)
        {
            double gap = Math.Abs(_shells[s].Radius - distance);
            if (gap < bestGap)
            {
                bestGap = gap;
                best = s;
            }
        }
        return best;
    }

    private DirectionShell Shell(int shell)
    {
        if ((uint)shell >= (uint)_shells.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(shell), shell, "Shell index must be 0 to " + (_shells.Length - 1).ToString(CultureInfo.InvariantCulture) + ".");
        }
        return _shells[shell];
    }

    private static void CheckSpans(Span<int> measurements, Span<float> weights)
    {
        if (measurements.Length < MaxInterpolationPoints || weights.Length < MaxInterpolationPoints)
        {
            throw new ArgumentException("The measurement and weight spans must each hold at least " + MaxInterpolationPoints.ToString(CultureInfo.InvariantCulture) + " elements.");
        }
    }

    private static Vec3d FromWorld(Vector3 world)
    {
        // World (+X right, +Y up, -Z forward) to SOFA (+X front, +Y left, +Z up).
        Vec3d v = new Vec3d(-world.Z, -world.X, world.Y);
        double length = v.Length;
        if (!(length > 0) || double.IsInfinity(length))
        {
            return new Vec3d(1, 0, 0);
        }
        return v * (1.0 / length);
    }

    private static Vec3d FromSpherical(SofaSphericalCoordinate direction)
    {
        SofaCartesianCoordinate c = SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(direction.Azimuth, direction.Elevation, 1.0));
        Vec3d v = new Vec3d(c.X, c.Y, c.Z);
        double length = v.Length;
        if (!(length > 0) || double.IsInfinity(length) || double.IsNaN(length))
        {
            return new Vec3d(1, 0, 0);
        }
        return v * (1.0 / length);
    }

    internal string Describe()
    {
        StringBuilder text = new StringBuilder();
        foreach (DirectionShell shell in _shells)
        {
            text.AppendFormat(CultureInfo.InvariantCulture, "r={0:0.###} m: {1} measurements, {2} directions, {3}, {4} triangles ({5} holes, threshold {6:0.#} deg); ",
                shell.Radius, shell.MeasurementCount, shell.DistinctDirectionCount, shell.ModeName, shell.TriangleCount, shell.HoleTriangleCount, shell.HoleThresholdDegrees);
        }
        return text.ToString();
    }
}
