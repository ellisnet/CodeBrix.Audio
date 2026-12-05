using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// A set of fixed-direction "virtual loudspeakers" rendered to the two ears through the HRTF seam - one
/// <see cref="HrtfRenderer"/> per speaker, so the analytic head and any measured HRTF (a SOFA file) both
/// work - plus a DIRECT feed that reaches both ears unplaced, delayed by the renderers' latency so it
/// stays lined up with them. Shared by the Ambisonic binaural decoder and virtual surround.
/// </summary>
/// <remarks>
/// <para>
/// The speakers' directions are in the frame the caller gives: each block may be rendered with a head
/// orientation (head to world), and the speakers are then held fixed in the world (head tracking).
/// </para>
/// <para>
/// CHANGING MODEL. A new model's renderers are created on the control thread
/// (<see cref="QueueModel"/>). The audio thread then fades the whole output down over a short time
/// (<see cref="SwitchFadeFrames"/>), swaps renderers - and the direct feed's delay to the new latency -
/// while it is silent, and fades back up: a brief dip, never a click, and no comb between two models of
/// different latency.
/// </para>
/// <para>Audio thread: <see cref="Render"/> allocates nothing.</para>
/// </remarks>
internal sealed class VirtualSpeakerBank
{
    private sealed class Pending
    {
        public HrtfRenderer[] Renderers;
        public float[] DirectLine;
    }

    private readonly Vector3[] directions;
    private readonly float distance;
    private readonly int sampleRate;
    private readonly int maxFrames;
    private HrtfRenderer[] renderers;
    private Pending pending;
    private float[] directLine;
    private int directMask;
    private int directPosition;
    private int latency;
    private float level = 1f;
    private int phase; // 0 steady, 1 fading out, 2 fading in

    public VirtualSpeakerBank(Vector3[] directions, float distance, HrtfModel model, int sampleRate, int maxFrames)
    {
        this.directions = (Vector3[])directions.Clone();
        this.distance = distance;
        this.sampleRate = sampleRate;
        this.maxFrames = maxFrames;
        Feeds = new float[directions.Length][];
        for (int i = 0; i < directions.Length; i++)
        {
            Feeds[i] = new float[maxFrames];
        }
        Direct = new float[maxFrames];
        renderers = CreateRenderers(model);
        latency = MaxLatency(renderers);
        directLine = new float[LineLength(latency)];
        directMask = directLine.Length - 1;
        SwitchFadeFrames = Math.Max(1, (int)Math.Round(0.01 * sampleRate));
    }

    /// <summary>Gets the number of virtual speakers.</summary>
    public int Count => directions.Length;

    /// <summary>Gets the per-speaker input buffers for the next <see cref="Render"/> (the caller fills the first frames of each).</summary>
    public float[][] Feeds { get; }

    /// <summary>Gets the direct feed's buffer: reaches both ears unplaced, lined up with the speakers.</summary>
    public float[] Direct { get; }

    /// <summary>Gets the renderers' current latency, frames.</summary>
    public int LatencyFrames => Volatile.Read(ref latency);

    /// <summary>Gets how long the output fades down (and back up) around a change of model, frames.</summary>
    public int SwitchFadeFrames { get; }

    /// <summary>Creates renderers from a new model (control thread; allocates) and hands them over.</summary>
    public void QueueModel(HrtfModel model)
    {
        var created = CreateRenderers(model);
        int needed = LineLength(MaxLatency(created));
        var current = Volatile.Read(ref directLine);
        Volatile.Write(ref pending, new Pending
        {
            Renderers = created,
            DirectLine = current.Length >= needed ? null : new float[needed],
        });
    }

