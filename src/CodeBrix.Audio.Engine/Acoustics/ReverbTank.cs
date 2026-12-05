// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

namespace CodeBrix.Audio.Engine.Acoustics; //was previously: MeltySynth and SoundFlow.Modifiers

/// <summary>
/// One output channel's worth of the reverb: Freeverb's eight parallel combs feeding four series
/// all-passes. The send arrangement has a left and a right tank; the per-channel arrangement one per
/// channel.
/// </summary>
internal sealed class ReverbTank
{
    /// <summary>How many combs a tank has.</summary>
    public const int CombCount = 8;

    /// <summary>How many all-passes a tank has.</summary>
    public const int AllPassCount = 4;

    /// <summary>Creates a tank from its comb and all-pass filters.</summary>
    /// <param name="combs">The combs, summed in this order.</param>
    /// <param name="combTunings">Each comb's unmodulated length in (possibly fractional) samples.</param>
    /// <param name="allPasses">The all-passes, run in this order.</param>
    public ReverbTank(ReverbCombFilter[] combs, float[] combTunings, ReverbAllPassFilter[] allPasses)
    {
        Combs = combs;
        CombTunings = combTunings;
        AllPasses = allPasses;
    }

    /// <summary>The combs.</summary>
    public ReverbCombFilter[] Combs { get; }

    /// <summary>The combs' unmodulated lengths, which the modulation sweeps around.</summary>
    public float[] CombTunings { get; }

    /// <summary>The all-passes.</summary>
    public ReverbAllPassFilter[] AllPasses { get; }

    /// <summary>Sets every comb's loop gain and damping.</summary>
    /// <param name="feedback">The loop gain.</param>
    /// <param name="damp">The damping coefficient.</param>
    public void SetDecay(float feedback, float damp)
    {
        foreach (var comb in Combs)
        {
            comb.Feedback = feedback;
            comb.Damp = damp;
        }
    }

    /// <summary>Clears every line. Write positions are kept.</summary>
    public void Mute()
    {
        foreach (var comb in Combs)
        {
            comb.Mute();
        }

        foreach (var allPass in AllPasses)
        {
            allPass.Mute();
        }
    }

    /// <summary>
    /// The block path (send arrangement): every comb ADDS its output into <paramref name="output"/>, in
    /// comb order, then the all-passes run over it in place.
    /// </summary>
    public void ProcessBlock(float[] input, float[] output, int count)
    {
        foreach (var comb in Combs)
        {
            comb.Process(input, output, count);
        }

        foreach (var allPass in AllPasses)
        {
            allPass.Process(output, count);
        }
    }
}
