using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// The loudspeaker output stage: every emitter panned onto a <see cref="SpeakerLayout"/> by the shared 3D
/// panner (<see cref="SpeakerPanner"/>) from its direction in the listener's frame, with the gains glided
/// per sample across each sub-block; unspatialised sound comes from straight ahead; LFE channels are
/// silent unless the scene sends to them.
/// </summary>
/// <remarks>
/// Beds (a location's reverb, an emitter's early reflections) are mapped onto the layout's non-LFE
/// speakers: one channel per speaker when the bed has exactly that many (a location's reverb is built
/// with one decorrelated channel per speaker, scaled so its total energy matches the stereo reverb's);
/// a stereo bed by side, each speaker taking the left and right channels by its own left-right position
/// with the pan law the early reflections use; a mono bed spread evenly.
/// </remarks>
internal sealed class SpeakerOutputStage : SpatialOutputStage
{
    private readonly SpeakerPanner panner;
    private readonly int subBlock;
    private readonly int channels;
    private readonly int[] speakers;      // non-LFE channel indices
    private readonly int[] lfeChannels;
    private readonly float[][] bus;
    private readonly float[] lfeBus;
    private readonly float[] centre;      // gains for straight ahead (the unspatialised share)
    private readonly float[] sideLeft;    // per non-LFE speaker: its share of a stereo bed's left channel
    private readonly float[] sideRight;
    private readonly float bedScale;      // for a bed with one channel per speaker
    private readonly float lfeLevel;
    private readonly float b0, b1, b2, a1, a2; // the LFE low-pass (second-order Butterworth)
    private float z1, z2;
    private bool lfeUsed;

    public SpeakerOutputStage(SpeakerLayout layout, int sampleRate, int subBlock, float lfeLevel, float lfeCrossoverHz)
    {
        panner = new SpeakerPanner(layout);
        this.subBlock = subBlock;
        this.lfeLevel = lfeLevel;
        channels = layout.ChannelCount;
        bus = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            bus[ch] = new float[subBlock];
        }
        lfeBus = new float[subBlock];

        int lfeCount = layout.LfeCount;
        speakers = new int[channels - lfeCount];
        lfeChannels = new int[lfeCount];
        for (int ch = 0, s = 0, l = 0; ch < channels; ch++)
        {
            if (layout.Speakers[ch].IsLfe)
            {
                lfeChannels[l++] = ch;
            }
            else
            {
                speakers[s++] = ch;
            }
        }

        centre = panner.ComputeGains(-Vector3.UnitZ);

        sideLeft = new float[speakers.Length];
        sideRight = new float[speakers.Length];
        double sumLeft = 0.0, sumRight = 0.0;
        for (int s = 0; s < speakers.Length; s++)
        {
            float p = Math.Clamp(layout.Speakers[speakers[s]].Direction.X, -1f, 1f);
            sideLeft[s] = MathF.Sqrt((1f - p) * 0.5f);
            sideRight[s] = MathF.Sqrt((1f + p) * 0.5f);
            sumLeft += sideLeft[s] * sideLeft[s];
            sumRight += sideRight[s] * sideRight[s];
        }
        for (int s = 0; s < speakers.Length; s++)
        {
            sideLeft[s] = sumLeft > 0.0 ? (float)(sideLeft[s] / Math.Sqrt(sumLeft)) : 0f;
            sideRight[s] = sumRight > 0.0 ? (float)(sideRight[s] / Math.Sqrt(sumRight)) : 0f;
        }
        bedScale = speakers.Length > 2 ? MathF.Sqrt(2f / speakers.Length) : 1f;

