namespace CodeBrix.Audio.Spatial.Ambisonics;

/// <summary>How an Ambisonic decoder weights the field's orders before decoding.</summary>
public enum AmbisonicDecoderWeighting
{
    /// <summary>
    /// Max-rE (the default): each degree n is weighted by Pₙ(r), r the largest zero of P_(N+1) - the
    /// weighting that concentrates a decoded source's energy most tightly round its direction, with the
    /// smallest side lobes. Usually the better-sounding choice, on speakers and on headphones.
    /// </summary>
    MaxRE = 0,

    /// <summary>
    /// No weighting (a "basic" decode): reconstructs the field exactly at the centre, with larger side
    /// lobes - sources can leak to the opposite side.
    /// </summary>
    Basic = 1,
}
