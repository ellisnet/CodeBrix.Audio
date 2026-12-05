using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>
/// Plays a scene live: through the shared output when it is stereo (the pool and the spatial scene,
/// or the scene's own output), through a multichannel device of its own when it has more channels. The
/// scene is updated from the output's own clock many times a second, and keys change it while it plays.
/// </summary>
internal static class LivePlayer
{
    private const double Lookahead = 0.15;

    /// <summary>Plays a scene until Q or Ctrl+C.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="options">The command line.</param>
    /// <param name="userSound">The user's sound, or null.</param>
    /// <param name="models">The head-related models (analytic first).</param>
    /// <returns>Zero.</returns>
    public static int Play(Scene scene, SampleOptions options, SampleBuffer userSound, IReadOnlyList<HrtfModel> models)
    {
        int rate = options.SampleRate;
        Console.WriteLine(scene.Title);
        Console.WriteLine();
        Console.WriteLine(scene.Description);
        Console.WriteLine();
        var running = SceneSetup.Start(scene, options, userSound, models, false, Lookahead, Console.WriteLine);
        var clock = new ClockedOutput(running.Output);
        if (clock.WaveFormat.Channels > 2)
        {
            return MultichannelOutput.Play(scene, clock, running.Layout, options, () => PrintKeys(scene), HandleKeys);
        }

        if (options.Device != null)
        {
            ChooseDevice(options.Device);
        }

        SharedAudioOutput.Configure(rate, 2);
        var pool = running.Context.Pool;
        var spatial = running.Context.Spatial;
        using var quit = new ManualResetEventSlim(false);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            quit.Set();
        };
        Console.CancelKeyPress += onCancel;

        try
        {
            using var output = new WaveOutEvent();
            output.Init(clock);
            PrintKeys(scene);
            output.Play();

            while (!quit.IsSet)
            {
                scene.Update(clock.Seconds);
                if (!HandleKeys(scene))
                {
                    quit.Set();
                    break;
                }
                quit.Wait(5);
            }

            Console.WriteLine("Stopping...");
            pool.StopAll(0.1);
            spatial.MasterGain = 0f;
            Thread.Sleep(250);
            output.Stop();
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            SharedAudioOutput.Shutdown();
        }

        return 0;
    }

    // Reads the keys waiting; false when the listener asked to quit.
    internal static bool HandleKeys(Scene scene)
    {
        while (!Console.IsInputRedirected && Console.KeyAvailable)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Q || key.Key == ConsoleKey.Escape)
            {
                return false;
            }
            if (key.KeyChar == 'h' || key.KeyChar == '?')
            {
                PrintKeys(scene);
                continue;
            }

            string said = scene.HandleKey(key.KeyChar);
            if (said != null)
            {
                Console.WriteLine($"  > {said}");
            }
        }
        return true;
    }

    private static void PrintKeys(Scene scene)
    {
        Console.WriteLine("Keys:");
        foreach (var key in scene.Keys)
        {
            Console.WriteLine($"  {key.Key}  {key.Help}");
        }
        Console.WriteLine("  h  this list");
        Console.WriteLine("  q  quit (or Ctrl+C)");
        Console.WriteLine();
    }

    private static void ChooseDevice(string namePart)
    {
        SharedAudioOutput.UsePlaybackDeviceSelector(devices =>
        {
            Console.WriteLine("Playback devices:");
            foreach (var device in devices)
            {
                Console.WriteLine($"  {device.Name}{(device.IsDefault ? " (default)" : "")}");
            }

            var matches = devices.Where(device => device.Name != null
                && device.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                Console.WriteLine($"No device's name contains '{namePart}'; using the default device.");
                return null;
            }

            Console.WriteLine($"Using: {matches[0].Name}");
            Console.WriteLine();
            return (DeviceInfo?)matches[0];
        });
    }
}
