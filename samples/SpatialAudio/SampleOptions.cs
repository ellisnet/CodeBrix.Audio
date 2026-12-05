using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using CodeBrix.Audio.Engine.Components;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>What the command line asked for.</summary>
internal sealed class SampleOptions
{
    /// <summary>list, play, render or help.</summary>
    public string Command { get; private set; } = "help";

    /// <summary>The scene id, or "all" (render only).</summary>
    public string SceneId { get; private set; }

    /// <summary>Where renders go (render only).</summary>
    public string OutputFolder { get; private set; }

    /// <summary>Render length in seconds; null for each scene's own.</summary>
    public double? Seconds { get; private set; }

    /// <summary>An audio file to use in place of the generated sounds; or null.</summary>
    public string SoundFile { get; private set; }

    /// <summary>The seed for every random choice.</summary>
    public ulong Seed { get; private set; } = 1;

    /// <summary>The output sample rate.</summary>
    public int SampleRate { get; private set; } = 48000;

    /// <summary>An impulse-response file for the convolution scenes; or null for a synthetic one.</summary>
    public string ImpulseResponseFile { get; private set; }

    /// <summary>Part of the name of the playback device to use (play only); or null for the default device.</summary>
    public string Device { get; private set; }

    /// <summary>The loudspeaker layout for the speaker scenes and for 'fold' (default 5.1).</summary>
    public SpeakerLayout Layout { get; private set; } = SpeakerLayout.Surround51;

    /// <summary>Whether --layout was given.</summary>
    public bool LayoutGiven { get; private set; }

    /// <summary>SOFA files to load as measured HRTFs, in the order given (--sofa, repeatable).</summary>
    public List<string> SofaFiles { get; } = new List<string>();

    /// <summary>A folder whose .sofa files are all loaded (--sofa-folder); or null.</summary>
    public string SofaFolder { get; private set; }

    /// <summary>An AmbiX file (4, 9 or 16 channels) for the Ambisonic file scene; or null for the generated field.</summary>
    public string AmbisonicFile { get; private set; }

    /// <summary>Whether a speaker scene is folded down to headphones (virtual surround) instead of played or written as N channels.</summary>
    public bool Fold { get; private set; }

    /// <summary>The acoustic location the location scenes start at (--location, a built-in's name or file name); or null.</summary>
    public string LocationName { get; private set; }

    /// <summary>The multichannel file to fold down to headphones ('fold' only).</summary>
    public string InputFile { get; private set; }

    /// <summary>Parses a command line.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="problem">What was wrong, when null is returned.</param>
    /// <returns>The options, or null when the command line is wrong.</returns>
    public static SampleOptions Parse(string[] args, out string problem)
    {
        problem = null;
        var options = new SampleOptions();
        if (args.Length == 0)
        {
            return options;
        }

        options.Command = args[0].ToLowerInvariant();
        int index = 1;
        if (options.Command is "play" or "render")
        {
            if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            {
                problem = $"'{options.Command}' needs a scene name.";
                return null;
            }
            options.SceneId = args[1];
            index = 2;
        }
        else if (options.Command == "fold")
        {
            if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
            {
                problem = "'fold' needs a multichannel WAV/FLAC/Ogg file.";
                return null;
            }
            options.InputFile = args[1];
            index = 2;
        }
        else if (options.Command is not ("list" or "help" or "--help" or "-h" or "render-locations" or "render-heard-inside"))
        {
            problem = $"Unknown command '{args[0]}'.";
            return null;
        }

        for (; index < args.Length; index++)
        {
            string name = args[index];
            if (name == "--fold")
            {
                options.Fold = true;
                continue;
            }
            if (index + 1 >= args.Length)
            {
                problem = $"{name} needs a value.";
                return null;
            }
            string value = args[++index];

            switch (name)
            {
                case "--output":
                    options.OutputFolder = value;
                    break;
                case "--seconds":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
                    {
                        problem = "--seconds needs a positive number.";
                        return null;
                    }
                    options.Seconds = seconds;
                    break;
                case "--file":
                    options.SoundFile = value;
                    break;
                case "--ir":
                    options.ImpulseResponseFile = value;
                    break;
                case "--seed":
                    if (!ulong.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
                    {
                        problem = "--seed needs a whole number.";
                        return null;
                    }
                    options.Seed = seed;
                    break;
                case "--rate":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rate) || rate < 8000 || rate > 384000)
                    {
                        problem = "--rate needs a sample rate between 8000 and 384000.";
                        return null;
                    }
                    options.SampleRate = rate;
                    break;
                case "--device":
                    options.Device = value;
                    break;
                case "--layout":
                    options.Layout = LayoutNamed(value);
                    options.LayoutGiven = true;
                    if (options.Layout == null)
                    {
                        problem = "--layout needs one of: stereo, quad, 5.1, 7.1, 5.1.2, 5.1.4, 7.1.4.";
                        return null;
                    }
                    break;
                case "--sofa":
                    options.SofaFiles.Add(value);
                    break;
                case "--sofa-folder":
                    options.SofaFolder = value;
                    break;
                case "--ambix":
                    options.AmbisonicFile = value;
                    break;
                case "--location":
                    options.LocationName = value;
                    break;
                default:
                    problem = $"Unknown option '{name}'.";
                    return null;
            }
        }

