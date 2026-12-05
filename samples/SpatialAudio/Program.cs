using System;
using System.IO;
using System.Linq;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Scenes;

namespace SpatialAudio;

/// <summary>
/// The entry point: read the command line, keep renders out of the repository, and list, play or
/// render scenes.
/// </summary>
internal static class Program
{
    /// <summary>Runs the sample.</summary>
    /// <param name="args">The command line; <c>help</c> prints what it takes.</param>
    /// <returns>Zero on success.</returns>
    internal static int Main(string[] args)
    {
        var options = SampleOptions.Parse(args, out var problem);
        if (options == null)
        {
            Console.Error.WriteLine(problem);
            Console.Error.WriteLine();
            Console.Error.WriteLine(SampleOptions.Usage());
            return 2;
        }

        switch (options.Command)
        {
            case "list":
                foreach (var scene in SceneRegistry.All)
                {
                    Console.WriteLine($"{scene.Id,-15} {scene.Title}");
                }
                return 0;
            case "play":
            case "render":
            case "render-locations":
            case "render-heard-inside":
            case "fold":
                break;
            default:
                Console.WriteLine(SampleOptions.Usage());
                return 0;
        }

        try
        {
            var userSound = options.SoundFile != null ? SampleBuffer.FromFile(options.SoundFile) : null;
            var models = HrtfLibrary.Load(options, Console.WriteLine);

            if (options.Command == "play")
            {
                var scene = SceneRegistry.Find(options.SceneId);
                if (scene == null)
                {
                    return UnknownScene(options.SceneId);
                }
                return LivePlayer.Play(scene, options, userSound, models);
            }

            if (RepositoryGuard.IsInsideRepository(options.OutputFolder))
            {
                Console.Error.WriteLine(
                    $"--output is '{options.OutputFolder}', which is inside the repository at " +
                    $"'{RepositoryGuard.FindRepositoryRoot()}'. Renders are audio and do not belong in " +
                    "source control; point this somewhere else.");
                return 2;
            }

            if (options.Command == "fold")
            {
                Directory.CreateDirectory(options.OutputFolder);
                FoldDown.Run(options, models);
                return 0;
            }

            if (options.Command == "render-locations")
            {
                Directory.CreateDirectory(options.OutputFolder);
                LocationRenders.RenderAll(options, userSound);
                return 0;
            }

            if (options.Command == "render-heard-inside")
            {
                Directory.CreateDirectory(options.OutputFolder);
                HeardInsideRenders.RenderAll(options, userSound);
                return 0;
            }

            var scenes = string.Equals(options.SceneId, "all", StringComparison.OrdinalIgnoreCase)
                ? SceneRegistry.All.ToList()
                : new[] { SceneRegistry.Find(options.SceneId) }.Where(scene => scene != null).ToList();
            if (scenes.Count == 0)
            {
                return UnknownScene(options.SceneId);
            }

            Directory.CreateDirectory(options.OutputFolder);
            foreach (var scene in scenes)
            {
                OfflineRenderer.Render(scene, options, userSound, models);
            }
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
            or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static int UnknownScene(string id)
    {
        Console.Error.WriteLine($"There is no scene called '{id}'. Scenes: " +
            string.Join(", ", SceneRegistry.All.Select(scene => scene.Id)) + ".");
        return 2;
    }
}
