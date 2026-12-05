using System;

namespace CodeBrix.Audio.Spatial.Hrtf;

/// <summary>What an <see cref="HrtfRenderer"/> is created for.</summary>
public readonly struct HrtfRendererSetup
{
    /// <summary>Creates a setup.</summary>
    /// <param name="sampleRate">The sample rate of the signal, in Hz (positive).</param>
    /// <param name="maxFramesPerCall">The most frames one <see cref="HrtfRenderer.Process"/> call passes (positive).</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is not positive.</exception>
    public HrtfRendererSetup(int sampleRate, int maxFramesPerCall)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
        }
        if (maxFramesPerCall <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFramesPerCall), maxFramesPerCall, "The block size must be positive.");
        }
        SampleRate = sampleRate;
        MaxFramesPerCall = maxFramesPerCall;
    }

    /// <summary>Gets the sample rate of the signal, in Hz.</summary>
    public int SampleRate { get; }

    /// <summary>
    /// Gets the most frames one <see cref="HrtfRenderer.Process"/> call passes. A scene passes
    /// exactly its sub-block size (32 by default) every time.
    /// </summary>
    public int MaxFramesPerCall { get; }
}
