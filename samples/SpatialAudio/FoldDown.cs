using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;

namespace SpatialAudio;

/// <summary>
/// The 'fold' command: a multichannel bed file - a speaker scene's render, or any quad / 5.1 / 7.1 /
/// height-layout file - through virtual speakers for headphones (surround to headphones).
/// </summary>
internal static class FoldDown
{
    /// <summary>
    /// Folds the input file down and writes &lt;name&gt;-headphones.wav to the output folder. A bed whose
    /// channels are each near full scale can add up past it at the ears, so a fold-down that would peak
    /// above -1 dBFS is turned down to peak at -1 dBFS (two passes), and the line it prints says by how much.
    /// </summary>
    public static string Run(SampleOptions options, IReadOnlyList<HrtfModel> models)
    {
        var model = models.Count > 1 ? models[1] : models[0];
        float peak = Fold(options, model, null, out var layout);
        float gain = peak > 0.891f ? 0.891f / peak : 1f;
        string path = Path.Combine(options.OutputFolder, Path.GetFileNameWithoutExtension(options.InputFile) + "-headphones.wav");
        Fold(options, model, path, out _, gain);
        Console.WriteLine($"Folded {Path.GetFileName(options.InputFile)} ({layout.Name}) through virtual speakers with {HrtfLibrary.NameOf(model)}; " +
            $"peak {20.0 * Math.Log10(Math.Max(peak * gain, 1e-9f)):F1} dBFS" +
            (gain < 1f ? $" (turned down {-20.0 * Math.Log10(gain):F1} dB from {20.0 * Math.Log10(peak):F1} dBFS)" : ""));
        Console.WriteLine($"Wrote {path}");
        return path;
    }

    // One pass: measures the peak, and writes the file when a path is given.
    private static float Fold(SampleOptions options, HrtfModel model, string path, out SpeakerLayout layout, float gain = 1f)
    {
        using var reader = new AudioFileReader(options.InputFile);
        int channels = reader.WaveFormat.Channels;
        layout = options.LayoutGiven ? options.Layout : SpeakerLayout.ForChannelCount(channels);
        if (layout == null || layout.ChannelCount != channels)
        {
            throw new ArgumentException($"'{options.InputFile}' has {channels} channels; give --layout for a layout with that many.");
        }
        var virtualSurround = new VirtualSurroundSampleProvider(reader, new VirtualSurroundOptions { Layout = layout, Hrtf = model });
        var block = new float[2 * 4800];
        float peak = 0f;
        using var writer = path != null ? new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(reader.WaveFormat.SampleRate, 2)) : null;
        int read;
        while ((read = virtualSurround.Read(block)) > 0)
        {
            for (int i = 0; i < read; i++)
            {
                peak = Math.Max(peak, Math.Abs(block[i]));
                block[i] *= gain;
            }
            writer?.WriteSamples(block, 0, read);
        }
        return peak;
    }
}
