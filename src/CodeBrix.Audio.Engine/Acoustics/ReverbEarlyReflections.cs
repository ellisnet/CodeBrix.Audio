using System.Numerics;

namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// The early reflections of a box room for one source and one listener, by the IMAGE-SOURCE method:
/// each wall mirrors the source, and the mirror image's distance and direction give that reflection's
/// delay, level and side. Every first-order image (6) and second-order image (18) - 24 taps - each
/// scaled by what its bounces leave per band (from the surfaces' materials) and by distance.
/// </summary>
/// <remarks>
/// Positions are room coordinates (see <see cref="AcousticRoom"/>). Delays are counted from the DIRECT
/// sound's arrival. Levels are either relative to the direct sound (a plain effect, whose dry signal is
/// the direct sound: <c>d_direct / d_image</c>) or absolute against an unattenuated send (a spatial
/// scene, whose distance law is 1/d from 1 m: <c>1 / max(d_image, 1)</c>). On two channels each tap is
/// panned by its direction in the listener's head; on any other count the taps are dealt round the
/// channels, which keeps them decorrelated. Their total energy is held to at most twice the direct
/// sound's (see <see cref="MaximumEnergyRatio"/>). A pattern is a reusable object: computing one
/// allocates nothing.
/// </remarks>
internal sealed class EarlyReflectionPattern
{
    /// <summary>The most taps a pattern has.</summary>
    public const int MaximumTaps = 24;

    public EarlyReflectionPattern(int channels)
    {
        Channels = Math.Max(1, channels);
        Delays = new int[MaximumTaps];
        Gains = new float[MaximumTaps * Channels];
        HighDeltas = new float[MaximumTaps * Channels];
    }

    public int Channels { get; }

    public int Count { get; private set; }

    /// <summary>Each tap's delay after the direct sound, samples (at least 1).</summary>
    public int[] Delays { get; }

    /// <summary>Each tap's gain on each channel (tap-major), for everything below the high crossover.</summary>
    public float[] Gains { get; }

    /// <summary>Each tap's extra gain for the high band (high gain minus <see cref="Gains"/>).</summary>
    public float[] HighDeltas { get; }

    /// <summary>The longest delay any tap has, samples.</summary>
    public int LongestDelay { get; private set; }

