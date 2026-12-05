using System.Numerics;

namespace CodeBrix.Audio.Engine.Components;

/// <summary>
/// Vector-base amplitude panning (VBAP) over any <see cref="SpeakerLayout"/>, in three dimensions: the
/// gains that place a sound in a given direction on a set of loudspeakers. One panner serves every
/// speaker-output feature of the library - the 3D mode of <see cref="SurroundPlayer"/>, a spatial scene's
/// speaker output and the Ambisonic speaker decoder.
/// </summary>
/// <remarks>
/// <para>
/// THE METHOD (Pulkki's vector-base amplitude panning). A direction inside the spherical triangle of
/// three speakers is written as a weighted sum of their unit vectors, <c>d = g1 l1 + g2 l2 + g3 l3</c>;
/// the weights (all zero or more inside the triangle) are the speakers' gains, solved once per triangle
/// with a precomputed inverse. Between two speakers on a horizontal ring the same is done with a pair.
/// Gains are then POWER-NORMALISED (their squares sum to 1), so the loudness does not change as a sound
/// moves. A direction exactly at a speaker gets that speaker alone.
/// </para>
/// <para>
/// TRIANGLES. The panner triangulates the speaker directions as the convex hull of their unit vectors
/// (coplanar groups - four top speakers at one height - are split into a fan). A layout that does not
/// surround the listener in 3D (nothing below the horizon, as in every standard height layout) is
/// completed with IMAGINARY speakers - straight down when nothing is more than 10 degrees below, straight
/// up when nothing is more than 10 degrees above, and in the horizontal plane wherever a gap of more than
/// 45 degrees is left - whose share is passed on, energy-preserving, to the real speakers they share a
/// triangle with. So a sound below a 5.1.4 layout comes from its horizontal ring, as it should.
/// </para>
/// <para>
/// LAYOUTS WITHOUT HEIGHT (stereo, quad, 5.1, 7.1): pairwise panning on the horizontal ring by the
/// direction's azimuth. Its ELEVATION cannot be reproduced, so it is turned into spread: a sound
/// straight above or below comes equally from every speaker, a sound at elevation e is panned by its
/// azimuth with its squared gains mixed with the equal spread in the proportion cos²e : sin²e (still
/// power-normalised). Between two neighbouring speakers more than 179 degrees apart (behind a stereo
/// pair) there is no vector base; the gains follow a sine/cosine law along the arc instead, so a sound
/// behind a stereo pair moves smoothly from one speaker to the other.
/// </para>
/// <para>
/// THREADING. A panner is immutable once built: <see cref="ComputeGains(Vector3, Span{float})"/> may be
/// called from any number of threads at once, and allocates nothing.
/// </para>
/// </remarks>
public sealed class SpeakerPanner
{
    private const float SnapCosine = 1f - 1e-6f;

    private readonly int[] _channelOf;     // channel index of each real (non-LFE) speaker
    private readonly Vector3[] _points;    // real speakers' unit vectors, then imaginary ones
    private readonly int _realCount;

    // Horizontal ring.
    private readonly bool _ring;
    private readonly float[] _arcStart = [];
    private readonly float[] _arcWidth = [];
    private readonly int[] _arcA = [];
    private readonly int[] _arcB = [];
    private readonly float[] _arcInverse = []; // 4 per arc; NaN first element for the sine/cosine law

    // Triangles.
    private readonly int[] _triangles = [];      // 3 point indices per triangle
    private readonly Vector3[] _inverse = [];    // 3 per triangle: gain k = dot(d, inverse[3t + k])
    private readonly int[][] _neighbours = [];   // per imaginary point: the real points it hands its share to

