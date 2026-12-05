using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Geometry;

/// <summary>
/// The measurement directions of one distance shell, with everything needed to answer
/// "nearest measurement" and "interpolation weights" queries without allocating:
/// <list type="bullet">
/// <item>grids spanning three dimensions: the spherical Delaunay triangulation (convex hull),
/// a coarse cube-map start table and a greedy walk for the nearest direction, a visibility walk
/// for the containing triangle, barycentric weights; triangles that bridge a gap in the grid
/// (for example the "lid" across a grid with nothing below -40 degrees elevation) are holes, and
/// a query falling in one is clamped to the nearest edge of the measured region;</item>
/// <item>grids on one plane (a single horizontal ring): angular interpolation between the two
/// neighbouring directions around the ring, large gaps clamped to the nearer end;</item>
/// <item>one or two distinct directions: the nearest one.</item>
/// </list>
/// </summary>
internal sealed class DirectionShell
{
    private const int TableSize = 12;
    private const double MinimumHoleDegrees = 25.0;
    private const double HoleMedianFactor = 3.0;

    private enum Mode
    {
        Few,
        Ring,
        Hull,
    }

    private readonly Mode _mode;
    private readonly Vec3d[] _points;
    private readonly int[] _pointMeasurement;

    // Hull mode.
    private readonly int[] _faces;
    private readonly int[] _neighbours;
    private readonly Vec3d[] _faceNormals;
    private readonly double[] _faceOffsets;
    private readonly bool[] _hole;
    private readonly int[][] _adjacency;
    private readonly int[] _vertexFace;
    private readonly int[] _startVertex;
    private readonly int[] _boundary;
    private readonly int[] _unused;

    // Ring mode.
    private readonly Vec3d _ringNormal;
    private readonly Vec3d _ringU;
    private readonly Vec3d _ringV;
    private readonly double[] _ringAngles;
    private readonly int[] _ringOrder;
    private readonly bool[] _ringGapIsHole;

