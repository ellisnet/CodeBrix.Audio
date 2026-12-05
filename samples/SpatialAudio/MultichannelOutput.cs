using System;
using System.Linq;
using System.Threading;
using CodeBrix.Audio.Engine.Abstracts;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;
using CodeBrix.Audio.Wave;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>
/// Live playback of more than two channels. The library's shared output is mono or stereo, so a speaker
/// scene is played here straight through the bundled engine: a playback device opened with the layout's
/// channel count (the --device one, or the system default) and a component that reads the scene.
/// </summary>
internal static class MultichannelOutput
{
    /// <summary>Plays until Q or Ctrl+C.</summary>
    public static int Play(Scene scene, ClockedOutput source, SpeakerLayout layout, SampleOptions options, Action printKeys, Func<Scene, bool> handleKeys)
    {
        int channels = source.WaveFormat.Channels;
        var format = new AudioFormat
        {
            Format = SampleFormat.F32,
            Channels = channels,
            Layout = AudioFormat.GetLayoutFromChannels(channels),
            SampleRate = source.WaveFormat.SampleRate,
        };

        using var engine = new MiniAudioEngine();
        engine.UpdateAudioDevicesInfo();
        var devices = engine.PlaybackDevices ?? Array.Empty<DeviceInfo>();
        DeviceInfo? chosen = null;
        if (options.Device != null)
        {
            Console.WriteLine("Playback devices:");
            foreach (var device in devices)
            {
                Console.WriteLine($"  {device.Name}{(device.IsDefault ? " (default)" : "")}");
            }
            var match = devices.Where(d => d.Name != null && d.Name.Contains(options.Device, StringComparison.OrdinalIgnoreCase)).ToList();
            if (match.Count > 0)
            {
                chosen = match[0];
                Console.WriteLine($"Using: {match[0].Name}");
            }
            else
            {
                Console.WriteLine($"No device's name contains '{options.Device}'; using the default device.");
            }
        }

        Console.WriteLine($"Opening the device with {channels} channels ({layout?.Name ?? "unknown layout"}). A device with fewer " +
            "speakers drops or folds the rest itself; to hear the layout on headphones use --fold.");
        using var quit = new ManualResetEventSlim(false);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            quit.Set();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            using var playback = engine.InitializePlaybackDevice(chosen, format, null);
            var reader = new ProviderComponent(engine, format, source);
            playback.MasterMixer.AddComponent(reader);
            playback.Start();
            printKeys();
            while (!quit.IsSet)
            {
                scene.Update(source.Seconds);
                if (!handleKeys(scene))
                {
                    break;
                }
                quit.Wait(5);
            }
            Console.WriteLine("Stopping...");
            playback.Stop();
            playback.MasterMixer.RemoveComponent(reader);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
        return 0;
    }

    // Reads a sample provider into the engine's mixer.
    private sealed class ProviderComponent : SoundComponent
    {
        private readonly ISampleProvider source;

        public ProviderComponent(AudioEngine engine, AudioFormat format, ISampleProvider source)
            : base(engine, format)
        {
            this.source = source;
        }

        public override string Name { get; set; } = "Spatial scene";

        protected override void GenerateAudio(Span<float> buffer, int channels)
        {
            int read = source.Read(buffer);
            buffer.Slice(read).Clear();
        }
    }
}
