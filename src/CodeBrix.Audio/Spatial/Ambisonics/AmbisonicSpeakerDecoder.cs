using System;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial.Ambisonics.Internal;

namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>
/// Decodes an Ambisonic sound field (AmbiX: ACN, SN3D; orders 1 to 3) to a loudspeaker layout - any
/// <see cref="SpeakerLayout"/>, the same layouts the 3D panner and a spatial scene's speaker output use.
/// Immutable; <see cref="Decode"/> allocates nothing and is thread-safe.
/// </summary>
/// <remarks>
/// <para>
/// THE DESIGN (all-round decoding). The field is first decoded onto 240 nearly uniform virtual directions
/// with a sampling decoder (each degree n weighted by 2n + 1 and, by default, the max-rE weight), and each
/// virtual direction is then panned onto the real speakers with <see cref="SpeakerPanner"/>. The result is
/// one matrix (speakers × channels) that copes with irregular layouts - the 5.1 bed's wide gap behind,
/// height layouts with nothing below, layouts with no height at all - without holes or level jumps. It is
/// scaled so that a unit source, averaged over all directions, puts total energy 1 into the speakers. LFE
/// channels get nothing.
/// </para>
/// </remarks>
public sealed class AmbisonicSpeakerDecoder
{
    private readonly float[] matrix;

    /// <summary>Creates a decoder.</summary>
    /// <param name="order">The field's order, 1 to 3.</param>
    /// <param name="layout">The loudspeaker layout.</param>
    /// <param name="weighting">The order weighting (default max-rE).</param>
    /// <exception cref="ArgumentOutOfRangeException">The order is not 1 to 3, or the weighting is unknown.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="layout"/> is null.</exception>
    public AmbisonicSpeakerDecoder(int order, SpeakerLayout layout, AmbisonicDecoderWeighting weighting = AmbisonicDecoderWeighting.MaxRE)
    {
        AmbiX.CheckOrder(order);
        if (layout == null)
        {
            throw new ArgumentNullException(nameof(layout));
        }
        if (!Enum.IsDefined(weighting))
        {
            throw new ArgumentOutOfRangeException(nameof(weighting), weighting, "Unknown weighting.");
        }
        Order = order;
        Layout = layout;
        Weighting = weighting;
        InputChannels = AmbiX.ChannelCount(order);
        matrix = AmbisonicDecoderDesign.AllRound(layout, order, weighting);
    }

    /// <summary>Gets the field's order.</summary>
    public int Order { get; }

    /// <summary>Gets the loudspeaker layout.</summary>
    public SpeakerLayout Layout { get; }

    /// <summary>Gets the order weighting.</summary>
    public AmbisonicDecoderWeighting Weighting { get; }

    /// <summary>Gets the number of field channels, (order + 1)².</summary>
    public int InputChannels { get; }

    /// <summary>Gets the number of speaker channels.</summary>
    public int OutputChannels => Layout.ChannelCount;

    /// <summary>The gain from one field channel to one speaker.</summary>
    /// <param name="speaker">The speaker's channel index.</param>
    /// <param name="acn">The field channel (ACN).</param>
    /// <returns>The gain.</returns>
    public float GetGain(int speaker, int acn) => matrix[speaker * InputChannels + acn];

    /// <summary>
    /// Decodes interleaved field frames to interleaved speaker frames (the output is overwritten).
    /// </summary>
    /// <param name="field">The field, <c>frames × InputChannels</c> samples.</param>
    /// <param name="speakers">The speakers, <c>frames × OutputChannels</c> samples.</param>
    /// <param name="frames">How many frames.</param>
    /// <exception cref="ArgumentException">A span is too short.</exception>
    public void Decode(ReadOnlySpan<float> field, Span<float> speakers, int frames)
    {
        int k = InputChannels;
        int s = OutputChannels;
        if (field.Length < frames * k || speakers.Length < frames * s)
        {
            throw new ArgumentException("The spans are too short for that many frames.");
        }
        for (int f = 0; f < frames; f++)
        {
            ReadOnlySpan<float> input = field.Slice(f * k, k);
            for (int o = 0; o < s; o++)
            {
                float sum = 0f;
                int row = o * k;
                for (int c = 0; c < k; c++)
                {
                    sum += matrix[row + c] * input[c];
                }
                speakers[f * s + o] = sum;
            }
        }
    }
}