    /// <param name="radius">The shell's distance in metres.</param>
    /// <param name="directions">Unit directions (SOFA cartesian axes, listener frame).</param>
    /// <param name="measurements">The measurement index of each direction.</param>
    internal DirectionShell(double radius, Vec3d[] directions, int[] measurements)
    {
        Radius = radius;
        MeasurementCount = measurements.Length;

        // Merge directions that coincide (for example several azimuths at elevation 90).
        List<Vec3d> points = new List<Vec3d>();
        List<int> owner = new List<int>();
        for (int i = 0; i < directions.Length; i++)
        {
            bool duplicate = false;
            for (int j = 0; j < points.Count && !duplicate; j++)
            {
                duplicate = Vec3d.Dot(points[j], directions[i]) > 1.0 - 1e-12;
            }
            if (!duplicate)
            {
                points.Add(directions[i]);
                owner.Add(measurements[i]);
            }
        }
        _points = points.ToArray();
        _pointMeasurement = owner.ToArray();

        ConvexHull hull = ConvexHull.Build(_points);
        if (hull != null)
        {
            _mode = Mode.Hull;
            _faces = hull.Faces;
            _neighbours = hull.Neighbours;
            _unused = hull.Unused.ToArray();
            int faceCount = _faces.Length / 3;
            _faceNormals = new Vec3d[faceCount];
            _faceOffsets = new double[faceCount];
            _hole = new bool[faceCount];
            double[] radii = new double[faceCount];
            int positive = 0;
            for (int f = 0; f < faceCount; f++)
            {
                Vec3d a = _points[_faces[f * 3]];
                Vec3d b = _points[_faces[f * 3 + 1]];
                Vec3d c = _points[_faces[f * 3 + 2]];
                Vec3d normal = Vec3d.Cross(b - a, c - a).Normalized();
                _faceNormals[f] = normal;
                _faceOffsets[f] = Vec3d.Dot(normal, a);
                radii[f] = Math.Acos(Math.Clamp(_faceOffsets[f], -1.0, 1.0)) * 180.0 / Math.PI;
                if (_faceOffsets[f] > 1e-9)
                {
                    positive++;
                }
            }
            double[] sorted = new double[positive];
            int s = 0;
            for (int f = 0; f < faceCount; f++)
            {
                if (_faceOffsets[f] > 1e-9)
                {
                    sorted[s++] = radii[f];
                }
            }
            Array.Sort(sorted);
            double median = sorted.Length > 0 ? sorted[sorted.Length / 2] : 0;
            HoleThresholdDegrees = Math.Max(MinimumHoleDegrees, HoleMedianFactor * median);
            for (int f = 0; f < faceCount; f++)
            {
                _hole[f] = _faceOffsets[f] <= 1e-9 || radii[f] > HoleThresholdDegrees;
            }

            List<int>[] adjacency = new List<int>[_points.Length];
            _vertexFace = new int[_points.Length];
            for (int i = 0; i < adjacency.Length; i++)
            {
                adjacency[i] = new List<int>();
                _vertexFace[i] = -1;
            }
            List<int> boundary = new List<int>();
            for (int f = 0; f < faceCount; f++)
            {
                for (int k = 0; k < 3; k++)
                {
                    int u = _faces[f * 3 + k];
                    int v = _faces[f * 3 + (k + 1) % 3];
                    if (!adjacency[u].Contains(v))
                    {
                        adjacency[u].Add(v);
                    }
                    if (!adjacency[v].Contains(u))
                    {
                        adjacency[v].Add(u);
                    }
                    if (_vertexFace[u] < 0 || (_hole[_vertexFace[u]] && !_hole[f]))
                    {
                        _vertexFace[u] = f;
                    }
                    int g = _neighbours[f * 3 + k];
                    if (!_hole[f] && (g < 0 || _hole[g]))
                    {
                        boundary.Add(u);
                        boundary.Add(v);
                    }
                }
            }
            _adjacency = new int[_points.Length][];
            for (int i = 0; i < adjacency.Length; i++)
            {
                _adjacency[i] = adjacency[i].ToArray();
            }
            _boundary = boundary.ToArray();
            _startVertex = new int[6 * TableSize * TableSize];
            for (int cell = 0; cell < _startVertex.Length; cell++)
            {
                _startVertex[cell] = BruteNearest(CellCentre(cell));
            }
            return;
        }

        if (_points.Length >= 3)
        {
            // All directions on one plane: a ring (or an arc of one).
            Vec3d normal = default;
            double best = 0;
            for (int i = 1; i < _points.Length; i++)
            {
                for (int j = i + 1; j < _points.Length && best < 1e-3; j++)
                {
                    Vec3d n = Vec3d.Cross(_points[i] - _points[0], _points[j] - _points[0]);
                    if (n.Length > best)
                    {
                        best = n.Length;
                        normal = n;
                    }
                }
            }
            if (best > 1e-12)
            {
                _mode = Mode.Ring;
                _ringNormal = normal.Normalized();
                if (Vec3d.Dot(_ringNormal, new Vec3d(0, 0, 1)) < 0)
                {
                    _ringNormal = _ringNormal * -1.0;
                }
                Vec3d reference = Math.Abs(_ringNormal.Z) < 0.9 ? new Vec3d(0, 0, 1) : new Vec3d(1, 0, 0);
                _ringV = Vec3d.Cross(_ringNormal, reference).Normalized();
                _ringU = Vec3d.Cross(_ringV, _ringNormal).Normalized();
                int count = _points.Length;
                double[] angles = new double[count];
                int[] order = new int[count];
                for (int i = 0; i < count; i++)
                {
                    angles[i] = RingAngle(_points[i]);
                    order[i] = i;
                }
                Array.Sort(angles, order);
                _ringAngles = angles;
                _ringOrder = order;
                double[] gaps = new double[count];
                for (int i = 0; i < count; i++)
                {
                    double next = i + 1 < count ? angles[i + 1] : angles[0] + 2 * Math.PI;
                    gaps[i] = next - angles[i];
                }
                double[] sortedGaps = (double[])gaps.Clone();
                Array.Sort(sortedGaps);
                double medianGap = sortedGaps[count / 2];
                double holeGap = Math.Max(MinimumHoleDegrees * Math.PI / 180.0, HoleMedianFactor * medianGap);
                _ringGapIsHole = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    _ringGapIsHole[i] = gaps[i] > holeGap;
                }
                HoleThresholdDegrees = holeGap * 180.0 / Math.PI;
                return;
            }
        }
        _mode = Mode.Few;
    }

    internal double Radius { get; }

    internal int MeasurementCount { get; }

    /// <summary>Triangles (or ring gaps) wider than this, in degrees of circumradius, count as holes in the grid.</summary>
    internal double HoleThresholdDegrees { get; }

    internal string ModeName => _mode.ToString();

    internal int DistinctDirectionCount => _points.Length;

    internal int TriangleCount => _faces == null ? 0 : _faces.Length / 3;

    internal int HoleTriangleCount
    {
        get
        {
            int count = 0;
            if (_hole != null)
            {
                foreach (bool h in _hole)
                {
                    if (h)
                    {
                        count++;
                    }
                }
            }
            return count;
        }
    }

    // ------------------------------------------------------------------ nearest

    /// <summary>The measurement whose direction is nearest to the unit direction <paramref name="q"/>.</summary>
    internal int Nearest(Vec3d q)
    {
        return _pointMeasurement[NearestPoint(q)];
    }

    private int NearestPoint(Vec3d q)
    {
        switch (_mode)
        {
            case Mode.Hull:
            {
                int current = _startVertex[Cell(q)];
                double best = Vec3d.Dot(_points[current], q);
                for (int step = 0; step < _points.Length; step++)
                {
                    int next = -1;
                    foreach (int neighbour in _adjacency[current])
                    {
                        double d = Vec3d.Dot(_points[neighbour], q);
                        if (d > best || (d == best && next >= 0 && neighbour < next))
                        {
                            best = d;
                            next = neighbour;
                        }
                    }
                    if (next < 0)
                    {
                        break;
                    }
                    current = next;
                }
                foreach (int unused in _unused)
                {
                    double d = Vec3d.Dot(_points[unused], q);
                    if (d > best)
                    {
                        best = d;
                        current = unused;
                    }
                }
                return current;
            }
            case Mode.Ring:
            {
                double angle = RingAngle(q);
                int i = RingSegment(angle);
                int j = (i + 1) % _ringOrder.Length;
                double toI = AngleDistance(angle, _ringAngles[i]);
                double toJ = AngleDistance(angle, _ringAngles[j]);
                return toJ < toI ? _ringOrder[j] : _ringOrder[i];
            }
            default:
                return BruteNearest(q);
        }
    }

    private int BruteNearest(Vec3d q)
    {
        int best = 0;
        double bestDot = double.NegativeInfinity;
        for (int i = 0; i < _points.Length; i++)
        {
            double d = Vec3d.Dot(_points[i], q);
            if (d > bestDot)
            {
                bestDot = d;
                best = i;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ interpolation

    /// <summary>
    /// Writes up to three (measurement, weight) pairs for the unit direction <paramref name="q"/>
    /// into the spans, each weight multiplied by <paramref name="scale"/>; returns how many were written.
    /// </summary>
    internal int Interpolate(Vec3d q, double scale, Span<int> indices, Span<float> weights)
    {
        switch (_mode)
        {
            case Mode.Hull:
                return InterpolateHull(q, scale, indices, weights);
            case Mode.Ring:
                return InterpolateRing(q, scale, indices, weights);
            default:
                indices[0] = _pointMeasurement[BruteNearest(q)];
                weights[0] = (float)scale;
                return 1;
        }
    }

    private int InterpolateHull(Vec3d q, double scale, Span<int> indices, Span<float> weights)
    {
        int nearest = NearestPoint(q);
        int face = _vertexFace[nearest];
        int found = -1;
        // Visibility walk from a triangle at the nearest vertex.
        for (int step = 0; step <= _hole.Length && face >= 0; step++)
        {
            if (_faceOffsets[face] <= 1e-9)
            {
                break;
            }
            int a = _faces[face * 3];
            int b = _faces[face * 3 + 1];
            int c = _faces[face * 3 + 2];
            double ab = Vec3d.Triple(q, _points[a], _points[b]);
            double bc = Vec3d.Triple(q, _points[b], _points[c]);
            double ca = Vec3d.Triple(q, _points[c], _points[a]);
            // q . (a x b) >= 0 means q lies on the inner side of edge a-b.
            double worst = Math.Min(ab, Math.Min(bc, ca));
            if (worst >= -1e-12)
            {
                found = face;
                break;
            }
            int edge = worst == ab ? 0 : worst == bc ? 1 : 2;
            face = _neighbours[face * 3 + edge];
        }
        if (found < 0)
        {
            // The walk left the triangulation (a grid that does not surround the listener) or
            // did not settle: scan every usable triangle.
            for (int f = 0; f < _hole.Length; f++)
            {
                if (_faceOffsets[f] <= 1e-9)
                {
                    continue;
                }
                if (Vec3d.Triple(q, _points[_faces[f * 3]], _points[_faces[f * 3 + 1]]) >= -1e-12
                    && Vec3d.Triple(q, _points[_faces[f * 3 + 1]], _points[_faces[f * 3 + 2]]) >= -1e-12
                    && Vec3d.Triple(q, _points[_faces[f * 3 + 2]], _points[_faces[f * 3]]) >= -1e-12)
                {
                    found = f;
                    break;
                }
            }
        }
        if (found >= 0 && !_hole[found])
        {
            int a = _faces[found * 3];
            int b = _faces[found * 3 + 1];
            int c = _faces[found * 3 + 2];
            double wa = Math.Max(0, Vec3d.Triple(q, _points[b], _points[c]));
            double wb = Math.Max(0, Vec3d.Triple(q, _points[c], _points[a]));
            double wc = Math.Max(0, Vec3d.Triple(q, _points[a], _points[b]));
            double sum = wa + wb + wc;
            if (sum > 0)
            {
                return WriteSorted(scale, indices, weights, a, wa / sum, b, wb / sum, c, wc / sum);
            }
        }
        return ClampToBoundary(q, nearest, scale, indices, weights);
    }

    /// <summary>For a direction outside the measured region: interpolate along the nearest boundary edge.</summary>
    private int ClampToBoundary(Vec3d q, int nearest, double scale, Span<int> indices, Span<float> weights)
    {
        // Closeness is compared as a dot product (larger = nearer); angles are computed only
        // for the winning edge.
        int bestA = nearest;
        int bestB = -1;
        Vec3d bestPoint = default;
        double bestDot = Vec3d.Dot(q, _points[nearest]);
        for (int e = 0; e + 1 < _boundary.Length; e += 2)
        {
            Vec3d a = _points[_boundary[e]];
            Vec3d b = _points[_boundary[e + 1]];
            Vec3d n = Vec3d.Cross(a, b);
            double length = n.Length;
            if (length < 1e-15)
            {
                continue;
            }
            n = n * (1.0 / length);
            Vec3d p = q - n * Vec3d.Dot(q, n);
            double pl = p.Length;
            if (pl < 1e-15)
            {
                continue;
            }
            p = p * (1.0 / pl);
            double dot = Vec3d.Dot(q, p);
            if (dot <= bestDot + 1e-15)
            {
                continue;
            }
            if (Vec3d.Triple(n, a, p) < 0 || Vec3d.Triple(n, p, b) < 0)
            {
                continue;
            }
            bestDot = dot;
            bestA = _boundary[e];
            bestB = _boundary[e + 1];
            bestPoint = p;
        }
        if (bestB < 0)
        {
            indices[0] = _pointMeasurement[bestA];
            weights[0] = (float)scale;
            return 1;
        }
        double total = Vec3d.Angle(_points[bestA], _points[bestB]);
        double t = total > 0 ? Math.Clamp(Vec3d.Angle(_points[bestA], bestPoint) / total, 0.0, 1.0) : 0.0;
        return WriteSorted(scale, indices, weights, bestA, 1.0 - t, bestB, t, -1, 0);
    }

    private int InterpolateRing(Vec3d q, double scale, Span<int> indices, Span<float> weights)
    {
        double angle = RingAngle(q);
        int i = RingSegment(angle);
        int j = (i + 1) % _ringOrder.Length;
        if (_ringGapIsHole[i])
        {
            int nearest = AngleDistance(angle, _ringAngles[j]) < AngleDistance(angle, _ringAngles[i]) ? j : i;
            indices[0] = _pointMeasurement[_ringOrder[nearest]];
            weights[0] = (float)scale;
            return 1;
        }
        double start = _ringAngles[i];
        double gap = (j == 0 ? _ringAngles[0] + 2 * Math.PI : _ringAngles[j]) - start;
        double offset = angle - start;
        if (offset < 0)
        {
            offset += 2 * Math.PI;
        }
        double t = gap > 0 ? Math.Clamp(offset / gap, 0.0, 1.0) : 0.0;
        return WriteSorted(scale, indices, weights, _ringOrder[i], 1.0 - t, _ringOrder[j], t, -1, 0);
    }

    /// <summary>Writes the non-zero weights (largest first, ties by measurement index) and returns how many.</summary>
    private int WriteSorted(double scale, Span<int> indices, Span<float> weights, int p0, double w0, int p1, double w1, int p2, double w2)
    {
        Span<int> m = stackalloc int[3];
        Span<double> w = stackalloc double[3];
        int count = 0;
        Add(m, w, ref count, p0, w0);
        Add(m, w, ref count, p1, w1);
        Add(m, w, ref count, p2, w2);
        if (count == 0)
        {
            m[0] = _pointMeasurement[p0];
            w[0] = 1.0;
            count = 1;
        }
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += w[i];
        }
        for (int i = 1; i < count; i++)
        {
            for (int k = i; k > 0 && (w[k] > w[k - 1] || (w[k] == w[k - 1] && m[k] < m[k - 1])); k--)
            {
                (w[k], w[k - 1]) = (w[k - 1], w[k]);
                (m[k], m[k - 1]) = (m[k - 1], m[k]);
            }
        }
        for (int i = 0; i < count; i++)
        {
            indices[i] = m[i];
            weights[i] = (float)(w[i] / sum * scale);
        }
        return count;
    }

    private void Add(Span<int> m, Span<double> w, ref int count, int point, double weight)
    {
        if (point < 0 || !(weight > 1e-9))
        {
            return;
        }
        int measurement = _pointMeasurement[point];
        for (int i = 0; i < count; i++)
        {
            if (m[i] == measurement)
            {
                w[i] += weight;
                return;
            }
        }
        m[count] = measurement;
        w[count] = weight;
        count++;
    }

    // ------------------------------------------------------------------ ring helpers

    private double RingAngle(Vec3d q)
    {
        double angle = Math.Atan2(Vec3d.Dot(q, _ringV), Vec3d.Dot(q, _ringU));
        return angle < 0 ? angle + 2 * Math.PI : angle;
    }

    /// <summary>Index (in sorted order) of the ring point that starts the gap containing <paramref name="angle"/>.</summary>
    private int RingSegment(double angle)
    {
        int count = _ringAngles.Length;
        int index = Array.BinarySearch(_ringAngles, angle);
        if (index >= 0)
        {
            return index;
        }
        int insert = ~index;
        return insert == 0 ? count - 1 : insert - 1;
    }

    private static double AngleDistance(double a, double b)
    {
        double d = Math.Abs(a - b) % (2 * Math.PI);
        return d > Math.PI ? 2 * Math.PI - d : d;
    }

    // ------------------------------------------------------------------ cube-map start table

    private static int Cell(Vec3d q)
    {
        double ax = Math.Abs(q.X);
        double ay = Math.Abs(q.Y);
        double az = Math.Abs(q.Z);
        int face;
        double u;
        double v;
        if (ax >= ay && ax >= az)
        {
            face = q.X >= 0 ? 0 : 1;
            u = q.Y / ax;
            v = q.Z / ax;
        }
        else if (ay >= az)
        {
            face = q.Y >= 0 ? 2 : 3;
            u = q.X / ay;
            v = q.Z / ay;
        }
        else
        {
            face = q.Z >= 0 ? 4 : 5;
            if (az == 0)
            {
                return 0;
            }
            u = q.X / az;
            v = q.Y / az;
        }
        int iu = Math.Clamp((int)((u + 1.0) * 0.5 * TableSize), 0, TableSize - 1);
        int iv = Math.Clamp((int)((v + 1.0) * 0.5 * TableSize), 0, TableSize - 1);
        return (face * TableSize + iu) * TableSize + iv;
    }

    private static Vec3d CellCentre(int cell)
    {
        int iv = cell % TableSize;
        int iu = (cell / TableSize) % TableSize;
        int face = cell / (TableSize * TableSize);
        double u = (iu + 0.5) / TableSize * 2.0 - 1.0;
        double v = (iv + 0.5) / TableSize * 2.0 - 1.0;
        Vec3d direction = face switch
        {
            0 => new Vec3d(1, u, v),
            1 => new Vec3d(-1, u, v),
            2 => new Vec3d(u, 1, v),
            3 => new Vec3d(u, -1, v),
            4 => new Vec3d(u, v, 1),
            _ => new Vec3d(u, v, -1),
        };
        return direction.Normalized();
    }
}
