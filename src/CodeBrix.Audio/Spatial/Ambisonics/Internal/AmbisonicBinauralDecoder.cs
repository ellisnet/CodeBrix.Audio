using System;
using System.Numerics;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Spatial.Internal;

namespace CodeBrix.Audio.Spatial.Ambisonics.Internal;

/// <summary>
/// Decodes an Ambisonic field to the two ears: a sampling decode onto a virtual loudspeaker layout chosen
/// for the order - a spherical design exact to degree 2N + 1 or better: the 8 corners of a cube for first
/// order, the 12 vertices of an icosahedron for second, icosahedron and dodecahedron together (32
/// speakers, the two sets weighted) for third - each virtual speaker rendered through the HRTF seam. The
/// virtual speakers are fixed to the head; a head turn is applied to the field before decoding. Audio
/// thread: <see cref="Decode"/> allocates nothing.
/// </summary>
/// <remarks>
/// DUAL-BAND. Below <see cref="CrossoverHz"/> the virtual speakers' signals reach each ear nearly in phase
/// and ADD (amplitude), above it they add as energy. One normalisation cannot serve both: an energy-
/// normalised decode is several dB too loud in the bass (about +6 dB at first order, +7.5 dB at third),
/// an amplitude-normalised one too quiet in the treble. So the field is split - a second-order Butterworth
/// low-pass, and the rest as the high band, which sums back to the input exactly - and the low band is
/// decoded with the plain (unweighted) decode whose gains sum to 1, the high band with the chosen
/// weighting (max-rE by default), energy-normalised.
/// </remarks>
internal sealed class AmbisonicBinauralDecoder
{
    /// <summary>The crossover between the low (amplitude) and high (energy) decodes, Hz.</summary>
    public const float CrossoverHz = 700f;

    private readonly int channels;
    private readonly float[] high;
    private readonly float[] lowMinusHigh;
    private readonly float[] low;
    private readonly float[] z1;
    private readonly float[] z2;
    private readonly float b0, b1, b2, a1, a2;
    private readonly float[] scratchLeft;
    private readonly float[] scratchRight;

    public AmbisonicBinauralDecoder(int order, AmbisonicDecoderWeighting weighting, HrtfModel model, int sampleRate, int maxFrames)
    {
        channels = (order + 1) * (order + 1);
        Vector3[] speakers = AmbisonicMath.VirtualLayout(order);
        double[] quadrature = AmbisonicMath.VirtualLayoutWeights(order);
        high = AmbisonicDecoderDesign.Sampling(speakers, quadrature, order, weighting);
        var amplitude = AmbisonicDecoderDesign.SamplingAmplitude(speakers, quadrature, order);
        lowMinusHigh = new float[high.Length];
        for (int i = 0; i < high.Length; i++)
        {
            lowMinusHigh[i] = amplitude[i] - high[i];
        }
        low = new float[maxFrames * channels];
        z1 = new float[channels];
        z2 = new float[channels];
        double w = Math.Tan(Math.PI * Math.Min(CrossoverHz, 0.45 * sampleRate) / sampleRate);
        double norm = 1.0 / (1.0 + Math.Sqrt(2.0) * w + w * w);
        b0 = (float)(w * w * norm);
        b1 = 2f * b0;
        b2 = b0;
        a1 = (float)(2.0 * (w * w - 1.0) * norm);
        a2 = (float)((1.0 - Math.Sqrt(2.0) * w + w * w) * norm);
        Bank = new VirtualSpeakerBank(speakers, 2f, model, sampleRate, maxFrames);
        scratchLeft = new float[maxFrames];
        scratchRight = new float[maxFrames];
    }

    public VirtualSpeakerBank Bank { get; }

    public int SpeakerCount => Bank.Count;

    /// <summary>Decodes interleaved field frames, ADDING to the two ears (plus the bank's direct feed when used).</summary>
    public void Decode(ReadOnlySpan<float> field, int frames, bool useDirect, Span<float> left, Span<float> right)
    {
        // The low band of every channel.
        for (int c = 0; c < channels; c++)
        {
            float s1 = z1[c], s2 = z2[c];
            for (int f = 0; f < frames; f++)
            {
                float x = field[f * channels + c];
                float y = b0 * x + s1;
                s1 = b1 * x - a1 * y + s2;
                s2 = b2 * x - a2 * y;
                low[f * channels + c] = y;
            }
            if (MathF.Abs(s1) < 1e-25f && MathF.Abs(s2) < 1e-25f)
            {
                s1 = s2 = 0f;
            }
            z1[c] = s1;
            z2[c] = s2;
        }

        // feed = high-band decode of the whole field + (low decode - high decode) of the low band.
        float[][] feeds = Bank.Feeds;
        for (int s = 0; s < feeds.Length; s++)
        {
            float[] feed = feeds[s];
            int row = s * channels;
            for (int f = 0; f < frames; f++)
            {
                int o = f * channels;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    sum += high[row + c] * field[o + c] + lowMinusHigh[row + c] * low[o + c];
                }
                feed[f] = sum;
            }
        }
        Bank.Render(frames, Quaternion.Identity, useDirect, left, right, scratchLeft, scratchRight);
    }
}
