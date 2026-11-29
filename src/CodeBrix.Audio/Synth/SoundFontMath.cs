using System;

// ReSharper disable once CheckNamespace
namespace CodeBrix.Audio.Synth; //was previously: MeltySynth

internal static class SoundFontMath
{
    public const float HalfPi = MathF.PI / 2;

    public static readonly float NonAudible = 1.0E-3F;

    /// <summary>
    /// The gain below which a voice is left out of the mix as silent: 1e-6, which is -120 dB.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is deliberately far below <see cref="NonAudible"/>, and the two must not be merged.
    /// <see cref="NonAudible"/> is an ENVELOPE threshold: it is measured against the note's own peak,
    /// and a note that has fallen 60 dB below its own start is a fair place to let it go.
    /// </para>
    /// <para>
    /// A voice's mix gain is an ABSOLUTE level - velocity, the region's attenuation, channel volume and
    /// expression and, in the dry path, the master volume, multiplied together - and whatever comes after
    /// it can raise it again: an offline render normalised afterwards, or an application's own mixer. A
    /// soft note in softly written music, or the last seconds of a written CC11 fade, sits under -60 dB
    /// on that scale and is still the music. Testing a mix gain against <see cref="NonAudible"/> dropped
    /// exactly those notes while their voices went on running.
    /// </para>
    /// <para>
    /// At -120 dB what is skipped is far below anything a listener can hear, while a voice that has
    /// genuinely gone to nothing - a killed voice, a zero send, a zero pan side - still costs no mixing.
    /// </para>
    /// </remarks>
    public const float MixGainFloor = 1.0E-6F;

    private static readonly double logNonAudible = Math.Log(1.0E-3);

    public static float TimecentsToSeconds(float x)
    {
        return MathF.Pow(2F, (1F / 1200F) * x);
    }

    public static float CentsToHertz(float x)
    {
        return 8.176F * MathF.Pow(2F, (1F / 1200F) * x);
    }

    public static float CentsToMultiplyingFactor(float x)
    {
        return MathF.Pow(2F, (1F / 1200F) * x);
    }

    public static float DecibelsToLinear(float x)
    {
        return MathF.Pow(10F, 0.05F * x);
    }

    public static float LinearToDecibels(float x)
    {
        return 20F * MathF.Log10(x);
    }

    public static float KeyNumberToMultiplyingFactor(int cents, int key)
    {
        return TimecentsToSeconds(cents * (60 - key));
    }

    public static double ExpCutoff(double x)
    {
        if (x < logNonAudible)
        {
            return 0.0;
        }
        else
        {
            return Math.Exp(x);
        }
    }
}
