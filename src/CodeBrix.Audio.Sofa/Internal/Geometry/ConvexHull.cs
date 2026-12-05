using System;
using System.Collections.Generic;

namespace CodeBrix.Audio.Sofa.Internal.Geometry;

/// <summary>
/// An incremental 3D convex hull (conflict lists, horizon walk) of points on the unit sphere.
/// For points on a sphere the hull's faces are exactly the spherical Delaunay triangulation of
/// the directions. Faces are wound counter-clockwise seen from outside; for each face,
/// neighbour k is the face across the edge from vertex k to vertex k+1.
/// </summary>
internal sealed class ConvexHull
{
    private const double Epsilon = 1e-11;

    private readonly Vec3d[] _points;
    private readonly List<int> _a = new();
    private readonly List<int> _b = new();
    private readonly List<int> _c = new();
    private readonly List<int[]> _neighbours = new();
    private readonly List<Vec3d> _normals = new();
    private readonly List<double> _offsets = new();
    private readonly List<bool> _alive = new();
    private readonly List<List<int>> _conflicts = new();

    private ConvexHull(Vec3d[] points)
    {
        _points = points;
    }

    /// <summary>Face vertex indices, three per face.</summary>
    internal int[] Faces { get; private set; }

    /// <summary>Face neighbours, three per face (across edges v0-v1, v1-v2, v2-v0).</summary>
    internal int[] Neighbours { get; private set; }

    /// <summary>Points that ended up inside the hull (only possible through rounding); empty in practice.</summary>
    internal List<int> Unused { get; } = new();

    /// <summary>
    /// Builds the hull, or returns null when the points do not span three dimensions (all on one
    /// plane or line); the caller handles those grids separately.
    /// </summary>
    internal static ConvexHull Build(Vec3d[] points)
    {
        if (points.Length < 4)
        {
            return null;
        }
        ConvexHull hull = new ConvexHull(points);
        return hull.Construct() ? hull : null;
    }

    private bool Construct()
    {
        int n = _points.Length;
        int i0 = 0;
        int i1 = -1;
        double best = 0;
        for (int i = 1; i < n; i++)
        {
            double d = (_points[i] - _points[i0]).Length;
            if (d > best)
            {
                best = d;
                i1 = i;
            }
        }
        if (i1 < 0 || best < 1e-9)
        {
            return false;
        }
        Vec3d axis = (_points[i1] - _points[i0]).Normalized();
        int i2 = -1;
        best = 0;
        for (int i = 0; i < n; i++)
        {
            Vec3d v = _points[i] - _points[i0];
            double d = Vec3d.Cross(axis, v).Length;
            if (d > best)
            {
                best = d;
                i2 = i;
            }
        }
        if (i2 < 0 || best < 1e-9)
        {
            return false;
        }
        Vec3d planeNormal = Vec3d.Cross(_points[i1] - _points[i0], _points[i2] - _points[i0]).Normalized();
        int i3 = -1;
        best = 0;
        for (int i = 0; i < n; i++)
        {
            double d = Math.Abs(Vec3d.Dot(planeNormal, _points[i] - _points[i0]));
            if (d > best)
            {
                best = d;
                i3 = i;
            }
        }
        if (i3 < 0 || best < 1e-9)
        {
            return false;
        }

        Vec3d centre = (_points[i0] + _points[i1] + _points[i2] + _points[i3]) * 0.25;
        int f0 = AddFace(i0, i1, i2, centre);
        int f1 = AddFace(i0, i1, i3, centre);
        int f2 = AddFace(i0, i2, i3, centre);
        int f3 = AddFace(i1, i2, i3, centre);
        int[] initial = { f0, f1, f2, f3 };
        foreach (int f in initial)
        {
            for (int k = 0; k < 3; k++)
            {
                (int u, int v) = Edge(f, k);
                foreach (int g in initial)
                {
                    if (g != f && HasEdge(g, v, u))
                    {
                        _neighbours[f][k] = g;
                    }
                }
            }
        }

        for (int i = 0; i < n; i++)
        {
            if (i == i0 || i == i1 || i == i2 || i == i3)
            {
                continue;
            }
            bool assigned = false;
            foreach (int f in initial)
            {
                if (Distance(f, i) > Epsilon)
                {
                    _conflicts[f].Add(i);
                    assigned = true;
                    break;
                }
            }
            if (!assigned)
            {
                Unused.Add(i);
            }
        }

        for (int f = 0; f < _a.Count; f++)
        {
            while (_alive[f] && _conflicts[f].Count > 0)
            {
                AddPoint(f);
            }
        }

        List<int> remap = new List<int>();
        int[] index = new int[_a.Count];
        for (int f = 0; f < _a.Count; f++)
        {
            index[f] = _alive[f] ? remap.Count : -1;
            if (_alive[f])
            {
                remap.Add(f);
            }
        }
        Faces = new int[remap.Count * 3];
        Neighbours = new int[remap.Count * 3];
        for (int i = 0; i < remap.Count; i++)
        {
            int f = remap[i];
            Faces[i * 3] = _a[f];
            Faces[i * 3 + 1] = _b[f];
            Faces[i * 3 + 2] = _c[f];
            for (int k = 0; k < 3; k++)
            {
                Neighbours[i * 3 + k] = index[_neighbours[f][k]];
            }
        }
        return true;
    }