    /// <summary>Creates a panner for a layout (the triangulation is done here, once).</summary>
    /// <param name="layout">The layout.</param>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is null.</exception>
    public SpeakerPanner(SpeakerLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Layout = layout;
        ChannelCount = layout.ChannelCount;

        var channels = new List<int>();
        var points = new List<Vector3>();
        for (var ch = 0; ch < layout.ChannelCount; ch++)
        {
            var speaker = layout.Speakers[ch];
            if (!speaker.IsLfe)
            {
                channels.Add(ch);
                points.Add(Vector3.Normalize(speaker.Direction));
            }
        }

        _channelOf = channels.ToArray();
        _realCount = points.Count;

        var flat = true;
        foreach (var p in points)
        {
            if (MathF.Abs(p.Y) > 0.0175f) // about 1 degree
            {
                flat = false;
            }
        }

        if (_realCount <= 1 || flat)
        {
            _ring = true;
            _points = points.ToArray();
            BuildRing(out _arcStart, out _arcWidth, out _arcA, out _arcB, out _arcInverse);
            return;
        }

        // Imaginary speakers to close the sphere.
        var sin10 = MathF.Sin(10f * MathF.PI / 180f);
        if (!points.Any(p => p.Y < -sin10))
        {
            points.Add(-Vector3.UnitY);
        }

        if (!points.Any(p => p.Y > sin10))
        {
            points.Add(Vector3.UnitY);
        }

        var triangles = Hull(points);
        if (!ContainsOrigin(points, triangles))
        {
            Vector3[] cardinal = [-Vector3.UnitZ, Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitX];
            var cos45 = MathF.Cos(45f * MathF.PI / 180f);
            foreach (var c in cardinal)
            {
                if (points.All(p => Vector3.Dot(p, c) < cos45))
                {
                    points.Add(c);
                }
            }

            triangles = Hull(points);
        }

        _points = points.ToArray();
        if (!ContainsOrigin(points, triangles))
        {
            // A degenerate custom layout the hull cannot close (all speakers in one plane through a gap):
            // fall back to the horizontal ring of the real speakers.
            _ring = true;
            _points = _points.Take(_realCount).ToArray();
            BuildRing(out _arcStart, out _arcWidth, out _arcA, out _arcB, out _arcInverse);
            return;
        }

        _triangles = new int[triangles.Count * 3];
        _inverse = new Vector3[triangles.Count * 3];
        for (var t = 0; t < triangles.Count; t++)
        {
            var (a, b, c) = triangles[t];
            _triangles[3 * t] = a;
            _triangles[3 * t + 1] = b;
            _triangles[3 * t + 2] = c;
            Inverse(_points[a], _points[b], _points[c], out _inverse[3 * t], out _inverse[3 * t + 1], out _inverse[3 * t + 2]);
        }

        _neighbours = new int[_points.Length - _realCount][];
        for (var v = _realCount; v < _points.Length; v++)
        {
            var set = new SortedSet<int>();
            foreach (var (a, b, c) in triangles)
            {
                if (a == v || b == v || c == v)
                {
                    foreach (var w in new[] { a, b, c })
                    {
                        if (w < _realCount)
                        {
                            set.Add(w);
                        }
                    }
                }
            }

            _neighbours[v - _realCount] = set.Count > 0 ? set.ToArray() : Enumerable.Range(0, _realCount).ToArray();
        }

        TriangleCount = triangles.Count;
        ImaginarySpeakerCount = _points.Length - _realCount;
    }

    /// <summary>Gets the layout.</summary>
    public SpeakerLayout Layout { get; }

    /// <summary>Gets the number of gains <see cref="ComputeGains(Vector3, Span{float})"/> writes (the layout's channel count).</summary>
    public int ChannelCount { get; }

    /// <summary>
    /// Gets whether the panner works in three dimensions over speaker triangles (true), or pairwise on
    /// the horizontal ring (false: a layout without height speakers).
    /// </summary>
    public bool IsThreeDimensional => !_ring;

    /// <summary>Gets the number of speaker triangles (0 for a horizontal ring).</summary>
    public int TriangleCount { get; }

    /// <summary>Gets how many imaginary speakers were added to close the sphere (0 for a horizontal ring).</summary>
    public int ImaginarySpeakerCount { get; }

