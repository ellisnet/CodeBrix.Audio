using System;
using System.Numerics;
using System.Threading;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// The headphone output stage: every emitter through its own <see cref="HrtfRenderer"/> into a
/// stereo bus; unspatialised sound goes to both ears, delayed by the renderer's latency so a
/// spatial-blend crossfade does not comb.
/// </summary>
internal sealed class BinauralOutputStage : SpatialOutputStage
{
    private readonly int sampleRate;
    private readonly int subBlock;
    private readonly int crossfadeFrames;
    private readonly float[] left;
    private readonly float[] right;
    private readonly float[] scratch;
    private HrtfModel model;

    public BinauralOutputStage(HrtfModel model, int sampleRate, int subBlock, double crossfadeSeconds)
    {
        this.model = model;
        this.sampleRate = sampleRate;
        this.subBlock = subBlock;
        crossfadeFrames = Math.Max(1, (int)Math.Round(crossfadeSeconds * sampleRate));
        left = new float[subBlock];
        right = new float[subBlock];
        scratch = new float[subBlock];
    }

    public override int Channels => 2;

    public HrtfModel Model => Volatile.Read(ref model);

    public override EmitterOutputPath CreatePath() => new Path(this, CreateRenderer(Model));

    public override void BeginSubBlock(int frames)
    {
        Array.Clear(left, 0, frames);
        Array.Clear(right, 0, frames);
    }

    public override void EndSubBlock(Span<float> output, int frames, float gainStart, float gainEnd)
    {
        float step = (gainEnd - gainStart) / frames;
        for (int i = 0; i < frames; i++)
        {
            float g = gainStart + step * (i + 1);
            output[2 * i] = left[i] * g;
            output[2 * i + 1] = right[i] * g;
        }
    }

    public override void AddBed(float[][] channels, int frames)
    {
        float[] l = channels[0];
        float[] r = channels.Length > 1 ? channels[1] : channels[0];
        for (int i = 0; i < frames; i++)
        {
            left[i] += l[i];
            right[i] += r[i];
        }
    }

    public override void ChangeModel(HrtfModel newModel, ReadOnlySpan<EmitterOutputPath> paths)
    {
        Volatile.Write(ref model, newModel);
        foreach (var path in paths)
        {
            ((Path)path).Queue(CreateRenderer(newModel));
        }
    }

    private HrtfRenderer CreateRenderer(HrtfModel from)
    {
        var renderer = from.CreateRenderer(new HrtfRendererSetup(sampleRate, subBlock));
        if (renderer == null)
        {
            throw new InvalidOperationException($"The head-related model '{from.Name}' returned no renderer.");
        }
        if (renderer.LatencyFrames < 0)
        {
            throw new InvalidOperationException($"The head-related model '{from.Name}' reported a negative latency.");
        }
        return renderer;
    }

    // How long the path's latency takes to move when a model with another latency takes over: two read
    // taps of the same delay line crossfaded over this long (10 ms, at most the model crossfade).
    private int ShiftFrames => Math.Max(1, Math.Min(crossfadeFrames, (int)Math.Round(0.01 * sampleRate)));

    private sealed class Pending
    {
        public HrtfRenderer Renderer;
        public float[] DryLine;
        public float[] InputLine;
    }

    // A read position that may be gliding from one delay to another: two taps crossfaded linearly.
    private struct Tap
    {
        public int From;
        public int To;
        public int Done;
        public int Length;

        public static Tap At(int delay) => new Tap { From = delay, To = delay, Done = 1, Length = 1 };

        public bool Moving => From != To;

        public int Longest => Math.Max(From, To);

        public void MoveTo(int delay, int length)
        {
            if (Moving && delay == To)
            {
                return; // already on its way there
            }
            From = Moving ? To : From; // a move in progress is cut short (only when silent)
            To = delay;
            Done = 0;
            Length = Math.Max(1, length);
            if (From == To)
            {
                Done = Length;
            }
        }