    private (int U, int V) Edge(int face, int k) => k switch
    {
        0 => (_a[face], _b[face]),
        1 => (_b[face], _c[face]),
        _ => (_c[face], _a[face]),
    };

    private bool HasEdge(int face, int u, int v)
    {
        for (int k = 0; k < 3; k++)
        {
            (int p, int q) = Edge(face, k);
            if (p == u && q == v)
            {
                return true;
            }
        }
        return false;
    }

    private double Distance(int face, int point) => Vec3d.Dot(_normals[face], _points[point]) - _offsets[face];

    private int AddFace(int a, int b, int c, Vec3d inside)
    {
        Vec3d normal = Vec3d.Cross(_points[b] - _points[a], _points[c] - _points[a]).Normalized();
        if (Vec3d.Dot(normal, inside - _points[a]) > 0)
        {
            (b, c) = (c, b);
            normal = normal * -1.0;
        }
        return AddOrientedFace(a, b, c, normal);
    }

    private int AddOrientedFace(int a, int b, int c, Vec3d normal)
    {
        _a.Add(a);
        _b.Add(b);
        _c.Add(c);
        _normals.Add(normal);
        _offsets.Add(Vec3d.Dot(normal, _points[a]));
        _alive.Add(true);
        _neighbours.Add(new[] { -1, -1, -1 });
        _conflicts.Add(new List<int>());
        return _a.Count - 1;
    }

    private void AddPoint(int seedFace)
    {
        List<int> conflict = _conflicts[seedFace];
        int eye = conflict[0];
        double far = Distance(seedFace, eye);
        foreach (int p in conflict)
        {
            double d = Distance(seedFace, p);
            if (d > far)
            {
                far = d;
                eye = p;
            }
        }

        // Faces visible from the eye point: a connected region found by flood fill.
        List<int> visible = new List<int>();
        HashSet<int> visibleSet = new HashSet<int>();
        Stack<int> stack = new Stack<int>();
        stack.Push(seedFace);
        visibleSet.Add(seedFace);
        while (stack.Count > 0)
        {
            int f = stack.Pop();
            visible.Add(f);
            for (int k = 0; k < 3; k++)
            {
                int g = _neighbours[f][k];
                if (g >= 0 && !visibleSet.Contains(g) && Distance(g, eye) > Epsilon)
                {
                    visibleSet.Add(g);
                    stack.Push(g);
                }
            }
        }

        // Horizon edges (u -> v as wound in the visible face) with the hidden face beyond each.
        List<(int U, int V, int Outside)> horizon = new List<(int, int, int)>();
        foreach (int f in visible)
        {
            for (int k = 0; k < 3; k++)
            {
                int g = _neighbours[f][k];
                if (!visibleSet.Contains(g))
                {
                    (int u, int v) = Edge(f, k);
                    horizon.Add((u, v, g));
                }
            }
        }

        Dictionary<int, int> startsAt = new Dictionary<int, int>();
        List<int> created = new List<int>(horizon.Count);
        foreach ((int u, int v, int outside) in horizon)
        {
            Vec3d normal = Vec3d.Cross(_points[v] - _points[u], _points[eye] - _points[u]).Normalized();
            int face = AddOrientedFace(u, v, eye, normal);
            created.Add(face);
            startsAt[u] = face;
            _neighbours[face][0] = outside;
            for (int k = 0; k < 3; k++)
            {
                (int p, int q) = Edge(outside, k);
                if (p == v && q == u)
                {
                    _neighbours[outside][k] = face;
                }
            }
        }
        foreach (int face in created)
        {
            int u = _a[face];
            int v = _b[face];
            // Edge (v, eye) borders the new face starting at v; edge (eye, u) borders the face ending at u.
            _neighbours[face][1] = startsAt[v];
            int previous = -1;
            foreach (int other in created)
            {
                if (_b[other] == u)
                {
                    previous = other;
                    break;
                }
            }
            _neighbours[face][2] = previous;
        }

        foreach (int f in visible)
        {
            _alive[f] = false;
            foreach (int p in _conflicts[f])
            {
                if (p == eye)
                {
                    continue;
                }
                bool assigned = false;
                foreach (int face in created)
                {
                    if (Distance(face, p) > Epsilon)
                    {
                        _conflicts[face].Add(p);
                        assigned = true;
                        break;
                    }
                }
                if (!assigned)
                {
                    Unused.Add(p);
                }
            }
            _conflicts[f].Clear();
        }
    }
}
