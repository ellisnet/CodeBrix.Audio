using System.Globalization;

namespace CodeBrix.Audio.Sofa;

/// <summary>
/// What a <see cref="SofaHrtf"/> prepared for one output rate, and what one source costs with
/// it: returned by <see cref="SofaHrtf.Prepare"/>.
/// </summary>
public sealed class SofaHrtfPreparation
{
    internal SofaHrtfPreparation(int sampleRate, int impulseResponseFrames, int framesBeforeTrimming, int leadingFramesTrimmed, bool wasTruncated,
        SofaHrtfConvolution convolution, int partitionFrames, int latencyFrames, long sharedMemoryBytes, long rendererMemoryBytes, double multiplyAddsPerFrame)
    {
        SampleRate = sampleRate;
        ImpulseResponseFrames = impulseResponseFrames;
        FramesBeforeTrimming = framesBeforeTrimming;
        LeadingFramesTrimmed = leadingFramesTrimmed;
        WasTruncated = wasTruncated;
        Convolution = convolution;
        PartitionFrames = partitionFrames;
        LatencyFrames = latencyFrames;
        SharedMemoryBytes = sharedMemoryBytes;
        RendererMemoryBytes = rendererMemoryBytes;
        MultiplyAddsPerFrame = multiplyAddsPerFrame;
    }

    /// <summary>Gets the output rate, Hz.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the length of every prepared response (per ear), frames at <see cref="SampleRate"/>.</summary>
    public int ImpulseResponseFrames { get; }

    /// <summary>Gets the length of the responses at the output rate before trimming (including the file's delays and, after resampling, the resampler's ringing).</summary>
    public int FramesBeforeTrimming { get; }

    /// <summary>Gets how many leading frames common to every response were removed.</summary>
    public int LeadingFramesTrimmed { get; }

    /// <summary>Gets whether the responses were cut to <see cref="SofaHrtfOptions.MaxImpulseResponseFrames"/>.</summary>
    public bool WasTruncated { get; }

    /// <summary>Gets the convolution the renderers use at this rate (<see cref="SofaHrtfConvolution.TimeDomain"/> or <see cref="SofaHrtfConvolution.Partitioned"/>).</summary>
    public SofaHrtfConvolution Convolution { get; }

    /// <summary>Gets the partition length of the FFT convolution, frames (0 for time-domain convolution).</summary>
    public int PartitionFrames { get; }

    /// <summary>Gets every renderer's <see cref="Spatial.Hrtf.HrtfRenderer.LatencyFrames"/> at this rate.</summary>
    public int LatencyFrames { get; }

    /// <summary>Gets the memory of the prepared responses, shared by every renderer at this rate, in bytes.</summary>
    public long SharedMemoryBytes { get; }

    /// <summary>Gets the approximate memory of ONE renderer (one source), in bytes, for a 32-frame block.</summary>
    public long RendererMemoryBytes { get; }

    /// <summary>
    /// Gets an estimate of the multiply-adds ONE source costs per output frame (both ears) while
    /// it moves (when every block crossfades two filters); a source standing still costs about
    /// half of the convolution share. It counts the arithmetic only, as a guide for comparing
    /// files and settings; measure on the target machine for real figures.
    /// </summary>
    public double MultiplyAddsPerFrame { get; }

    /// <inheritdoc />
    public override string ToString() => string.Format(CultureInfo.InvariantCulture,
        "{0} Hz: {1} frames per ear ({2}), latency {3} frames, shared {4:0.0} MB, per source {5:0.0} KB, ~{6:0} multiply-adds per frame",
        SampleRate, ImpulseResponseFrames, Convolution == SofaHrtfConvolution.Partitioned ? "partitioned, P = " + PartitionFrames.ToString(CultureInfo.InvariantCulture) : "time domain",
        LatencyFrames, SharedMemoryBytes / 1048576.0, RendererMemoryBytes / 1024.0, MultiplyAddsPerFrame);
}
