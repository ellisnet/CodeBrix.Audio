using System;
using System.Globalization;
using System.IO;
using System.Text;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio;

/// <summary>
/// Writes one WAV per built-in heard-from-inside location (<c>render-heard-inside</c>): the two-second
/// sampler DRY, then the whole test material inside the location, so each file is a before-and-after.
/// </summary>
internal static class HeardInsideRenders
{
    private const int Channels = 2;
    private const double DrySeconds = 2.0;
    private const double PauseSeconds = 0.6;

    /// <summary>Renders every heard-from-inside location.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="userSound">The user's sound (used for both parts), or null for the generated material.</param>
    public static void RenderAll(SampleOptions options, SampleBuffer userSound)
    {
        int rate = options.SampleRate;
        var dryPart = userSound ?? HeardInsideSounds.Sampler();
        var insidePart = userSound ?? HeardInsideSounds.Material();
        var index = new StringBuilder();
        index.AppendLine("One file per built-in heard-from-inside location (the sound is OUTSIDE, the listener INSIDE");
        index.AppendLine("something). Each file: a two-second sampler (kick, hat, snare, two speech-like syllables, a");
        index.AppendLine("rising pluck, chirps) DRY, a pause, then inside the location: the same sampler, the broadband");
        index.AppendLine("phrase of the other location scenes, speech-like syllables and a drum pattern, and the tail.");
        index.AppendLine("Binaural (headphones), the source 2.5 m ahead and a little to the left, 32-bit float stereo, all");
        index.AppendLine("at the same master gain (-6 dB) as the render-locations files.");
        index.AppendLine();

        foreach (var location in AcousticLocations.HeardFromInside)
        {
            string file = LocationRenders.FileName(location) + ".wav";
            double tail = Math.Min(3.0, location.DecayTimes.Max * 0.9 + 0.5);
            double insideSeconds = insidePart.Duration.TotalSeconds + tail;
            var barrier = location.Barrier.Value;
            float dryPeak, insidePeak;
            double dryRms, insideRms, insideSamplerRms;

            using (var writer = new WaveFileWriter(Path.Combine(options.OutputFolder, file), WaveFormat.CreateIeeeFloatWaveFormat(rate, Channels)))
            {
                (dryPeak, dryRms, _) = Write(writer, Scene(rate, AcousticLocation.None, dryPart, location), DrySeconds, rate);
                Write(writer, null, PauseSeconds, rate);
                (insidePeak, insideRms, insideSamplerRms) = Write(writer, Scene(rate, location, insidePart, location), insideSeconds, rate);
            }

            string line = string.Format(CultureInfo.InvariantCulture,
                "{0,-36} barrier {1,5:F0} Hz {2,2} dB/oct -{3,2:F0} dB{4}; space decay {5:F2} / {6:F2} / {7:F2} s; " +
                "sampler RMS dry {8:F1} / inside {9:F1} dBFS; peak dry {10:F1} / inside {11:F1} dBFS",
                file, barrier.CutoffHz, barrier.SlopeDecibelsPerOctave, barrier.LevelDropDecibels,
                barrier.HasPanelResonance ? string.Format(CultureInfo.InvariantCulture, ", panel {0:F0} Hz +{1:F0} dB", barrier.PanelResonanceHz, barrier.PanelResonanceGainDecibels) : "",
                location.DecayTimes.Low, location.DecayTimes.Mid, location.DecayTimes.High,
                Db(dryRms), Db(insideSamplerRms), Db(dryPeak), Db(insidePeak));
            index.AppendLine(line);
            Console.WriteLine(line);
        }

        File.WriteAllText(Path.Combine(options.OutputFolder, "heard-inside.txt"), index.ToString());
        Console.WriteLine($"Wrote {AcousticLocations.HeardFromInside.Count} files and heard-inside.txt to {options.OutputFolder}");
    }

    private static SpatialScene Scene(int rate, AcousticLocation location, SampleBuffer sound, AcousticLocation placedFor)
    {
        var scene = new SpatialScene(rate, new SpatialSceneOptions { Location = location });
        scene.MasterGain = LocationRenders.MasterGain;
        scene.AddEmitter(sound, new SpatialEmitterOptions
        {
            Position = Scenes.LocationScenes.PlaceFor(placedFor),
            Gain = Scenes.LocationScenes.GainFor(placedFor),
            RemoveWhenSourceEnds = false,
        });
        return scene;
    }

    // Writes `seconds` of a scene (or silence for null); returns its peak, its RMS, and the RMS of its
    // first two seconds (the sampler, to compare with the dry one).
    private static (float Peak, double Rms, double FirstRms) Write(WaveFileWriter writer, SpatialScene scene, double seconds, int rate)
    {
        long total = (long)Math.Round(seconds * rate);
        long firstFrames = (long)Math.Round(DrySeconds * rate);
        var block = new float[480 * Channels];
        float peak = 0f;
        double energy = 0.0;
        double firstEnergy = 0.0;
        for (long frame = 0; frame < total; frame += 480)
        {
            int frames = (int)Math.Min(480, total - frame);
            if (scene != null)
            {
                scene.Read(block.AsSpan(0, frames * Channels));
            }
            else
            {
                Array.Clear(block);
            }

            for (int i = 0; i < frames * Channels; i++)
            {
                peak = Math.Max(peak, Math.Abs(block[i]));
                energy += (double)block[i] * block[i];
                if (frame + i / Channels < firstFrames)
                {
                    firstEnergy += (double)block[i] * block[i];
                }
            }

            writer.WriteSamples(block, 0, frames * Channels);
        }

        return (peak, Math.Sqrt(energy / Math.Max(1, total * Channels)), Math.Sqrt(firstEnergy / Math.Max(1, Math.Min(total, firstFrames) * Channels)));
    }

    private static double Db(double value) => 20.0 * Math.Log10(Math.Max(value, 1e-9));
}
