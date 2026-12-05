using System;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Spatial.Ambisonics.Internal;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// The Ambisonic-bus headphone stage: every emitter is ENCODED into one shared sound field (a handful of
/// multiply-adds per sample per channel) from its direction in the listener's frame, and the field is
/// decoded to the two ears once per sub-block through a fixed set of virtual loudspeakers rendered by the
/// HRTF seam. The cost of the head-related rendering is the decoder's, whatever the number of emitters -
/// cheap many-source binaural, at the price of the blur of a finite order.
/// </summary>
/// <remarks>
/// Unspatialised sound is summed and reaches both ears through the decoder's direct feed (delayed to line up
/// with the virtual speakers). Beds (a location's reverb, early reflections) are stereo and added as they
/// are. A change of model swaps the decoder's renderers with a brief fade down and up.
/// </remarks>
internal sealed class AmbisonicOutputStage : SpatialOutputStage
{
    private readonly int order;
    private readonly int fieldChannels;
    private readonly int subBlock;
    private readonly float[] field;
    private readonly float[] left;
    private readonly float[] right;
    private readonly AmbisonicBinauralDecoder decoder;
    private bool directUsed;

    public AmbisonicOutputStage(int order, HrtfModel model, int sampleRate, int subBlock)
    {
        this.order = order;
        this.subBlock = subBlock;
        fieldChannels = (order + 1) * (order + 1);
        field = new float[subBlock * fieldChannels];
        left = new float[subBlock];
        right = new float[subBlock];
        decoder = new AmbisonicBinauralDecoder(order, AmbisonicDecoderWeighting.MaxRE, model, sampleRate, subBlock);
    }

    public override int Channels => 2;

    public int Order => order;

    public override EmitterOutputPath CreatePath() => new Path(this);

    public override void BeginSubBlock(int frames)
    {
        Array.Clear(field, 0, frames * fieldChannels);
        Array.Clear(left, 0, frames);
        Array.Clear(right, 0, frames);
        if (directUsed)
        {
            Array.Clear(decoder.Bank.Direct, 0, frames);
        }
        directUsed = false;
    }

    public override void EndSubBlock(Span<float> output, int frames, float gainStart, float gainEnd)
    {
        decoder.Decode(field, frames, directUsed, left, right);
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

    public override void ChangeModel(HrtfModel model, ReadOnlySpan<EmitterOutputPath> paths)
    {
        decoder.Bank.QueueModel(model);
    }

    private sealed class Path : EmitterOutputPath
    {
        private readonly AmbisonicOutputStage stage;
        private readonly float[] previous = new float[16];
        private readonly float[] next = new float[16];
        private bool started;

        public Path(AmbisonicOutputStage stage)
        {
            this.stage = stage;
        }

        public override int TailFrames => stage.decoder.Bank.LatencyFrames + stage.subBlock * 4;

        public override void AddBed(float[][] channels, int frames) => stage.AddBed(channels, frames);

        public override void Render(ReadOnlySpan<float> spatial, bool spatialActive, ReadOnlySpan<float> unspatialised, bool unspatialisedActive,
            in HrtfRenderParameters target)
        {
            int n = spatial.Length;
            int k = stage.fieldChannels;
            Ambisonics.AmbiX.EncodeUnchecked(target.Direction, stage.order, next);
            if (!started || !spatialActive)
            {
                Array.Copy(next, previous, k);
                started = true;
            }

            if (spatialActive)
            {
                float[] field = stage.field;
                float inverse = 1f / n;
                for (int i = 0; i < n; i++)
                {
                    float x = spatial[i];
                    if (x == 0f)
                    {
                        continue;
                    }
                    float t = (i + 1) * inverse;
                    int o = i * k;
                    for (int c = 0; c < k; c++)
                    {
                        field[o + c] += x * (previous[c] + (next[c] - previous[c]) * t);
                    }
                }
                Array.Copy(next, previous, k);
            }

            if (unspatialisedActive)
            {
                float[] direct = stage.decoder.Bank.Direct;
                for (int i = 0; i < n; i++)
                {
                    direct[i] += unspatialised[i];
                }
                stage.directUsed = true;
            }
        }
    }
}
