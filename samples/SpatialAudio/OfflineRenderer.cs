using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>
/// Renders a scene to a WAV file, faster than real time and exactly the same every time for the
/// same seed: the scene's clock is the number of samples written.
/// </summary>
internal static class OfflineRenderer
{
    /// <summary>Renders one scene.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="options">The command line.</param>
    /// <param name="userSound">The user's sound, or null.</param>
    /// <param name="models">The head-related models (analytic first).</param>
    /// <returns>The WAV file written.</returns>
    public static string Render(Scene scene, SampleOptions options, SampleBuffer userSound, IReadOnlyList<HrtfModel> models)
    {
        int rate = options.SampleRate;
        var timeline = new StringBuilder();
        var pending = new List<string>();
        void Log(string line)
        {
            Console.WriteLine(line);
            timeline.AppendLine(line);
        }

        // The scene starts before the header is written (its output decides the channel count); what it
        // says while starting is kept and logged after the header.
        Action<string> sink = pending.Add;
        var running = SceneSetup.Start(scene, options, userSound, models, true, 0.1, line => sink(line));
        var output = running.Output;
        double seconds = options.Seconds ?? scene.OfflineSeconds;
        int channels = output.WaveFormat.Channels;
        string name = scene.Id + (scene.RenderSuffix != null ? "-" + scene.RenderSuffix : "") + (options.Fold && scene.RenderSuffix != null ? "-headphones" : "");
        string wavPath = Path.Combine(options.OutputFolder, name + ".wav");
        string timelinePath = Path.Combine(options.OutputFolder, name + ".txt");

        Log($"{scene.Title}");
        string shape = channels == 2 ? "stereo" : running.Layout != null ? $"{channels} channels ({running.Layout.Name}, WAV channel order)" : $"{channels} channels";
        Log($"{name}.wav: {seconds:F1} s, {rate} Hz, {shape}, 32-bit float, seed {options.Seed}" +
            (userSound != null ? $", sound from {Path.GetFileName(options.SoundFile)}" : ", generated sounds"));
        Log("");
        Log(Wrap(scene.Description));
        Log("");
        foreach (var line in pending)
        {
            Log(line);
        }
        sink = Log;
        var steps = scene.OfflineScript.ToList();

        int blockFrames = Math.Max(1, rate / 100);
        long totalFrames = (long)Math.Round(seconds * rate);
        var block = new float[blockFrames * channels];
        float peak = 0f;
        int nextStep = 0;

        using (var writer = new WaveFileWriter(wavPath, SceneSetup.FileFormat(rate, channels, running.Layout)))
        {
            for (long frame = 0; frame < totalFrames; frame += blockFrames)
            {
                double now = (double)frame / rate;
                while (nextStep < steps.Count && steps[nextStep].AtSeconds <= now)
                {
                    Log($"{FormatTime(steps[nextStep].AtSeconds)}  {steps[nextStep].Description}");
                    steps[nextStep].Action();
                    nextStep++;
                }

                scene.Update(now);
                int frames = (int)Math.Min(blockFrames, totalFrames - frame);
                int read = output.Read(block.AsSpan(0, frames * channels));
                block.AsSpan(read, frames * channels - read).Clear();
                for (int i = 0; i < frames * channels; i++)
                {
                    peak = Math.Max(peak, Math.Abs(block[i]));
                }
                writer.WriteSamples(block, 0, frames * channels);
            }
        }

        Log("");
        Log($"Peak level {20.0 * Math.Log10(Math.Max(peak, 1e-9f)):F1} dBFS" +
            (peak > 1f ? " - ABOVE FULL SCALE: a 32-bit float file keeps it, but turn it down before playing" : ""));
        File.WriteAllText(timelinePath, timeline.ToString());
        Console.WriteLine($"Wrote {wavPath}");
        Console.WriteLine($"Wrote {timelinePath}");
        Console.WriteLine();
        return wavPath;
    }

    private static string FormatTime(double seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(@"m\:ss\.f", CultureInfo.InvariantCulture);

    private static string Wrap(string text, int width = 96)
    {
        var result = new StringBuilder();
        int column = 0;
        foreach (var word in text.Split(' '))
        {
            if (column > 0 && column + 1 + word.Length > width)
            {
                result.AppendLine();
                column = 0;
            }
            if (column > 0)
            {
                result.Append(' ');
                column++;
            }
            result.Append(word);
            column += word.Length;
        }
        return result.ToString();
    }
}
