// This reverb implementation is based on Freeverb, a public domain reverb
// implementation by Jezar at Dreampoint.

using CodeBrix.Audio.Engine.Acoustics;

// ReSharper disable once CheckNamespace
namespace CodeBrix.Audio.Synth; //was previously: MeltySynth

/// <summary>
/// A stereo reverberation unit: the send effect <see cref="SoundFontSynthesizer"/> runs when its
/// settings ask for reverb, and the one any other synthesizer in the family should reach for rather
/// than growing a second implementation.
/// </summary>
/// <remarks>
/// <para>
/// IT IS A SEND EFFECT, NOT AN INSERT. <see cref="Process(float[], float[], float[])"/> takes a MONO
/// input - the sum of everything being sent to it, each voice scaled by its own send level and by
/// <see cref="InputGain"/> - and writes the WET signal alone into two output buffers. Add that wet
/// signal to the dry mix yourself; the reverb never sees the dry path and never mixes it back.
/// </para>
/// <para>
/// The buffer lengths are computed from the sample rate handed to the constructor, so build one per
/// synthesizer and keep it. <see cref="Mute"/> clears the tails without disturbing the settings,
/// which is what a reset wants.
/// </para>
/// <para>
/// Nothing here is thread-safe and nothing allocates once the instance exists: it belongs to the
/// thread rendering it, exactly as a synthesizer's voices do.
/// </para>
/// <para>
/// It is a front over the family's ONE reverb implementation (in the bundled CodeBrix.Audio.Engine,
/// shared with the Engine's <c>AlgorithmicReverbModifier</c>), in its mono-send arrangement; the sound
/// is bit for bit what this type has always produced.
/// </para>
/// </remarks>
public sealed class Reverb
{
    private const float fixedGain = ReverbTunings.FixedGain;
    private const float scaleWet = 3F;
    private const float scaleDamp = 0.4F;
    private const float scaleRoom = 0.28F;
    private const float offsetRoom = 0.7F;
    private const float initialRoom = 0.5F;
    private const float initialDamp = 0.5F;
    private const float initialWet = 1F / scaleWet;
    private const float initialWidth = 1F;

    private readonly Reverberator core;

    private float gain;
    private float roomSize, roomSize1;
    private float damp, damp1;
    private float wet, wet1, wet2;
    private float width;

    /// <summary>Creates a reverb at a sample rate, with the classic default room.</summary>
    /// <param name="sampleRate">
    /// The rate the reverb will be run at, in Hz. The delay lines are scaled from the tuning the
    /// algorithm was published at, so a reverb built for one rate must not be run at another.
    /// </param>
    public Reverb(int sampleRate)
    {
        core = new Reverberator(ReverbConfiguration.MonoSendStereo(sampleRate));

        Wet = initialWet;
        RoomSize = initialRoom;
        Damp = initialDamp;
        Width = initialWidth;
    }

    /// <summary>
    /// Reverberates a whole block: the wet signal for every frame of <paramref name="outputLeft"/>.
    /// </summary>
    /// <param name="input">
    /// The mono send bus - everything going to the reverb, already scaled by each source's send
    /// level and by <see cref="InputGain"/>.
    /// </param>
    /// <param name="outputLeft">The left wet output. OVERWRITTEN, not added to.</param>
    /// <param name="outputRight">The right wet output. OVERWRITTEN, not added to.</param>
    public void Process(float[] input, float[] outputLeft, float[] outputRight)
    {
        Process(input, outputLeft, outputRight, outputLeft.Length);
    }

    /// <summary>
    /// Reverberates the first <paramref name="count"/> frames of a block, so a caller whose block is
    /// shorter than its scratch arrays does not advance the reverb through the unused tail.
    /// </summary>
    /// <param name="input">
    /// The mono send bus - everything going to the reverb, already scaled by each source's send
    /// level and by <see cref="InputGain"/>.
    /// </param>
    /// <param name="outputLeft">The left wet output. OVERWRITTEN over those frames, not added to.</param>
    /// <param name="outputRight">The right wet output. OVERWRITTEN over those frames, not added to.</param>
    /// <param name="count">How many frames to process. Zero or less does nothing.</param>
    public void Process(float[] input, float[] outputLeft, float[] outputRight, int count)
    {
        core.ProcessSend(input, outputLeft, outputRight, count);
    }

    /// <summary>
    /// Clears every delay line, so the tail of what was playing does not survive into what plays
    /// next. The settings are left alone.
    /// </summary>
    public void Mute()
    {
        core.Mute();
    }

    private void Update()
    {
        wet1 = wet * (width / 2F + 0.5F);
        wet2 = wet * ((1F - width) / 2F);

        roomSize1 = roomSize;
        damp1 = damp;
        gain = fixedGain;

        core.SetStereoMix(wet1, wet2);
        core.SetDecay(roomSize1, damp1);
    }

    /// <summary>
    /// The gain a source should be multiplied by on its way into <see cref="Process(float[], float[], float[])"/>.
    /// </summary>
    /// <remarks>
    /// The algorithm's comb filters are written to be fed at a small fraction of full scale; scaling
    /// the send bus by this is what keeps the recirculating network from running away. Multiply each
    /// voice's contribution by its own send level AND by this.
    /// </remarks>
    public float InputGain => gain;

    /// <summary>
    /// How large the room sounds, nominally 0 (small and tight) to 1 (large and long). Default 0.5.
    /// </summary>
    public float RoomSize
    {
        get
        {
            return (roomSize - offsetRoom) / scaleRoom;
        }

        set
        {
            roomSize = (value * scaleRoom) + offsetRoom;
            Update();
        }
    }

    /// <summary>
    /// How fast the high frequencies die away inside the tail, 0 (bright and even) to 1 (dark, as a
    /// soft room absorbs treble first). Default 0.5.
    /// </summary>
    public float Damp
    {
        get
        {
            return damp / scaleDamp;
        }

        set
        {
            damp = value * scaleDamp;
            Update();
        }
    }

    /// <summary>
    /// How loud the wet signal comes out, 0 to 1. Default one third, which is the level the
    /// algorithm was published at. The DRY signal is not this unit's business at all.
    /// </summary>
    public float Wet
    {
        get
        {
            return wet / scaleWet;
        }

        set
        {
            wet = value * scaleWet;
            Update();
        }
    }

    /// <summary>
    /// How wide the tail is spread, 0 (the two outputs summed to the middle) to 1 (fully separated).
    /// Default 1.
    /// </summary>
    public float Width
    {
        get
        {
            return width;
        }

        set
        {
            width = value;
            Update();
        }
    }
}
