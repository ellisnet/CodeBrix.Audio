using System;
using System.Collections.Generic;
using CodeBrix.Audio.Spatial.Ambisonics;
using CodeBrix.Audio.Wave;

namespace SpatialAudio.Scenes;

/// <summary>
/// A sound field made in code: several mono sounds, each through its own <see cref="AmbisonicEncoder"/>,
/// summed into one AmbiX stream - so the Ambisonic scenes need no file. Their directions can be moved
/// while it plays.
/// </summary>
internal sealed class AmbisonicSources : ISampleProvider
{
    private readonly List<AmbisonicEncoder> encoders = new List<AmbisonicEncoder>();
    private float[] scratch = new float[16 * 1024];

    /// <summary>Creates an empty field.</summary>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="order">The order (1 to 3).</param>
    public AmbisonicSources(int sampleRate, int order)
    {
        Order = order;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, AmbiX.ChannelCount(order));
    }

    /// <summary>The order.</summary>
    public int Order { get; }

    /// <inheritdoc />
    public WaveFormat WaveFormat { get; }

    /// <summary>Adds a source (before playing starts).</summary>
    /// <param name="source">A mono source at the field's rate.</param>
    /// <returns>Its encoder, to move it.</returns>
    public AmbisonicEncoder Add(ISampleProvider source)
    {
        var encoder = new AmbisonicEncoder(source, Order);
        encoders.Add(encoder);
        return encoder;
    }

    /// <inheritdoc />
    public int Read(Span<float> buffer)
    {
        buffer.Clear();
        if (scratch.Length < buffer.Length)
        {
            scratch = new float[buffer.Length];
        }
        foreach (var encoder in encoders)
        {
            var part = scratch.AsSpan(0, buffer.Length);
            int read = encoder.Read(part);
            for (int i = 0; i < read; i++)
            {
                buffer[i] += part[i];
            }
        }
        return buffer.Length;
    }
}
