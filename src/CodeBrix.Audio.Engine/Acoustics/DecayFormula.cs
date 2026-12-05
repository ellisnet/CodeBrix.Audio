namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>Which classical formula turns a room's volume and absorption into a decay time.</summary>
public enum DecayFormula
{
    /// <summary>
    /// Sabine: <c>T60 = 0.161 V / (A + 4 m V)</c>, with <c>A</c> the total absorption area. Accurate for
    /// live rooms (little absorption); it overestimates the decay of absorbent ones.
    /// </summary>
    Sabine,

    /// <summary>
    /// Eyring: <c>T60 = 0.161 V / (-S ln(1 - a) + 4 m V)</c>, with <c>a</c> the mean absorption
    /// coefficient over the surface area <c>S</c>. Tends to Sabine for live rooms and stays right for
    /// absorbent ones (a room that absorbs everything has no decay at all).
    /// </summary>
    Eyring,
}
