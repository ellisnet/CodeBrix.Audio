// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

namespace CodeBrix.Audio.Engine.Acoustics; //was previously: MeltySynth and SoundFlow.Modifiers

/// <summary>
/// The delay-line lengths and fixed gains of the one reverb (<see cref="Reverberator"/>): Freeverb's
/// published tunings, which are sample counts at
/// <see cref="ReferenceSampleRate"/>, and the per-channel table the Engine modifier has always used.
/// </summary>
internal static class ReverbTunings
{
    /// <summary>
    /// The rate the published tunings are counted at, in Hz. Freeverb's lengths are sample counts at
    /// 44.1 kHz; everything that scales them to another rate scales from here.
    /// </summary>
    public const int ReferenceSampleRate = 44100;

    /// <summary>The gain the send is scaled by on its way into the combs.</summary>
    public const float FixedGain = 0.015F;

    /// <summary>The all-pass diffusion gain.</summary>
    public const float AllPassFeedback = 0.5F;

    /// <summary>How many samples the right channel's lines are longer than the left's, at the reference rate.</summary>
    public const int StereoSpread = 23;

    /// <summary>The eight comb lengths, at the reference rate.</summary>
    public static readonly int[] CombTunings = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];

    /// <summary>The four all-pass lengths, at the reference rate.</summary>
    public static readonly int[] AllPassTunings = [556, 441, 341, 225];

    /// <summary>
    /// The per-channel comb lengths of the per-channel arrangement, indexed by channel modulo 8 then by
    /// comb. Channel 0 is Freeverb's left, channel 1 its right (+23); the rest step on from there.
    /// </summary>
    public static readonly float[][] ChannelCombTunings =
    [
        [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], // Channel 0
        [1139, 1211, 1298, 1379, 1445, 1514, 1580, 1640], // Channel 1
        [1150, 1222, 1311, 1392, 1460, 1529, 1597, 1657], // Channel 2
        [1163, 1235, 1324, 1405, 1475, 1544, 1614, 1674], // Channel 3
        [1176, 1248, 1337, 1418, 1490, 1559, 1631, 1691], // Channel 4
        [1189, 1261, 1350, 1431, 1505, 1574, 1648, 1708], // Channel 5
        [1202, 1274, 1363, 1444, 1520, 1589, 1665, 1725], // Channel 6
        [1215, 1287, 1376, 1457, 1535, 1604, 1682, 1742]  // Channel 7
    ];

    /// <summary>The per-channel all-pass lengths of the per-channel arrangement.</summary>
    public static readonly float[][] ChannelAllPassTunings =
    [
        [556, 441, 341, 225], // Channel 0
        [569, 454, 354, 238], // Channel 1
        [582, 467, 367, 251], // Channel 2
        [595, 480, 380, 264], // Channel 3
        [608, 493, 393, 277], // Channel 4
        [621, 506, 406, 290], // Channel 5
        [634, 519, 419, 303], // Channel 6
        [647, 532, 432, 316]  // Channel 7
    ];

    /// <summary>
    /// The longest comb delay the per-channel arrangement allows, in samples at the reference rate
    /// (about 180 ms); its all-passes allow half of it.
    /// </summary>
    public const int MaximumCombDelaySamples = 8000;

    /// <summary>
    /// A published tuning rounded to the nearest whole sample at another rate - how the mono-send
    /// arrangement (CodeBrix.Audio's <c>Synth.Reverb</c>) has always sized its lines.
    /// </summary>
    /// <param name="sampleRate">The rate, in Hz.</param>
    /// <param name="tuning">The length at <see cref="ReferenceSampleRate"/>.</param>
    /// <returns>The length at <paramref name="sampleRate"/>.</returns>
    public static int ScaleRounded(int sampleRate, int tuning)
    {
        return (int)Math.Round((double)sampleRate / 44100 * tuning);
    }

    /// <summary>
    /// A published tuning at another rate, kept fractional - how the per-channel arrangement sizes its
    /// combs when it scales to the sample rate. Exact at the reference rate, so scaling on at 44.1 kHz
    /// changes nothing.
    /// </summary>
    /// <param name="sampleRate">The rate, in Hz.</param>
    /// <param name="tuning">The length at <see cref="ReferenceSampleRate"/>.</param>
    /// <returns>The length at <paramref name="sampleRate"/>, in (fractional) samples.</returns>
    public static float ScaleExact(int sampleRate, float tuning)
    {
        return (float)((double)tuning * sampleRate / ReferenceSampleRate);
    }
}
