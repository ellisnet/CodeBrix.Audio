namespace CodeBrix.Audio.Sofa;

/// <summary>How a <see cref="SofaHrtf"/> turns a direction into a filter.</summary>
public enum SofaHrtfInterpolation
{
    /// <summary>
    /// The default. The impulse responses of the up to three measurements around the direction
    /// (six when two distance shells are blended) are mixed by the direction lookup's weights,
    /// so the filter changes continuously as a source moves.
    /// </summary>
    Interpolated,

    /// <summary>The impulse response of the nearest measurement is used as it is.</summary>
    Nearest,
}
