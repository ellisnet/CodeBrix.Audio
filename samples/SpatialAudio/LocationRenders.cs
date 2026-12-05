using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio;

/// <summary>
/// Writes one short WAV per built-in acoustic location - the same dry phrase, once, in each - for
/// comparing the places side by side (<c>render-locations</c>).
/// </summary>
internal static class LocationRenders
{
    private const int Channels = 2;

    /// <summary>The level every location file is rendered at (the small, live rooms are loud).</summary>
    public const float MasterGain = 0.5f;

    /// <summary>Renders every built-in location.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="userSound">The user's sound, or null for the generated phrase.</param>
    public static void RenderAll(SampleOptions options, SampleBuffer userSound)
    {
        int rate = options.SampleRate;
        var phrase = userSound ?? GeneratedSounds.Phrase();
        var index = new StringBuilder();
        index.AppendLine("One file per built-in acoustic location: the same dry phrase, once, ahead and a little to the");
        index.AppendLine("left of a listener near the middle of the place - 2.5 m away, or a third of the room's depth in");
        index.AppendLine("small rooms, turned down to match so the direct sound is equally loud in every file - binaural, for");
        index.AppendLine("headphones, followed by as much of the tail as fits (up to 6 s after the phrase). 32-bit float");
        index.AppendLine("stereo, all at the same master gain (-6 dB), so the places compare.");
        index.AppendLine();

        foreach (var location in AcousticLocations.All)
        {
            string file = FileName(location) + ".wav";
            double tail = location.Kind == AcousticLocationKind.None ? 0.5 : Math.Min(6.0, location.DecayTimes.Max * 0.9 + 0.5);
            double seconds = phrase.Duration.TotalSeconds + tail;

            var scene = new SpatialScene(rate, new SpatialSceneOptions { Location = location });
            scene.MasterGain = MasterGain;
            scene.AddEmitter(phrase, new SpatialEmitterOptions
            {
                Position = Scenes.LocationScenes.PlaceFor(location),
                Gain = Scenes.LocationScenes.GainFor(location),
                RemoveWhenSourceEnds = false,
            });

            long total = (long)Math.Round(seconds * rate);
            var block = new float[480 * Channels];
            float peak = 0f;
            using (var writer = new WaveFileWriter(Path.Combine(options.OutputFolder, file), WaveFormat.CreateIeeeFloatWaveFormat(rate, Channels)))
            {
                for (long frame = 0; frame < total; frame += 480)
                {
                    int frames = (int)Math.Min(480, total - frame);
                    scene.Read(block.AsSpan(0, frames * Channels));
                    for (int i = 0; i < frames * Channels; i++)
                    {
                        peak = Math.Max(peak, Math.Abs(block[i]));
                    }

                    writer.WriteSamples(block, 0, frames * Channels);
                }
            }

            string line = location.Kind == AcousticLocationKind.None
                ? $"{file,-24} {seconds,4:F1} s  none (dry)"
                : string.Format(CultureInfo.InvariantCulture,
                    "{0,-24} {1,4:F1} s  decay {2:F2} / {3:F2} / {4:F2} s, pre-delay {5:F0} ms, wet {6:F2}{7}",
                    file, seconds, location.DecayTimes.Low, location.DecayTimes.Mid, location.DecayTimes.High,
                    location.PreDelaySeconds * 1000f, location.WetLevel,
                    location.Echoes.Count > 0 ? ", echoes at " + string.Join(", ", location.Echoes.Select(e => e.DelaySeconds.ToString("F2", CultureInfo.InvariantCulture) + " s")) : "");
            line += string.Format(CultureInfo.InvariantCulture, "  (peak {0:F1} dBFS)", 20.0 * Math.Log10(Math.Max(peak, 1e-9f)));
            index.AppendLine(line);
            Console.WriteLine(line);
        }

        File.WriteAllText(Path.Combine(options.OutputFolder, "locations.txt"), index.ToString());
        Console.WriteLine($"Wrote {AcousticLocations.All.Count} files and locations.txt to {options.OutputFolder}");
    }

    /// <summary>A location's file name: its name in lower case with dashes for spaces.</summary>
    /// <param name="location">The location.</param>
    /// <returns>The name, without extension.</returns>
    public static string FileName(AcousticLocation location) =>
        location.Name.ToLowerInvariant().Replace(' ', '-');
}
