using System;
using System.Numerics;
using CodeBrix.Audio.Dsp.Internal;
using CodeBrix.Audio.Wave.SampleProviders;

namespace CodeBrix.Audio.Spatial.Internal;

/// <summary>
/// An emitter's propagation delay line: the sound reaches the listener after the time it takes to
/// travel from where the emitter WAS when it made it, so a moving emitter or listener is heard
/// Doppler-shifted, for any source.
/// </summary>
/// <remarks>
/// <para>
/// At the end of every sub-block the delay is solved for the retarded time:
/// <c>tau = |P(t - tau) - L(t)| / c</c>, with <c>P</c> the emitter's position history (one entry
/// per sub-block, interpolated linearly) and <c>L(t)</c> the listener's position now. A few
/// fixed-point iterations converge because sources move far slower than sound. For a source
/// approaching at speed v this gives the classic pitch ratio <c>c / (c - v)</c>, and for a
/// listener approaching a still source <c>(c + v) / c</c>.
/// </para>
/// <para>
/// The delay then follows that target through a one-pole smoother (so jittery positions do not
/// wobble the pitch), its rate of change is limited so the pitch ratio stays within the maximum,
/// and it moves linearly across the sub-block. The line is read with the variable-rate player's
/// interpolators, behind a small fixed margin they need (2 frames for Catmull-Rom, the kernel's
/// reach for windowed sinc).
/// </para>
/// <para>Allocated on a control thread; used by the audio thread only.</para>
/// </remarks>
internal sealed class DopplerLine
{
    private const int Iterations = 4;

    private readonly float[] buffer;
    private readonly int mask;
    private readonly long[] historyFrames;
    private readonly Vector3[] historyPositions;
    private readonly int sampleRate;
    private readonly float framesPerMetre;
    private readonly float maxDelayFrames;
    private readonly float minRatio;
    private readonly float maxRatio;
    private readonly double smoothingSeconds;
    private readonly bool sinc;
    private readonly int margin;
    private readonly float[] weights;

    private long written;
    private int historyHead;
    private int historyCount;
    private bool primed;
    private float rawDelay;
    private float smoothedDelay;
    private float delay;

    public DopplerLine(int sampleRate, int subBlockFrames, float speedOfSound, double maxDelaySeconds, float maxPitchRatio,
        double smoothingSeconds, SampleInterpolation interpolation)
    {
        this.sampleRate = sampleRate;
        framesPerMetre = sampleRate / speedOfSound;
        maxDelayFrames = (float)(maxDelaySeconds * sampleRate);
        maxRatio = maxPitchRatio;
        minRatio = 1f / maxPitchRatio;
        this.smoothingSeconds = smoothingSeconds;
        sinc = interpolation == SampleInterpolation.WindowedSinc;
        margin = sinc ? WindowedSincKernel.MaxTaps / 2 + 2 : 2;
        weights = sinc ? new float[WindowedSincKernel.MaxTaps] : null;

        int length = (int)BitOperations.RoundUpToPowerOf2((uint)((int)Math.Ceiling(maxDelayFrames) + margin + WindowedSincKernel.MaxTaps + subBlockFrames + 8));
        buffer = new float[length];
        mask = length - 1;

        int history = (int)Math.Ceiling(maxDelayFrames / subBlockFrames) + 4;
        historyFrames = new long[history];
        historyPositions = new Vector3[history];
    }

    /// <summary>Gets the current propagation delay, frames (not counting the interpolation margin).</summary>
    public float DelayFrames => delay;

    /// <summary>Gets the fixed margin the interpolator needs, frames.</summary>
    public int MarginFrames => margin;

    /// <summary>Gets whether the line has history (it is cleared when the emitter's Doppler is switched back on).</summary>
    public bool IsPrimed => primed;

    /// <summary>Forgets everything (audio thread; does not allocate).</summary>
    public void Clear()
    {
        Array.Clear(buffer);
        written = 0;
        historyHead = 0;
        historyCount = 0;
        primed = false;
        rawDelay = 0f;
        smoothedDelay = 0f;
        delay = 0f;
    }

