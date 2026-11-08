using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using CodeBrix.Audio.Engine.Backends.MiniAudio;
using CodeBrix.Audio.Engine.Backends.MiniAudio.Enums;
using CodeBrix.Audio.Engine.Enums;
using CodeBrix.Audio.Engine.Structs;
using SilverAssertions;
using SilverAssertions.Numeric;
using SilverAssertions.Primitives;
using Xunit;

namespace CodeBrix.Audio.Engine.Tests;

/// <summary>
/// Real-device tests for capture through the miniaudio backend: every capture device on every backend this
/// platform offers is opened, recorded from briefly, and its OS device id and capture timestamps reported.
/// Opt-in, because it opens microphones.
/// </summary>
public class MiniAudioCaptureDeviceTests
{
    /// <summary>Set to "1" to run the real-device capture test.</summary>
    private const string CaptureEnvVar = "CODEBRIX_AUDIO_ENGINE_RUN_CAPTURE_TESTS";

    /// <summary>Optional: seconds to record from each device (default 3). A minute or more shows a drift figure.</summary>
    private const string SecondsEnvVar = "CODEBRIX_AUDIO_ENGINE_CAPTURE_SECONDS";

    /// <summary>Optional: only devices whose name or OS id contains this text.</summary>
    private const string FilterEnvVar = "CODEBRIX_AUDIO_ENGINE_CAPTURE_DEVICE";

    private static IEnumerable<MiniAudioBackend> BackendsToTry()
    {
        if (OperatingSystem.IsLinux()) return [MiniAudioBackend.PulseAudio, MiniAudioBackend.Alsa];
        if (OperatingSystem.IsWindows()) return [MiniAudioBackend.Wasapi];
        if (OperatingSystem.IsMacOS()) return [MiniAudioBackend.CoreAudio];
        return MiniAudioEngine.AvailableBackends;
    }

    [Fact]
    public void Captures_from_every_device_with_os_ids_and_frame_count_timestamps()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(CaptureEnvVar) == "1",
            $"Opt-in capture test. Set {CaptureEnvVar}=1 to record briefly from every real capture device.");

        //Arrange
        var output = TestContext.Current.TestOutputHelper;
        var seconds = double.TryParse(Environment.GetEnvironmentVariable(SecondsEnvVar), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var s) ? s : 3.0;
        var filter = Environment.GetEnvironmentVariable(FilterEnvVar);
        var format = new AudioFormat { Format = SampleFormat.F32, Channels = 1, SampleRate = 48000 };
        var opened = 0;

        foreach (var backend in BackendsToTry())
        {
            MiniAudioEngine engine;
            try
            {
                engine = new MiniAudioEngine([backend]);
            }
            catch (InvalidOperationException e)
            {
                output?.WriteLine($"[{backend}] not available: {e.Message}");
                continue;
            }

            using (engine)
            {
                engine.UpdateAudioDevicesInfo();
                output?.WriteLine($"[{backend}] active backend {engine.ActiveBackend}, {engine.CaptureDevices.Length} capture device(s)");

                foreach (var info in engine.CaptureDevices)
                {
                    // ALSA's "null" PCM produces silence as fast as it is read, with no clock behind it at all.
                    if (info.OsDeviceIdBackend == "alsa" && info.OsDeviceId == "null") continue;

                    if (!string.IsNullOrEmpty(filter) &&
                        !(info.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                          (info.OsDeviceId?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)))
                        continue;

                    output?.WriteLine($"  {info.OsDeviceIdBackend}:{info.OsDeviceId}  \"{info.Name}\"{(info.IsDefault ? " (default)" : "")}");
                    var stamps = new List<AudioCaptureTimestamp>();
                    var gate = new object();

                    try
                    {
                        using var device = engine.InitializeCaptureDevice(info, format);
                        device.OnAudioCaptured += (_, _, timestamp) => { lock (gate) stamps.Add(timestamp); };

                        //Act
                        device.Start();
                        Thread.Sleep(TimeSpan.FromSeconds(seconds));
                        device.Stop();
                    }
                    catch (Exception e) when (e is InvalidOperationException or MiniaudioException)
                    {
                        output?.WriteLine($"    could not open: {e.Message}");
                        continue;
                    }

                    //Assert
                    AudioCaptureTimestamp[] copy;
                    lock (gate) copy = [.. stamps];
                    if (copy.Length == 0)
                    {
                        output?.WriteLine("    no buffers delivered");
                        continue;
                    }

                    opened++;
                    Report(output, copy);

                    copy[0].FrameIndex.Should().Be(0);
                    copy[0].IsDiscontinuity.Should().BeTrue();
                    for (var i = 1; i < copy.Length; i++)
                    {
                        copy[i].Timestamp.Should().BeGreaterThan(copy[i - 1].Timestamp);
                        if (!copy[i].IsDiscontinuity)
                            copy[i].FrameIndex.Should().Be(copy[i - 1].FrameIndex + copy[i - 1].FrameCount);
                    }
                }
            }
        }

        output?.WriteLine($"{opened} device(s) recorded from");
    }

    private static void Report(ITestOutputHelper output, AudioCaptureTimestamp[] stamps)
    {
        if (output == null) return;

        double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        var last = stamps[^1];
        var frames = last.FrameIndex + last.FrameCount;
        var sizes = stamps.Select(t => t.FrameCount).Distinct().OrderBy(x => x).ToArray();
        // How late each settled buffer arrived relative to the frame-count timeline (end of buffer, latency included).
        var settled = stamps.Where(t => t.IsSettled).ToArray();
        var lateness = (settled.Length > 0 ? settled : stamps)
            .Select(t => Ms(t.ArrivalTimestamp - (t.EndTimestamp + t.LatencyTicks))).ToArray();
        var wall = Ms(last.ArrivalTimestamp - stamps[0].ArrivalTimestamp);
        var counted = (frames - stamps[0].FrameCount) * 1000.0 / last.SampleRate;

        output.WriteLine($"    {stamps.Length} buffers, {frames} frames @ {last.SampleRate} Hz, buffer sizes [{string.Join(",", sizes)}]");
        output.WriteLine($"    first buffer: timestamp {Ms(stamps[0].Timestamp):F3} ms, arrival {Ms(stamps[0].ArrivalTimestamp):F3} ms");
        output.WriteLine($"    {(settled.Length > 0 ? "settled " : "")}arrival after frame-count end: min {lateness.Min():F3} ms, median {lateness.OrderBy(x => x).ElementAt(lateness.Length / 2):F3} ms, max {lateness.Max():F3} ms");
        output.WriteLine($"    arrival span {wall:F1} ms vs frames counted {counted:F1} ms; discontinuities after the first: {stamps.Skip(1).Count(t => t.IsDiscontinuity)}");
        output.WriteLine($"    settled: {last.IsSettled}; drift: {(last.DriftPpm is { } ppm ? $"{ppm:F1} ppm, correction {Ms(last.DriftCorrectionTicks ?? 0):F3} ms" : "not yet measured")}");
    }
}
