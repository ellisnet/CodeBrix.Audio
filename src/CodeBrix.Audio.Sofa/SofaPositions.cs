using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// One SOFA position variable (SourcePosition, ListenerPosition, ListenerView, ListenerUp,
/// ReceiverPosition, EmitterPosition): a list of 3-component positions with the coordinate type
/// and units the file declares. Values are kept as stored; the accessors convert on request to
/// SOFA cartesian, SOFA spherical (degrees, metres) or the library's world convention.
/// Immutable.
/// </summary>
public sealed class SofaPositions
{
    private readonly double[] _values;
    private readonly double _angleScale;
    private readonly double _distanceScale;

    internal SofaPositions(string name, SofaCoordinateType type, string units, double[] values, int count, int[] shape, double angleScale, double distanceScale)
    {
        Name = name;
        Type = type;
        Units = units ?? string.Empty;
        _values = values;
        Count = count;
        Shape = Array.AsReadOnly(shape);
        _angleScale = angleScale;
        _distanceScale = distanceScale;
    }

    /// <summary>The SOFA variable name, for example "SourcePosition".</summary>
    public string Name { get; }

    /// <summary>The coordinate type the file declares (its <c>Type</c> attribute).</summary>
    public SofaCoordinateType Type { get; }

    /// <summary>The units the file declares (its <c>Units</c> attribute), for example "degree, degree, metre"; empty when absent.</summary>
    public string Units { get; }

    /// <summary>Number of positions (1 when the variable is shared by every measurement).</summary>
    public int Count { get; }

    /// <summary>The variable's dimensions as stored in the file, for example [M, 3] or [R, 3, 1].</summary>
    public IReadOnlyList<int> Shape { get; }

    /// <summary>The stored components of position <paramref name="index"/>, in the file's own coordinate type and units.</summary>
    /// <param name="index">Position index, 0 to <see cref="Count"/> - 1.</param>
    /// <returns>The three stored components.</returns>
    public (double A, double B, double C) GetRaw(int index)
    {
        CheckIndex(index);
        return (_values[index * 3], _values[index * 3 + 1], _values[index * 3 + 2]);
    }

    /// <summary>Position <paramref name="index"/> in SOFA spherical coordinates (degrees, metres).</summary>
    /// <param name="index">Position index, 0 to <see cref="Count"/> - 1.</param>
    /// <returns>Azimuth, elevation and radius.</returns>
    public SofaSphericalCoordinate GetSpherical(int index)
    {
        (double a, double b, double c) = GetRaw(index);
        if (Type == SofaCoordinateType.Spherical)
        {
            return new SofaSphericalCoordinate(a * _angleScale, b * _angleScale, c * _distanceScale);
        }
        return SofaCoordinates.ToSpherical(new SofaCartesianCoordinate(a * _distanceScale, b * _distanceScale, c * _distanceScale));
    }

    /// <summary>Position <paramref name="index"/> in SOFA cartesian coordinates (metres; +X front, +Y left, +Z up).</summary>
    /// <param name="index">Position index, 0 to <see cref="Count"/> - 1.</param>
    /// <returns>The position in metres.</returns>
    public SofaCartesianCoordinate GetCartesian(int index)
    {
        (double a, double b, double c) = GetRaw(index);
        if (Type == SofaCoordinateType.Cartesian)
        {
            return new SofaCartesianCoordinate(a * _distanceScale, b * _distanceScale, c * _distanceScale);
        }
        return SofaCoordinates.ToCartesian(new SofaSphericalCoordinate(a * _angleScale, b * _angleScale, c * _distanceScale));
    }

    /// <summary>Position <paramref name="index"/> in the world convention (metres; +X right, +Y up, -Z forward).</summary>
    /// <param name="index">Position index, 0 to <see cref="Count"/> - 1.</param>
    /// <returns>The position in world axes.</returns>
    public Vector3 GetWorld(int index) => SofaCoordinates.ToWorld(GetCartesian(index));

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Position index must be 0 to " + (Count - 1).ToString(CultureInfo.InvariantCulture) + ".");
        }
    }
}