    /// <summary>Fills the pattern for a source and a listener in a location's box.</summary>
    /// <param name="location">The location (its box, surfaces, level and speed of sound).</param>
    /// <param name="source">The source, room coordinates.</param>
    /// <param name="listener">The listener, room coordinates.</param>
    /// <param name="worldToHead">The listener's inverse orientation (room axes are world axes).</param>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <param name="relativeToDirect">Levels relative to the direct sound (plain effect) rather than absolute (scene).</param>
    /// <param name="maximumDelay">Taps later than this many samples are left out.</param>
    /// <param name="trueDistance">
    /// For absolute levels: the source's real distance from the listener, when it may lie outside the box
    /// (it is moved inside for the geometry) - no reflection is then louder than the direct sound. 0 when
    /// both are inside.
    /// </param>
    public void Compute(AcousticLocation location, Vector3 source, Vector3 listener, Quaternion worldToHead,
        int sampleRate, bool relativeToDirect, int maximumDelay, float trueDistance = 0f)
    {
        Count = 0;
        LongestDelay = 0;
        var level = location.EarlyReflectionLevel;
        if (level <= 0f || location.Kind == AcousticLocationKind.None)
        {
            return;
        }

        var size = location.RoomSize;
        var margin = new Vector3(0.01f);
        source = Vector3.Clamp(source, margin, size - margin);
        listener = Vector3.Clamp(listener, margin, size - margin);
        var direct = MathF.Max(Vector3.Distance(source, listener), 0.01f);
        var c = location.SpeedOfSound;

        // Per axis: the image coordinate for 0, 1 (low wall / high wall) and 2 bounces.
        Span<float> xs = stackalloc float[5];
        Span<float> ys = stackalloc float[5];
        Span<float> zs = stackalloc float[5];
        Options(source.X, size.X, xs);
        Options(source.Y, size.Y, ys);
        Options(source.Z, size.Z, zs);

        for (var ix = 0; ix < 5; ix++)
        {
            for (var iy = 0; iy < 5; iy++)
            {
                for (var iz = 0; iz < 5; iz++)
                {
                    var order = Bounces(ix) + Bounces(iy) + Bounces(iz);
                    if (order == 0 || order > 2 || Count == MaximumTaps)
                    {
                        continue;
                    }

                    var image = new Vector3(xs[ix], ys[iy], zs[iz]);
                    var reflection = AcousticBands.One;
                    reflection = Reflect(location, reflection, ix, 0);
                    reflection = Reflect(location, reflection, iy, 2);
                    reflection = Reflect(location, reflection, iz, 4);
                    if (reflection.Mid <= 1e-4f && reflection.High <= 1e-4f)
                    {
                        continue;
                    }

                    var offset = image - listener;
                    var distance = offset.Length();
                    var delay = (int)MathF.Round((distance - direct) / c * sampleRate);
                    if (delay > maximumDelay)
                    {
                        continue;
                    }

                    delay = Math.Max(1, delay);
                    var spread = relativeToDirect ? direct / distance : 1f / MathF.Max(distance, MathF.Max(1f, trueDistance));
                    var mid = level * spread * reflection.Mid;
                    var high = level * spread * reflection.High;

                    var t = Count;
                    Delays[t] = delay;
                    LongestDelay = Math.Max(LongestDelay, delay);
                    var head = Vector3.Transform(offset / distance, worldToHead);
                    for (var ch = 0; ch < Channels; ch++)
                    {
                        float pan;
                        if (Channels == 2)
                        {
                            var p = Math.Clamp(head.X, -1f, 1f);
                            pan = MathF.Sqrt(ch == 0 ? (1f - p) * 0.5f : (1f + p) * 0.5f);
                        }
                        else
                        {
                            pan = Channels == 1 || t % Channels == ch ? 1f : 0f;
                        }

                        Gains[t * Channels + ch] = mid * pan;
                        HighDeltas[t * Channels + ch] = (high - mid) * pan;
                    }

                    Count++;
                }
            }
        }

        // In a small, hard box dozens of reflections arrive within a few milliseconds and, the box being
        // perfect, many of them at exactly the same moment. Real rooms are uneven and furnished, so the
        // reflections' total energy is held to at most twice the direct sound's.
        var directLevel = relativeToDirect ? 1f : 1f / MathF.Max(1f, MathF.Max(direct, trueDistance));
        var total = 0f;
        for (var i = 0; i < Count * Channels; i++)
        {
            total += Gains[i] * Gains[i];
        }

        var limit = MaximumEnergyRatio * directLevel * directLevel * (Channels == 2 ? 2f : 1f);
        if (total > limit)
        {
            var scale = MathF.Sqrt(limit / total);
            for (var i = 0; i < Count * Channels; i++)
            {
                Gains[i] *= scale;
                HighDeltas[i] *= scale;
            }
        }
    }

    /// <summary>The most energy all the early reflections together may carry, relative to the direct sound's.</summary>
    public const float MaximumEnergyRatio = 2f;

    // 0: no bounce; 1: off the low wall; 2: off the high wall; 3 and 4: off both.
    private static int Bounces(int option) => option == 0 ? 0 : option <= 2 ? 1 : 2;

    private static void Options(float p, float length, Span<float> o)
    {
        o[0] = p;
        o[1] = -p;
        o[2] = 2f * length - p;
        o[3] = p + 2f * length;
        o[4] = p - 2f * length;
    }

    private static AcousticBands Reflect(AcousticLocation location, AcousticBands bands, int option, int lowSurface) => option switch
    {
        0 => bands,
        1 => bands.Scale(location.SurfaceReflection(lowSurface)),
        2 => bands.Scale(location.SurfaceReflection(lowSurface + 1)),
        _ => bands.Scale(location.SurfaceReflection(lowSurface)).Scale(location.SurfaceReflection(lowSurface + 1)),
    };
}