    /// <summary>
    /// Renders one block: every speaker's feed through its renderer and the direct feed, ADDED to the two
    /// ears. Audio thread.
    /// </summary>
    /// <param name="frames">The block length (at most the maximum given at construction).</param>
    /// <param name="headOrientation">The listener's head orientation (head to world); identity keeps the speakers fixed to the head.</param>
    /// <param name="useDirect">Whether the direct feed holds anything this block.</param>
    /// <param name="left">The left ear, added to.</param>
    /// <param name="right">The right ear, added to.</param>
    /// <param name="scratchLeft">Scratch, at least <paramref name="frames"/> long.</param>
    /// <param name="scratchRight">Scratch, at least <paramref name="frames"/> long.</param>
    public void Render(int frames, Quaternion headOrientation, bool useDirect, Span<float> left, Span<float> right,
        Span<float> scratchLeft, Span<float> scratchRight)
    {
        if (phase == 0 && Volatile.Read(ref pending) != null)
        {
            phase = 1;
        }

        Span<float> l = scratchLeft.Slice(0, frames);
        Span<float> r = scratchRight.Slice(0, frames);
        l.Clear();
        r.Clear();

        Quaternion inverse = Quaternion.Conjugate(headOrientation);
        bool rotate = headOrientation != Quaternion.Identity;
        for (int s = 0; s < renderers.Length; s++)
        {
            Vector3 d = rotate ? Vector3.Transform(directions[s], inverse) : directions[s];
            renderers[s].Process(Feeds[s].AsSpan(0, frames), new HrtfRenderParameters(d, distance), l, r);
        }

        // The direct feed, through its alignment delay (written every block so its history is whole).
        int delay = latency;
        for (int i = 0; i < frames; i++)
        {
            directPosition = (directPosition + 1) & directMask;
            directLine[directPosition] = useDirect ? Direct[i] : 0f;
            float value = directLine[(directPosition - delay) & directMask];
            l[i] += value;
            r[i] += value;
        }

        if (phase == 0)
        {
            for (int i = 0; i < frames; i++)
            {
                left[i] += l[i];
                right[i] += r[i];
            }
            return;
        }

        float step = 1f / SwitchFadeFrames;
        for (int i = 0; i < frames; i++)
        {
            if (phase == 1)
            {
                level = Math.Max(0f, level - step);
            }
            else if (phase == 2)
            {
                level = Math.Min(1f, level + step);
            }
            left[i] += l[i] * level;
            right[i] += r[i] * level;
        }

        if (phase == 1 && level == 0f)
        {
            Swap();
            phase = 2;
        }
        else if (phase == 2 && level == 1f)
        {
            phase = 0;
        }
    }

    private void Swap()
    {
        var next = Interlocked.Exchange(ref pending, null);
        if (next == null)
        {
            return;
        }
        foreach (var renderer in next.Renderers)
        {
            renderer.Reset();
        }
        if (next.DirectLine != null && next.DirectLine.Length > directLine.Length)
        {
            int toMask = next.DirectLine.Length - 1;
            for (int k = 0; k < directLine.Length; k++)
            {
                next.DirectLine[(directPosition - k) & toMask] = directLine[(directPosition - k) & directMask];
            }
            Volatile.Write(ref directLine, next.DirectLine);
            directMask = next.DirectLine.Length - 1;
        }
        renderers = next.Renderers;
        Volatile.Write(ref latency, MaxLatency(renderers));
    }

    private HrtfRenderer[] CreateRenderers(HrtfModel model)
    {
        var setup = new HrtfRendererSetup(sampleRate, maxFrames);
        var created = new HrtfRenderer[directions.Length];
        for (int i = 0; i < created.Length; i++)
        {
            created[i] = model.CreateRenderer(setup)
                ?? throw new InvalidOperationException($"The head-related model '{model.Name}' returned no renderer.");
            if (created[i].LatencyFrames < 0)
            {
                throw new InvalidOperationException($"The head-related model '{model.Name}' reported a negative latency.");
            }
        }
        return created;
    }

    private static int MaxLatency(HrtfRenderer[] set)
    {
        int max = 0;
        foreach (var renderer in set)
        {
            max = Math.Max(max, renderer.LatencyFrames);
        }
        return max;
    }

    private static int LineLength(int latency) =>
        (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(latency + 1, 64));
}