        public float Weight(int i) => Math.Min(1f, (Done + i + 1) / (float)Length);

        public void Advance(int frames)
        {
            if (!Moving)
            {
                return;
            }
            Done += frames;
            if (Done >= Length)
            {
                From = To;
            }
        }
    }

    /// <remarks>
    /// <para>
    /// CHANGING MODEL. Two models usually have different latencies (the analytic head 20 frames at
    /// 48 kHz, a measured HRTF anything from a few frames to several hundred), so the path's latency has
    /// to move, and a move in time can only be a jump (a click), a crossfade between the two times, or a
    /// glide in pitch. The path keeps every jump out and confines the crossfade between two times to a
    /// short window (<see cref="ShiftFrames"/>, 10 ms):
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// During the model crossfade the two renderers are TIME-ALIGNED: the one with the lower latency
    /// reads its input from a delay line, delayed by the difference, so the old and new outputs are
    /// summed with the same bulk delay and do not comb.
    /// </description></item>
    /// <item><description>
    /// The latency moves by crossfading two read taps of a delay line: at the START of the model
    /// crossfade when the new latency is longer (the old renderer's input tap moves out to the
    /// difference while it is still loud and the new one is still quiet), at its END when the new
    /// latency is shorter (the new renderer's input tap moves back to zero once the old one has gone).
    /// The unspatialised share's read position moves in the same window between the same two
    /// latencies, so it never jumps and stays lined up with the spatial share.
    /// </description></item>
    /// </list>
    /// <para>
    /// In steady state (one renderer, no move in progress) the path does exactly what it did before
    /// these delay lines existed: the renderer gets the input as it is and the unspatialised share is
    /// read at the renderer's latency.
    /// </para>
    /// </remarks>
    private sealed class Path : EmitterOutputPath
    {
        private readonly BinauralOutputStage stage;
        private HrtfRenderer current;
        private Tap currentTap;
        private HrtfRenderer fading;
        private Tap fadingTap;
        private int fadeDone;
        private Pending pending;
        private float[] dryLine;
        private int dryMask;
        private int dryPosition;
        private Tap dryTap;
        private float[] inputLine;
        private int inputMask;
        private int inputPosition;
        private bool wasSpatialActive;
        private Pending waiting;
        private int inputHistory;
        private int dryHistory;

        public Path(BinauralOutputStage stage, HrtfRenderer renderer)
        {
            this.stage = stage;
            current = renderer;
            currentTap = Tap.At(0);
            dryLine = DryLineFor(renderer.LatencyFrames, null);
            dryMask = dryLine.Length - 1;
            dryTap = Tap.At(renderer.LatencyFrames);
            inputLine = InputLineFor(renderer.LatencyFrames, stage.subBlock, null);
            inputMask = inputLine.Length - 1;
        }

        public override int TailFrames
        {
            get
            {
                int latency = current.LatencyFrames + currentTap.Longest;
                if (fading != null)
                {
                    latency = Math.Max(latency, fading.LatencyFrames + fadingTap.Longest);
                }
                return Math.Max(latency, dryTap.Longest) + stage.subBlock * 4;
            }
        }

        public override void AddBed(float[][] channels, int frames) => stage.AddBed(channels, frames);

        // Control thread.
        public void Queue(HrtfRenderer renderer)
        {
            var next = new Pending
            {
                Renderer = renderer,
                DryLine = DryLineFor(renderer.LatencyFrames, Volatile.Read(ref dryLine)),
                InputLine = InputLineFor(renderer.LatencyFrames, stage.subBlock, Volatile.Read(ref inputLine)),
            };
            Volatile.Write(ref pending, next);
        }

        private static float[] DryLineFor(int latency, float[] existing)
        {
            int needed = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(latency + 1, 64));
            return existing != null && existing.Length >= needed ? null : new float[needed];
        }