/// <summary>
/// Renders early-reflection patterns from one signal: a line of the signal and a line of its high band
/// (above the high crossover), read at each tap's delay with its gains. Two patterns can be rendered
/// from the same line at once, each with its own gain ramp - a crossfade between locations, or between
/// an old and a new pattern when something moved. Allocates only in its constructor.
/// </summary>
internal sealed class EarlyReflectionRenderer
{
    private readonly ReverbDelayLine _full;
    private readonly ReverbDelayLine _high;
    private ReverbOnePole _split;

    /// <summary>Creates a renderer.</summary>
    /// <param name="sampleRate">The rate, Hz.</param>
    /// <param name="maximumDelay">The longest tap delay, samples.</param>
    /// <param name="highCrossoverHz">Where the high band starts.</param>
    public EarlyReflectionRenderer(int sampleRate, int maximumDelay, float highCrossoverHz)
    {
        _full = new ReverbDelayLine(maximumDelay);
        _high = new ReverbDelayLine(maximumDelay);
        _split.A = ReverbOnePole.Coefficient(highCrossoverHz, sampleRate);
    }

    /// <summary>The longest tap delay it can render, samples.</summary>
    public int MaximumDelay => _full.MaximumDelay;

    /// <summary>Clears the lines.</summary>
    public void Clear()
    {
        _full.Clear();
        _high.Clear();
        _split.State = 0f;
    }

    /// <summary>
    /// Takes over another renderer's history - its lines and its band split - so that a longer renderer
    /// swapped in for it carries the reflections on without a gap. Audio thread; allocates nothing.
    /// </summary>
    /// <param name="older">The renderer being replaced.</param>
    public void ContinueFrom(EarlyReflectionRenderer older)
    {
        _full.CopyHistoryFrom(older._full);
        _high.CopyHistoryFrom(older._high);
        _split.State = older._split.State;
    }

    /// <summary>
    /// Pushes a block of the signal and ADDS the reflections of each pattern given to
    /// <paramref name="outputs"/> (one array per channel, from <paramref name="offset"/>), each pattern's
    /// gain gliding linearly from its start to its end value across the block.
    /// </summary>
    public void Render(ReadOnlySpan<float> input, float[][] outputs, int offset, ReadOnlySpan<EarlyReflectionPatternGain> patterns)
    {
        var n = input.Length;
        for (var i = 0; i < n; i++)
        {
            var x = input[i];
            var low = _split.Process(x);
            _full.Push(x);
            _high.Push(x - low);

            var t = (i + 1) / (float)n;
            foreach (var p in patterns)
            {
                if (p.Pattern != null && p.Pattern.Count > 0 && (p.Start != 0f || p.End != 0f))
                {
                    Accumulate(p.Pattern, p.Start + (p.End - p.Start) * t, outputs, offset + i);
                }
            }
        }
    }

    private void Accumulate(EarlyReflectionPattern pattern, float gain, float[][] outputs, int index)
    {
        var channels = Math.Min(pattern.Channels, outputs.Length);
        for (var tap = 0; tap < pattern.Count; tap++)
        {
            var delay = Math.Min(pattern.Delays[tap], _full.MaximumDelay);
            var full = _full.Read(delay) * gain;
            var high = _high.Read(delay) * gain;
            var baseIndex = tap * pattern.Channels;
            for (var ch = 0; ch < channels; ch++)
            {
                outputs[ch][index] += pattern.Gains[baseIndex + ch] * full + pattern.HighDeltas[baseIndex + ch] * high;
            }
        }
    }
}

/// <summary>A pattern to render and its gain, gliding from <see cref="Start"/> to <see cref="End"/> across a block.</summary>
internal struct EarlyReflectionPatternGain
{
    public EarlyReflectionPattern? Pattern;
    public float Start;
    public float End;

    public EarlyReflectionPatternGain(EarlyReflectionPattern? pattern, float start, float end)
    {
        Pattern = pattern;
        Start = start;
        End = end;
    }
}
