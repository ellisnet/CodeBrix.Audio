using System;
using System.Numerics;

namespace CodeBrix.Audio.Spatial.Ambisonics.Internal;

/// <summary>
/// Rotates a sound field block by block, the matrix recomputed from the quaternion once per block and
/// the output glided per sample from the previous block's matrix to this one's, so a turning head never
/// clicks. Audio thread: no allocation after construction.
/// </summary>
internal sealed class AmbisonicFieldRotator
{
    private readonly int order;
    private readonly int channels;
    private readonly float[] current = new float[84];
    private readonly float[] target = new float[84];
    private Quaternion last;
    private bool started;

    public AmbisonicFieldRotator(int order)
    {
        this.order = order;
        channels = (order + 1) * (order + 1);
    }

    public void Reset() => started = false;

    /// <summary>Rotates <paramref name="frames"/> interleaved frames of the field into <paramref name="output"/> (not in place).</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output, int frames, Quaternion rotation)
    {
        bool changed = !started || rotation != last;
        if (changed)
        {
            AmbisonicRotation.ComputeBlocks(rotation, order, target);
            if (!started)
            {
                Array.Copy(target, current, current.Length);
            }
            last = rotation;
            started = true;
        }

        bool glide = false;
        for (int i = 0; i < current.Length; i++)
        {
            if (current[i] != target[i])
            {
                glide = true;
                break;
            }
        }

        float inverse = 1f / frames;
        for (int f = 0; f < frames; f++)
        {
            int o = f * channels;
            output[o] = input[o];
            float t = (f + 1) * inverse;
            int offset = 0;
            for (int n = 1; n <= order; n++)
            {
                int size = 2 * n + 1;
                int first = n * n;
                for (int a = 0; a < size; a++)
                {
                    float sum = 0f;
                    int row = offset + a * size;
                    if (glide)
                    {
                        float sumTarget = 0f;
                        for (int b = 0; b < size; b++)
                        {
                            float x = input[o + first + b];
                            sum += current[row + b] * x;
                            sumTarget += target[row + b] * x;
                        }
                        sum += (sumTarget - sum) * t;
                    }
                    else
                    {
                        for (int b = 0; b < size; b++)
                        {
                            sum += current[row + b] * input[o + first + b];
                        }
                    }
                    output[o + first + a] = sum;
                }
                offset += size * size;
            }
        }

        if (glide)
        {
            Array.Copy(target, current, current.Length);
        }
    }
}