    /// <summary>
    /// Computes the gains that place a sound in a direction: one per channel of the layout, zero for LFE
    /// channels, power-normalised (squares summing to 1). No allocation; thread-safe.
    /// </summary>
    /// <param name="direction">The direction in the listener's frame (+X right, +Y up, -Z forward); normalised here (zero or not finite means straight ahead).</param>
    /// <param name="gains">Receives the gains; at least <see cref="ChannelCount"/> long.</param>
    /// <exception cref="ArgumentException"><paramref name="gains"/> is too short.</exception>
    public void ComputeGains(Vector3 direction, Span<float> gains)
    {
        if (gains.Length < ChannelCount)
        {
            throw new ArgumentException($"The gains span needs {ChannelCount} elements.", nameof(gains));
        }

        gains = gains[..ChannelCount];
        gains.Clear();
        if (_realCount == 0)
        {
            return;
        }

        var length = direction.Length();
        var d = length > 1e-12f && float.IsFinite(length) ? direction / length : -Vector3.UnitZ;

        if (_realCount == 1)
        {
            gains[_channelOf[0]] = 1f;
            return;
        }

        for (var r = 0; r < _realCount; r++)
        {
            if (Vector3.Dot(d, _points[r]) >= SnapCosine)
            {
                gains[_channelOf[r]] = 1f; // exactly at a speaker: that speaker alone
                return;
            }
        }

        if (_ring)
        {
            Ring(d, gains);
        }
        else
        {
            Triangles(d, gains);
        }

        var sum = 0f;
        foreach (var g in gains)
        {
            sum += g * g;
        }

        if (sum > 0f)
        {
            var scale = 1f / MathF.Sqrt(sum);
            for (var i = 0; i < gains.Length; i++)
            {
                gains[i] *= scale;
            }
        }
    }

    /// <summary>
    /// Computes the gains for a direction into a new array (see <see cref="ComputeGains(Vector3, Span{float})"/>;
    /// this overload allocates).
    /// </summary>
    /// <param name="direction">The direction in the listener's frame.</param>
    /// <returns>One gain per channel.</returns>
    public float[] ComputeGains(Vector3 direction)
    {
        var gains = new float[ChannelCount];
        ComputeGains(direction, gains);
        return gains;
    }

    // ---- Horizontal ring --------------------------------------------------------------------------------

    private void Ring(Vector3 d, Span<float> gains)
    {
        var x = d.X;
        var forward = -d.Z;
        var horizontal = x * x + forward * forward;
        var vertical = d.Y * d.Y;
        var spread = 1f / _realCount;

        if (horizontal < 1e-12f)
        {
            var each = MathF.Sqrt(spread);
            for (var r = 0; r < _realCount; r++)
            {
                gains[_channelOf[r]] = each;
            }

            return;
        }

        var azimuth = MathF.Atan2(x, forward);
        var arc = 0;
        var position = 0f;
        for (var k = 0; k < _arcStart.Length; k++)
        {
            var rel = azimuth - _arcStart[k];
            while (rel < 0f)
            {
                rel += 2f * MathF.PI;
            }

            while (rel >= 2f * MathF.PI)
            {
                rel -= 2f * MathF.PI;
            }

            if (rel <= _arcWidth[k])
            {
                arc = k;
                position = rel;
                break;
            }
        }

        float ga, gb;
        if (!float.IsNaN(_arcInverse[4 * arc]))
        {
            var h = MathF.Sqrt(horizontal);
            var sx = x / h;
            var sf = forward / h;
            ga = MathF.Max(0f, sx * _arcInverse[4 * arc] + sf * _arcInverse[4 * arc + 1]);
            gb = MathF.Max(0f, sx * _arcInverse[4 * arc + 2] + sf * _arcInverse[4 * arc + 3]);
            var norm = MathF.Sqrt(ga * ga + gb * gb);
            if (norm > 0f)
            {
                ga /= norm;
                gb /= norm;
            }
            else
            {
                ga = gb = MathF.Sqrt(0.5f);
            }
        }
        else
        {
            var t = Math.Clamp(position / _arcWidth[arc], 0f, 1f);
            ga = MathF.Cos(t * MathF.PI / 2f);
            gb = MathF.Sin(t * MathF.PI / 2f);
        }

        if (vertical <= 1e-12f)
        {
            gains[_channelOf[_arcA[arc]]] = ga;
            gains[_channelOf[_arcB[arc]]] = gb;
            return;
        }

        // Elevation becomes spread: squared gains mixed with the equal spread, cos²e : sin²e.
        var total = horizontal + vertical;
        var wh = horizontal / total;
        var wv = vertical / total * spread;
        for (var r = 0; r < _realCount; r++)
        {
            var p = r == _arcA[arc] ? ga : r == _arcB[arc] ? gb : 0f;
            gains[_channelOf[r]] = MathF.Sqrt(wh * p * p + wv);
        }
    }

