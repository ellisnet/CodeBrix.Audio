namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>
/// A low-frequency room resonance (a room mode): a narrow band that rings on after the rest of the
/// sound in a small, hard room. <see cref="AcousticRoom.AxialModeFrequencies"/> gives a box room's
/// frequencies.
/// </summary>
/// <param name="FrequencyHz">The mode's frequency, Hz (20 to 1000).</param>
/// <param name="Q">Its sharpness, centre frequency over bandwidth (0.5 to 200); a mode decaying in T60 seconds has a Q of about <c>f·T60/2.2</c>.</param>
/// <param name="Gain">How strongly it rings, linear amplitude of its peak relative to the direct sound (0 to 2).</param>
public readonly record struct AcousticResonance(float FrequencyHz, float Q, float Gain)
{
    internal void Validate(string name)
    {
        if (!(FrequencyHz >= 20f && FrequencyHz <= 1000f))
        {
            throw new ArgumentOutOfRangeException(name, FrequencyHz, "A resonance must be 20 to 1000 Hz.");
        }

        if (!(Q >= 0.5f && Q <= 200f))
        {
            throw new ArgumentOutOfRangeException(name, Q, "A resonance's Q must be 0.5 to 200.");
        }

        if (!(Gain >= 0f && Gain <= 2f))
        {
            throw new ArgumentOutOfRangeException(name, Gain, "A resonance's gain must be 0 to 2.");
        }
    }
}