        // Bilinear-transformed second-order Butterworth low-pass.
        double w = Math.Tan(Math.PI * Math.Min(lfeCrossoverHz, 0.45 * sampleRate) / sampleRate);
        double norm = 1.0 / (1.0 + Math.Sqrt(2.0) * w + w * w);
        b0 = (float)(w * w * norm);
        b1 = 2f * b0;
        b2 = b0;
        a1 = (float)(2.0 * (w * w - 1.0) * norm);
        a2 = (float)((1.0 - Math.Sqrt(2.0) * w + w * w) * norm);
    }

    public override int Channels => channels;

    /// <summary>One decorrelated reverb channel per speaker (at most 16, the reverb's limit).</summary>
    public override int BedChannels => Math.Clamp(speakers.Length, 1, 16);

    public SpeakerLayout Layout => panner.Layout;

    public override EmitterOutputPath CreatePath() => new Path(this);

    public override void BeginSubBlock(int frames)
    {
        for (int ch = 0; ch < channels; ch++)
        {
            Array.Clear(bus[ch], 0, frames);
        }
        if (lfeUsed)
        {
            Array.Clear(lfeBus, 0, frames);
        }
        lfeUsed = false;
    }

    public override void EndSubBlock(Span<float> output, int frames, float gainStart, float gainEnd)
    {
        if (lfeLevel > 0f && lfeChannels.Length > 0)
        {
            float level = lfeLevel / MathF.Sqrt(lfeChannels.Length);
            for (int i = 0; i < frames; i++)
            {
                float x = lfeUsed ? lfeBus[i] : 0f;
                float y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                y *= level;
                foreach (int ch in lfeChannels)
                {
                    bus[ch][i] = y;
                }
            }
            if (MathF.Abs(z1) < 1e-25f && MathF.Abs(z2) < 1e-25f)
            {
                z1 = z2 = 0f;
            }
        }

        float step = (gainEnd - gainStart) / frames;
        for (int i = 0; i < frames; i++)
        {
            float g = gainStart + step * (i + 1);
            int o = i * channels;
            for (int ch = 0; ch < channels; ch++)
            {
                output[o + ch] = bus[ch][i] * g;
            }
        }
    }

    public override void AddBed(float[][] bed, int frames)
    {
        int n = speakers.Length;
        if (n == 0)
        {
            return;
        }
        if (bed.Length == n)
        {
            for (int s = 0; s < n; s++)
            {
                float[] from = bed[s];
                float[] to = bus[speakers[s]];
                for (int i = 0; i < frames; i++)
                {
                    to[i] += from[i] * bedScale;
                }
            }
            return;
        }
        if (bed.Length == 2)
        {
            float[] l = bed[0];
            float[] r = bed[1];
            for (int s = 0; s < n; s++)
            {
                float wl = sideLeft[s];
                float wr = sideRight[s];
                float[] to = bus[speakers[s]];
                for (int i = 0; i < frames; i++)
                {
                    to[i] += l[i] * wl + r[i] * wr;
                }
            }
            return;
        }

        // A mono bed, or any other count: dealt round the speakers, each bed channel's energy split evenly
        // over the speakers it goes to.
        int count = bed.Length;
        for (int s = 0; s < n; s++)
        {
            int c = s % count;
            int share = (n - c + count - 1) / count;
            float scale = 1f / MathF.Sqrt(share);
            float[] from = bed[c];
            float[] to = bus[speakers[s]];
            for (int i = 0; i < frames; i++)
            {
                to[i] += from[i] * scale;
            }
        }
    }

    // Loudspeakers need no head model: a change of model does nothing here.
    public override void ChangeModel(HrtfModel newModel, ReadOnlySpan<EmitterOutputPath> paths)
    {
    }

    private sealed class Path : EmitterOutputPath
    {
        private readonly SpeakerOutputStage stage;
        private readonly float[] previous;
        private readonly float[] next;
        private bool started;

        public Path(SpeakerOutputStage stage)
        {
            this.stage = stage;
            previous = new float[stage.channels];
            next = new float[stage.channels];
        }

        public override int TailFrames => stage.subBlock * 4;

        public override void AddBed(float[][] channels, int frames) => stage.AddBed(channels, frames);

        public override void Render(ReadOnlySpan<float> spatial, bool spatialActive, ReadOnlySpan<float> unspatialised, bool unspatialisedActive,
            in HrtfRenderParameters target)
        {
            int n = spatial.Length;
            float[][] bus = stage.bus;
            stage.panner.ComputeGains(target.Direction, next);
            if (!started || !spatialActive)
            {
                // Nothing to glide from (the signal itself starts from silence).
                Array.Copy(next, previous, next.Length);
                started = true;
            }

            if (spatialActive)
            {
                float inverse = 1f / n;
                for (int ch = 0; ch < stage.channels; ch++)
                {
                    float g0 = previous[ch];
                    float g1 = next[ch];
                    if (g0 == 0f && g1 == 0f)
                    {
                        continue;
                    }
                    float step = (g1 - g0) * inverse;
                    float[] to = bus[ch];
                    for (int i = 0; i < n; i++)
                    {
                        to[i] += spatial[i] * (g0 + step * (i + 1));
                    }
                }
                Array.Copy(next, previous, next.Length);
                if (stage.lfeLevel > 0f)
                {
                    float[] lfe = stage.lfeBus;
                    for (int i = 0; i < n; i++)
                    {
                        lfe[i] += spatial[i];
                    }
                    stage.lfeUsed = true;
                }
            }

            if (unspatialisedActive)
            {
                float[] centre = stage.centre;
                for (int ch = 0; ch < stage.channels; ch++)
                {
                    float g = centre[ch];
                    if (g == 0f)
                    {
                        continue;
                    }
                    float[] to = bus[ch];
                    for (int i = 0; i < n; i++)
                    {
                        to[i] += unspatialised[i] * g;
                    }
                }
                if (stage.lfeLevel > 0f)
                {
                    float[] lfe = stage.lfeBus;
                    for (int i = 0; i < n; i++)
                    {
                        lfe[i] += unspatialised[i];
                    }
                    stage.lfeUsed = true;
                }
            }
        }
    }
}