    private void BuildRing(out float[] start, out float[] width, out int[] a, out int[] b, out float[] inverse)
    {
        var count = _points.Length;
        if (count <= 1)
        {
            start = [0f];
            width = [2f * MathF.PI];
            a = [0];
            b = [0];
            inverse = [float.NaN, 0f, 0f, 0f];
            return;
        }

        var order = Enumerable.Range(0, count)
            .Select(i => (Index: i, Azimuth: Math.Atan2(_points[i].X, -_points[i].Z)))
            .OrderBy(p => p.Azimuth)
            .ThenBy(p => p.Index)
            .ToArray();

        var starts = new List<float>();
        var widths = new List<float>();
        var firsts = new List<int>();
        var seconds = new List<int>();
        var inverses = new List<float>();
        for (var k = 0; k < count; k++)
        {
            var from = order[k];
            var to = order[(k + 1) % count];
            var w = to.Azimuth - from.Azimuth;
            if (k == count - 1)
            {
                w += 2.0 * Math.PI;
            }

            if (w < 1e-4)
            {
                continue; // two speakers in the same direction: no arc between them
            }

            starts.Add((float)from.Azimuth);
            widths.Add((float)w);
            firsts.Add(from.Index);
            seconds.Add(to.Index);
            if (w < 179.0 * Math.PI / 180.0)
            {
                // Pair inverse in (x, forward) coordinates: s = ga A + gb B.
                double ax = _points[from.Index].X, af = -_points[from.Index].Z;
                double bx = _points[to.Index].X, bf = -_points[to.Index].Z;
                var det = ax * bf - bx * af;
                inverses.Add((float)(bf / det));
                inverses.Add((float)(-bx / det));
                inverses.Add((float)(-af / det));
                inverses.Add((float)(ax / det));
            }
            else
            {
                inverses.AddRange([float.NaN, 0f, 0f, 0f]);
            }
        }

        if (starts.Count == 0)
        {
            // Every speaker in one direction: the snap in ComputeGains catches that direction; any other
            // spreads over the speakers equally through a single full-circle arc of the first two.
            starts.Add(0f);
            widths.Add(2f * MathF.PI);
            firsts.Add(order[0].Index);
            seconds.Add(order[1].Index);
            inverses.AddRange([float.NaN, 0f, 0f, 0f]);
        }

        start = starts.ToArray();
        width = widths.ToArray();
        a = firsts.ToArray();
        b = seconds.ToArray();
        inverse = inverses.ToArray();
    }

    // ---- Triangles --------------------------------------------------------------------------------------

    private void Triangles(Vector3 d, Span<float> gains)
    {
        var best = float.NegativeInfinity;
        var bestTriangle = 0;
        float b0 = 0f, b1 = 0f, b2 = 0f;
        var count = _triangles.Length / 3;
        for (var t = 0; t < count; t++)
        {
            var g0 = Vector3.Dot(d, _inverse[3 * t]);
            var g1 = Vector3.Dot(d, _inverse[3 * t + 1]);
            var g2 = Vector3.Dot(d, _inverse[3 * t + 2]);
            var min = MathF.Min(g0, MathF.Min(g1, g2));
            if (min > best)
            {
                best = min;
                bestTriangle = t;
                b0 = g0;
                b1 = g1;
                b2 = g2;
            }
        }

        Add(_triangles[3 * bestTriangle], MathF.Max(0f, b0), gains);
        Add(_triangles[3 * bestTriangle + 1], MathF.Max(0f, b1), gains);
        Add(_triangles[3 * bestTriangle + 2], MathF.Max(0f, b2), gains);
    }

    private void Add(int point, float gain, Span<float> gains)
    {
        if (gain <= 0f)
        {
            return;
        }

        if (point < _realCount)
        {
            gains[_channelOf[point]] += gain;
            return;
        }

        // An imaginary speaker's share goes to its real neighbours, its energy split evenly.
        var neighbours = _neighbours[point - _realCount];
        var each = gain / MathF.Sqrt(neighbours.Length);
        foreach (var n in neighbours)
        {
            gains[_channelOf[n]] += each;
        }
    }

