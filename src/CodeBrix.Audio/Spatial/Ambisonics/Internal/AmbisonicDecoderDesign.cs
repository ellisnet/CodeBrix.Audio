using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Components;

namespace CodeBrix.Audio.Spatial.Ambisonics.Internal;

/// <summary>Decoding matrices (rows = outputs, columns = ACN channels, row-major).</summary>
internal static class AmbisonicDecoderDesign
{
    /// <summary>
    /// A sampling decode onto a set of virtual loudspeakers with quadrature weights (a spherical design):
    /// speaker l gets <c>w_l Σ (2n + 1) a_n Y(u_l) · b</c> (a_n the order weights), then energy
    /// normalisation. On a design exact to degree 2N + 1 this localises a source exactly where it was
    /// encoded, with the order's full energy-vector length.
    /// </summary>
    public static float[] Sampling(Vector3[] speakers, double[] quadrature, int order, AmbisonicDecoderWeighting weighting)
    {
        int count = (order + 1) * (order + 1);
        var weights = AmbisonicMath.ChannelWeights(order, weighting == AmbisonicDecoderWeighting.MaxRE);
        var d = new double[speakers.Length * count];
        Span<double> c = stackalloc double[16];
        for (int s = 0; s < speakers.Length; s++)
        {
            AmbiX.EncodeDouble(speakers[s], order, c);
            for (int k = 0; k < count; k++)
            {
                int degree = AmbiX.DegreeOfChannel(k);
                d[s * count + k] = quadrature[s] * (2 * degree + 1) * weights[k] * c[k];
            }
        }
        return Normalised(d, speakers.Length, order);
    }

    /// <summary>
    /// The same sampling decode with no order weighting and no energy normalisation: the virtual speakers'
    /// gains then SUM to exactly 1 for a source in any direction (only W contributes to the sum, and the
    /// quadrature weights sum to 1). That is the right normalisation where the speakers' signals add up
    /// coherently - at low frequencies at the ears.
    /// </summary>
    public static float[] SamplingAmplitude(Vector3[] speakers, double[] quadrature, int order)
    {
        int count = (order + 1) * (order + 1);
        var result = new float[speakers.Length * count];
        Span<double> c = stackalloc double[16];
        for (int s = 0; s < speakers.Length; s++)
        {
            AmbiX.EncodeDouble(speakers[s], order, c);
            for (int k = 0; k < count; k++)
            {
                int degree = AmbiX.DegreeOfChannel(k);
                result[s * count + k] = (float)(quadrature[s] * (2 * degree + 1) * c[k]);
            }
        }
        return result;
    }

    /// <summary>
    /// All-round decoding onto a real loudspeaker layout: a sampling decode onto a dense, nearly uniform
    /// set of virtual directions, each virtual direction then panned onto the real speakers with the shared
    /// 3D VBAP panner, then energy normalisation. Irregular layouts (and layouts without height) decode
    /// without the holes and level jumps a direct mode-matching decode would have.
    /// </summary>
    public static float[] AllRound(SpeakerLayout layout, int order, AmbisonicDecoderWeighting weighting)
    {
        int count = (order + 1) * (order + 1);
        var points = AmbisonicMath.Spiral(240);
        var panner = new SpeakerPanner(layout);
        int outputs = layout.ChannelCount;
        var weights = AmbisonicMath.ChannelWeights(order, weighting == AmbisonicDecoderWeighting.MaxRE);
        var d = new double[outputs * count];
        var gains = new float[outputs];
        Span<double> c = stackalloc double[16];
        foreach (var point in points)
        {
            AmbiX.EncodeDouble(point, order, c);
            panner.ComputeGains(point, gains);
            for (int s = 0; s < outputs; s++)
            {
                if (gains[s] == 0f)
                {
                    continue;
                }
                for (int k = 0; k < count; k++)
                {
                    int degree = AmbiX.DegreeOfChannel(k);
                    d[s * count + k] += gains[s] * (2 * degree + 1) * weights[k] * c[k] / points.Length;
                }
            }
        }
        return Normalised(d, outputs, order);
    }

    // Scaled so that a unit source, averaged over all directions, puts total energy 1 into the outputs
    // (Σ gains² = 1 on average): a decoded field is as loud as the same sources rendered directly.
    private static float[] Normalised(double[] d, int outputs, int order)
    {
        int count = (order + 1) * (order + 1);
        var test = AmbisonicMath.Spiral(1000);
        Span<double> c = stackalloc double[16];
        double total = 0.0;
        foreach (var point in test)
        {
            AmbiX.EncodeDouble(point, order, c);
            for (int s = 0; s < outputs; s++)
            {
                double g = 0.0;
                for (int k = 0; k < count; k++)
                {
                    g += d[s * count + k] * c[k];
                }
                total += g * g;
            }
        }
        double scale = total > 0.0 ? 1.0 / Math.Sqrt(total / test.Length) : 0.0;
        var result = new float[d.Length];
        for (int i = 0; i < d.Length; i++)
        {
            result[i] = (float)(d[i] * scale);
        }
        return result;
    }
}
