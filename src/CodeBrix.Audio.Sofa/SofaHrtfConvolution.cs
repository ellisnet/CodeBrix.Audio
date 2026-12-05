namespace CodeBrix.Audio.Sofa;

/// <summary>Which convolution a <see cref="SofaHrtf"/> renderer uses.</summary>
public enum SofaHrtfConvolution
{
    /// <summary>
    /// The default: direct (time-domain) convolution when the prepared impulse responses are at
    /// most <see cref="SofaHrtfOptions.PartitionedThresholdFrames"/> long, partitioned FFT
    /// convolution when they are longer.
    /// </summary>
    Automatic,

    /// <summary>Always direct convolution: no added latency; cost grows with the response length.</summary>
    TimeDomain,

    /// <summary>
    /// Always uniformly partitioned FFT convolution: adds <see cref="SofaHrtfOptions.PartitionFrames"/>
    /// frames of latency; much cheaper for long responses.
    /// </summary>
    Partitioned,
}