    private static void Inverse(Vector3 a, Vector3 b, Vector3 c, out Vector3 ia, out Vector3 ib, out Vector3 ic)
    {
        // d = g0 a + g1 b + g2 c  =>  g0 = d.(b x c) / det, g1 = d.(c x a) / det, g2 = d.(a x b) / det.
        var (ax, ay, az) = ((double)a.X, (double)a.Y, (double)a.Z);
        var (bx, by, bz) = ((double)b.X, (double)b.Y, (double)b.Z);
        var (cx, cy, cz) = ((double)c.X, (double)c.Y, (double)c.Z);
        var bcx = by * cz - bz * cy; var bcy = bz * cx - bx * cz; var bcz = bx * cy - by * cx;
        var cax = cy * az - cz * ay; var cay = cz * ax - cx * az; var caz = cx * ay - cy * ax;
        var abx = ay * bz - az * by; var aby = az * bx - ax * bz; var abz = ax * by - ay * bx;
        var det = ax * bcx + ay * bcy + az * bcz;
        ia = new Vector3((float)(bcx / det), (float)(bcy / det), (float)(bcz / det));
        ib = new Vector3((float)(cax / det), (float)(cay / det), (float)(caz / det));
        ic = new Vector3((float)(abx / det), (float)(aby / det), (float)(abz / det));
    }

    // The convex hull of points on the unit sphere, as triangles (brute force: layouts are small). A face
    // is a plane through three points with every other point on one side; points on the same face plane
    // (four top speakers at one height) are triangulated as a fan round their centroid.
    private static List<(int, int, int)> Hull(List<Vector3> points)
    {
        const double eps = 1e-5;
        var n = points.Count;
        var faces = new List<(int, int, int)>();
        var seen = new HashSet<string>();
        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                for (var k = j + 1; k < n; k++)
                {
                    var pi = points[i];
                    var normal = Vector3.Cross(points[j] - pi, points[k] - pi);
                    var length = normal.Length();
                    if (length < 1e-6f)
                    {
                        continue;
                    }

                    normal /= length;
                    var above = false;
                    var below = false;
                    var coplanar = new List<int>();
                    for (var m = 0; m < n; m++)
                    {
                        double side = Vector3.Dot(normal, points[m] - pi);
                        if (side > eps)
                        {
                            above = true;
                        }
                        else if (side < -eps)
                        {
                            below = true;
                        }
                        else
                        {
                            coplanar.Add(m);
                        }
                    }

                    if (above && below)
                    {
                        continue;
                    }

                    var key = string.Join(",", coplanar);
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    if (coplanar.Count == 3)
                    {
                        faces.Add((coplanar[0], coplanar[1], coplanar[2]));
                        continue;
                    }

                    // A polygon: sort round its centroid in its plane, then fan.
                    var centroid = Vector3.Zero;
                    foreach (var m in coplanar)
                    {
                        centroid += points[m];
                    }

                    centroid /= coplanar.Count;
                    var u = Vector3.Normalize(points[coplanar[0]] - centroid);
                    var v = Vector3.Cross(normal, u);
                    var ring = coplanar
                        .OrderBy(m => Math.Atan2(Vector3.Dot(points[m] - centroid, v), Vector3.Dot(points[m] - centroid, u)))
                        .ToArray();
                    for (var f = 1; f + 1 < ring.Length; f++)
                    {
                        faces.Add((ring[0], ring[f], ring[f + 1]));
                    }
                }
            }
        }

        return faces;
    }

    // Whether the hull strictly contains the centre: every face plane has the centre on its inner side.
    private static bool ContainsOrigin(List<Vector3> points, List<(int, int, int)> faces)
    {
        if (faces.Count < 4)
        {
            return false;
        }

        foreach (var (a, b, c) in faces)
        {
            var normal = Vector3.Normalize(Vector3.Cross(points[b] - points[a], points[c] - points[a]));
            if (MathF.Abs(Vector3.Dot(normal, points[a])) < 1e-3f)
            {
                return false; // a face plane through the centre
            }
        }

        // With no face plane through the centre, the hull contains it if the triangles' central
        // projections tile the sphere: their solid angles sum to 4 pi.
        double total = 0.0;
        foreach (var (a, b, c) in faces)
        {
            total += SolidAngle(points[a], points[b], points[c]);
        }

        return Math.Abs(total - 4.0 * Math.PI) < 1e-3;
    }

    // The solid angle of the spherical triangle a, b, c (Van Oosterom and Strackee).
    private static double SolidAngle(Vector3 a, Vector3 b, Vector3 c)
    {
        double numerator = Vector3.Dot(a, Vector3.Cross(b, c));
        double denominator = 1.0 + Vector3.Dot(a, b) + Vector3.Dot(b, c) + Vector3.Dot(c, a);
        return 2.0 * Math.Atan2(Math.Abs(numerator), denominator);
    }
}
