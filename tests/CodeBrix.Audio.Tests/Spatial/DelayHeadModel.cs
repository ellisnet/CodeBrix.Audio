using System;
using CodeBrix.Audio.Spatial.Hrtf;

namespace CodeBrix.Audio.Tests.Spatial;

/// <summary>
/// A stub head-related model for tests: every renderer is a plain delay of a chosen length, the same
/// to both ears at gain 1, whatever the direction. Two of them with different latencies stand in for
/// the analytic head (20 frames) and a measured HRTF (hundreds of frames) when what is tested is how
/// a caller copes with the latency, not the sound of a head.
/// </summary>
internal sealed class DelayHeadModel : HrtfModel
{
    public DelayHeadModel(int latencyFrames)
    {
        LatencyFrames = latencyFrames;
    }

    public int LatencyFrames { get; }

    public override string Name => "Delay " + LatencyFrames;

    public override HrtfRenderer CreateRenderer(HrtfRendererSetup setup) => new Renderer(LatencyFrames);

    private sealed class Renderer : HrtfRenderer
    {
        private readonly float[] line;
        private readonly int latency;
        private int position;

        public Renderer(int latency)
        {
            this.latency = latency;
            line = new float[latency + 1];
        }

        public override int LatencyFrames => latency;

        public override void Process(ReadOnlySpan<float> input, in HrtfRenderParameters target, Span<float> left, Span<float> right)
        {
            for (int i = 0; i < input.Length; i++)
            {
                line[position] = input[i];
                position = position == latency ? 0 : position + 1;
                float value = line[position];
                left[i] += value;
                right[i] += value;
            }
        }

        public override void Reset()
        {
            Array.Clear(line);
            position = 0;
        }
    }
}
