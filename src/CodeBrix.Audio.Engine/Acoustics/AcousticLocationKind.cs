namespace CodeBrix.Audio.Engine.Acoustics;

/// <summary>What an <see cref="AcousticLocation"/> renders with.</summary>
public enum AcousticLocationKind
{
    /// <summary>Nothing: the dry sound (<see cref="AcousticLocation.None"/>).</summary>
    None,

    /// <summary>The parametric reverb: early reflections, a feedback-delay-network tail, echoes and resonances.</summary>
    Parametric,

    /// <summary>Convolution with an impulse response.</summary>
    Convolution,

    /// <summary>Convolution for the early part, the parametric tail after a transition time.</summary>
    Hybrid,
}
