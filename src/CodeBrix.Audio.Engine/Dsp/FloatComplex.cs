namespace CodeBrix.Audio.Engine.Dsp;

/// <summary>
/// A single-precision complex number laid out exactly as CodeBrix.Audio's public
/// <c>CodeBrix.Audio.Dsp.Complex</c> is (two floats, real then imaginary, sequential), so a span of one
/// can be reinterpreted as a span of the other with <c>MemoryMarshal.Cast</c>. The Engine cannot see
/// CodeBrix.Audio's types (CodeBrix.Audio references the Engine, not the other way round), and this is
/// what lets the one FFT live here and serve both.
/// </summary>
internal struct FloatComplex
{
    /// <summary>The real part.</summary>
    public float X;

    /// <summary>The imaginary part.</summary>
    public float Y;
}