    /// <summary>
    /// Writes a sub-block of the source and reads it back delayed by the propagation time.
    /// </summary>
    /// <param name="input">The source, one sub-block.</param>
    /// <param name="output">The delayed signal, same length.</param>
    /// <param name="endFrame">The scene frame at the end of this sub-block.</param>
    /// <param name="emitterPosition">The emitter's position at the end of this sub-block.</param>
    /// <param name="listenerPosition">The listener's position at the end of this sub-block.</param>
    public void Process(ReadOnlySpan<float> input, Span<float> output, long endFrame, Vector3 emitterPosition, Vector3 listenerPosition)
    {
        int n = input.Length;
        Remember(endFrame, emitterPosition);

        float tau = primed ? rawDelay : Vector3.Distance(emitterPosition, listenerPosition) * framesPerMetre;
        for (int k = 0; k < Iterations; k++)
        {
            Vector3 then = PositionAt(endFrame - tau);
            tau = MathF.Min(Vector3.Distance(then, listenerPosition) * framesPerMetre, maxDelayFrames);
        }
        rawDelay = tau;

        float start = delay;
        if (!primed)
        {
            smoothedDelay = tau;
            start = tau;
            primed = true;
        }
        else
        {
            smoothedDelay += (tau - smoothedDelay) * SpatialDsp.SmoothingStep(n, smoothingSeconds, sampleRate);
        }

        // Pitch ratio r = 1 - d(delay)/d(sample); keep it within [1/max, max].
        float end = Math.Clamp(smoothedDelay, start + n * (1f - maxRatio), start + n * (1f - minRatio));
        end = Math.Clamp(end, 0f, maxDelayFrames);
        delay = end;

        float step = (end - start) / n;
        double readStep = 1.0 - step;
        double cutoff = sinc ? WindowedSincKernel.CutoffFor(readStep) : 0.0;
        for (int i = 0; i < n; i++)
        {
            buffer[(int)(written & mask)] = input[i];
            written++;
            double position = (written - 1) - (margin + start + step * (i + 1));
            long whole = (long)Math.Floor(position);
            float t = (float)(position - whole);
            if (!sinc)
            {
                output[i] = CatmullRom.Interpolate(At(whole - 1), At(whole), At(whole + 1), At(whole + 2), t);
            }
            else
            {
                int count = WindowedSincKernel.Shared.ComputeWeights(t, cutoff, weights, out int first);
                float sum = 0f;
                long index = whole + first;
                for (int w = 0; w < count; w++, index++)
                {
                    float weight = weights[w];
                    if (weight != 0f)
                    {
                        sum += weight * At(index);
                    }
                }
                output[i] = sum;
            }
        }
    }

    private float At(long index) => index < 0 ? 0f : buffer[(int)(index & mask)];

    private void Remember(long frame, Vector3 position)
    {
        historyHead = (historyHead + 1) % historyFrames.Length;
        historyFrames[historyHead] = frame;
        historyPositions[historyHead] = position;
        if (historyCount < historyFrames.Length)
        {
            historyCount++;
        }
    }

    // The emitter's position at a (fractional) frame, from the history: linear between entries,
    // the oldest entry before the history began.
    private Vector3 PositionAt(double frame)
    {
        int index = historyHead;
        Vector3 newer = historyPositions[index];
        long newerFrame = historyFrames[index];
        if (frame >= newerFrame)
        {
            return newer;
        }
        for (int k = 1; k < historyCount; k++)
        {
            index = (index - 1 + historyFrames.Length) % historyFrames.Length;
            long olderFrame = historyFrames[index];
            Vector3 older = historyPositions[index];
            if (frame >= olderFrame)
            {
                float t = (float)((frame - olderFrame) / (newerFrame - olderFrame));
                return older + (newer - older) * t;
            }
            newer = older;
            newerFrame = olderFrame;
        }
        return newer;
    }
}