        if (options.Command is "render" or "render-locations" or "render-heard-inside" or "fold" && string.IsNullOrWhiteSpace(options.OutputFolder))
        {
            problem = $"'{options.Command}' needs --output <folder> (outside this repository).";
            return null;
        }

        return options;
    }

    /// <summary>A standard layout by name, or null.</summary>
    /// <param name="name">stereo, quad, 5.1, 7.1, 5.1.2, 5.1.4 or 7.1.4.</param>
    /// <returns>The layout, or null.</returns>
    public static SpeakerLayout LayoutNamed(string name) => name.ToLowerInvariant() switch
    {
        "stereo" or "2.0" => SpeakerLayout.Stereo,
        "quad" or "4.0" => SpeakerLayout.Quad,
        "5.1" => SpeakerLayout.Surround51,
        "7.1" => SpeakerLayout.Surround71,
        "5.1.2" => SpeakerLayout.Surround512,
        "5.1.4" => SpeakerLayout.Surround514,
        "7.1.4" => SpeakerLayout.Surround714,
        _ => null,
    };

    /// <summary>The help text.</summary>
    /// <returns>The text.</returns>
    public static string Usage()
    {
        var text = new StringBuilder();
        text.AppendLine("SpatialAudio - hear CodeBrix.Audio's variable-rate player and spatial sound (use headphones).");
        text.AppendLine();
        text.AppendLine("  SpatialAudio list");
        text.AppendLine("  SpatialAudio play <scene> [--file <audio file>] [--ir <ir file>] [--seed <n>] [--rate <hz>] [--device <name part>]");
        text.AppendLine("  SpatialAudio render <scene|all> --output <folder> [--seconds <s>] [--file <audio file>] [--ir <ir file>] [--seed <n>] [--rate <hz>]");
        text.AppendLine("  SpatialAudio render-locations --output <folder> [--file <audio file>] [--rate <hz>]");
        text.AppendLine("  SpatialAudio render-heard-inside --output <folder> [--file <audio file>] [--rate <hz>]");
        text.AppendLine("  SpatialAudio fold <multichannel file> --output <folder> [--layout <name>] [--sofa <file>]");
        text.AppendLine();
        text.AppendLine("Further options for play and render:");
        text.AppendLine("  --layout <stereo|quad|5.1|7.1|5.1.2|5.1.4|7.1.4>  the loudspeaker layout of the speaker scenes (default 5.1)");
        text.AppendLine("  --fold                  hear a speaker scene on headphones: folded down through virtual speakers");
        text.AppendLine("  --sofa <file>           load a SOFA file as a measured HRTF (repeatable); 'm' switches models live");
        text.AppendLine("  --sofa-folder <folder>  load every .sofa file in a folder");
        text.AppendLine("  --ambix <file>          an AmbiX file (4, 9 or 16 channels) for the ambix-file scene");
        text.AppendLine("  --location <name>       the acoustic location the locations and heard-inside scenes start at");
        text.AppendLine("                          (a built-in's name, e.g. \"Inside a helmet\", or its file name, e.g. inside-a-helmet)");
        text.AppendLine();
        text.AppendLine("play   listens live; the scene's keys change it, Q or Ctrl+C stops.");
        text.AppendLine("render writes <scene>.wav (32-bit float stereo) and <scene>.txt (what happens when) to a");
        text.AppendLine("       folder, which must be outside this repository.");
        text.AppendLine("render-locations writes one short <location>.wav per built-in acoustic location: the same dry phrase in each.");
        text.AppendLine("render-heard-inside writes one <location>.wav per heard-from-inside location (sound outside, listener");
        text.AppendLine("       inside): a two-second sampler dry, then speech-like, percussive and broadband material inside.");
        text.AppendLine("fold   writes <name>-headphones.wav: a multichannel bed (by channel count, or --layout) through virtual");
        text.AppendLine("       speakers for headphones, with the first --sofa model if one is given, else the analytic head.");
        text.AppendLine("A speaker scene renders <scene>-<layout>.wav with the layout's channels (WAV channel order); played live");
        text.AppendLine("it opens the --device (or the default device) with that many channels.");
        text.AppendLine("--file plays a WAV/MP3/FLAC/Ogg file of your own in place of the generated sounds.");
        text.AppendLine("--ir   uses an impulse-response file of your own in the convolution and hybrid scenes (a synthetic one otherwise).");
        text.AppendLine("--seed changes every random choice (default 1); the same seed renders the same file.");
        text.AppendLine("--rate is the output sample rate (default 48000).");
        text.AppendLine();
        text.AppendLine("Scenes:");
        foreach (var scene in SceneRegistry.All)
        {
            text.AppendLine($"  {scene.Id,-15} {scene.Title}");
        }
        return text.ToString();
    }
}