        // The input line is written a whole sub-block ahead of its reads, so it needs the sub-block too.
        private static float[] InputLineFor(int latency, int subBlock, float[] existing)
        {
            int needed = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(latency + subBlock + 1, 64));
            return existing != null && existing.Length >= needed ? null : new float[needed];
        }

        // Moves a circular line's history into a longer one, keeping every sample at the same distance
        // behind the write position (audio thread; no allocation).
        private static void Grow(float[] from, int fromMask, float[] to, int position)
        {
            int toMask = to.Length - 1;
            for (int k = 0; k < from.Length; k++)
            {
                to[(position - k) & toMask] = from[(position - k) & fromMask];
            }
        }

        private bool Busy => fading != null || currentTap.Moving || currentTap.From != 0 || dryTap.Moving;

        // Takes a queued model, when the delay lines hold enough history for the move it needs: a
        // longer line installed just now holds only what the shorter one did, and reading further back
        // than the history goes would play silence. Until then the model waits (a few milliseconds).
        private void TakePending(int frames, bool unspatialisedActive)
        {
            var fresh = Interlocked.Exchange(ref pending, null);
            var next = fresh ?? waiting;
            if (next == null)
            {
                return;
            }
            if (next.DryLine != null)
            {
                if (next.DryLine.Length > dryLine.Length)
                {
                    Grow(dryLine, dryMask, next.DryLine, dryPosition);
                    dryHistory = Math.Min(dryHistory, dryLine.Length);
                    dryLine = next.DryLine;
                    dryMask = dryLine.Length - 1;
                }
                next.DryLine = null;
            }
            if (next.InputLine != null)
            {
                if (next.InputLine.Length > inputLine.Length)
                {
                    Grow(inputLine, inputMask, next.InputLine, inputPosition);
                    inputHistory = Math.Min(inputHistory, inputLine.Length);
                    inputLine = next.InputLine;
                    inputMask = inputLine.Length - 1;
                }
                next.InputLine = null;
            }

            int oldLatency = current.LatencyFrames;
            int newLatency = next.Renderer.LatencyFrames;
            bool ready = inputHistory >= Math.Abs(newLatency - oldLatency) + frames
                && (!unspatialisedActive || newLatency <= oldLatency || dryHistory > newLatency);
            if (!ready)
            {
                waiting = next;
                return;
            }
            waiting = null;

            int shift = stage.ShiftFrames;
            next.Renderer.Reset();
            if (wasSpatialActive)
            {
                fading = current;
                fadeDone = 0;
                if (newLatency >= oldLatency)
                {
                    // The new renderer is the later one: the old one's input moves out to match it now,
                    // while the new one is still quiet; the unspatialised share moves with it.
                    fadingTap = currentTap;
                    fadingTap.MoveTo(newLatency - oldLatency, shift);
                    currentTap = Tap.At(0);
                    dryTap.MoveTo(newLatency, shift);
                }
                else
                {
                    // The new renderer is the earlier one: it is delayed to match the old one until the
                    // old one has gone (then its delay is taken out; see Render).
                    fadingTap = currentTap;
                    currentTap = Tap.At(oldLatency - newLatency);
                }
            }
            else
            {
                currentTap = Tap.At(0);
                dryTap.MoveTo(newLatency, shift);
            }
            current = next.Renderer;
        }

        // A renderer's input for this sub-block: the input line read through its tap and, during a model
        // crossfade, scaled by the crossfade gain AS IT WAS when that sample entered the line - so the two
        // renderers' gains are complementary where their outputs meet (both at the same total delay), not
        // where their inputs leave. `done` counts the crossfade's frames before this sub-block; `total`
        // is its length (0 for no crossfade).
        private void Feed(Span<float> into, int n, int basePosition, ref Tap tap, int done, int total, bool fadeIn)
        {
            float[] line = inputLine;
            int mask = inputMask;
            for (int i = 0; i < n; i++)
            {
                int position = basePosition + i + 1;
                float x = line[(position - tap.From) & mask] * Gain(done + i + 1 - tap.From, total, fadeIn);
                if (tap.Moving)
                {
                    float y = line[(position - tap.To) & mask] * Gain(done + i + 1 - tap.To, total, fadeIn);
                    x += (y - x) * tap.Weight(i);
                }
                into[i] = x;
            }
            tap.Advance(n);
        }

        private static float Gain(int elapsed, int total, bool fadeIn)
        {
            if (total <= 0)
            {
                return 1f;
            }
            float f = Math.Clamp(elapsed / (float)total, 0f, 1f);
            return fadeIn ? f : 1f - f;
        }

        public override void Render(ReadOnlySpan<float> spatial, bool spatialActive, ReadOnlySpan<float> unspatialised, bool unspatialisedActive,
            in HrtfRenderParameters target)
        {
            int n = spatial.Length;
            Span<float> left = stage.left.AsSpan(0, n);
            Span<float> right = stage.right.AsSpan(0, n);

            if (!Busy)
            {
                TakePending(n, unspatialisedActive);
            }

            // The spatial input's history, for renderers that read it delayed.
            int inputBase = inputPosition;
            for (int i = 0; i < n; i++)
            {
                inputPosition = (inputPosition + 1) & inputMask;
                inputLine[inputPosition] = spatialActive ? spatial[i] : 0f;
            }
            inputHistory = Math.Min(inputHistory + n, 1 << 30);

            if (spatialActive)
            {
                if (!wasSpatialActive)
                {
                    current.Reset();
                }
                Span<float> scratch = stage.scratch.AsSpan(0, n);
                if (fading != null)
                {
                    int total = stage.crossfadeFrames;
                    Feed(scratch, n, inputBase, ref fadingTap, fadeDone, total, fadeIn: false);
                    fading.Process(scratch, target, left, right);
                    Feed(scratch, n, inputBase, ref currentTap, fadeDone, total, fadeIn: true);
                    current.Process(scratch, target, left, right);
                    fadeDone += n;
                    if (fadeDone >= total + Math.Max(fadingTap.Longest, currentTap.Longest))
                    {
                        fading = null;
                        if (currentTap.From != 0)
                        {
                            // The old renderer has gone: the new one's delay comes out, and the unspatialised
                            // share moves to the new latency in the same window.
                            currentTap.MoveTo(0, stage.ShiftFrames);
                            dryTap.MoveTo(current.LatencyFrames, stage.ShiftFrames);
                        }
                    }
                }
                else if (currentTap.Moving || currentTap.From != 0)
                {
                    Feed(scratch, n, inputBase, ref currentTap, 0, 0, fadeIn: true);
                    current.Process(scratch, target, left, right);
                }
                else
                {
                    current.Process(spatial, target, left, right);
                }
            }
            else
            {
                fading = null;
                if (currentTap.Moving || currentTap.From != 0)
                {
                    // Silent: the delay can go at once.
                    currentTap = Tap.At(0);
                    dryTap.MoveTo(current.LatencyFrames, stage.ShiftFrames);
                }
            }
            wasSpatialActive = spatialActive;

            if (unspatialisedActive)
            {
                if (dryTap.Moving)
                {
                    for (int i = 0; i < n; i++)
                    {
                        dryPosition = (dryPosition + 1) & dryMask;
                        dryLine[dryPosition] = unspatialised[i];
                        float value = dryLine[(dryPosition - dryTap.From) & dryMask];
                        value += (dryLine[(dryPosition - dryTap.To) & dryMask] - value) * dryTap.Weight(i);
                        left[i] += value;
                        right[i] += value;
                    }
                }
                else
                {
                    int latency = dryTap.From;
                    for (int i = 0; i < n; i++)
                    {
                        dryPosition = (dryPosition + 1) & dryMask;
                        dryLine[dryPosition] = unspatialised[i];
                        float value = dryLine[(dryPosition - latency) & dryMask];
                        left[i] += value;
                        right[i] += value;
                    }
                }
            }
            if (unspatialisedActive)
            {
                dryHistory = Math.Min(dryHistory + n, 1 << 30);
            }
            dryTap.Advance(n);
        }
    }
}
