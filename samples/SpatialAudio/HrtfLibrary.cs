using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.Audio.Sofa;
using CodeBrix.Audio.Spatial.Hrtf;

namespace SpatialAudio;

/// <summary>
/// The head-related models the sample can switch between: the built-in analytic head, then every SOFA
/// file the command line names (--sofa, repeatable) or finds in a folder (--sofa-folder). The SOFA files
/// stay wherever the user keeps them; nothing is copied.
/// </summary>
internal static class HrtfLibrary
{
    /// <summary>Loads the models.</summary>
    /// <param name="options">The command line.</param>
    /// <param name="log">Where to say what was loaded.</param>
    /// <returns>The analytic head first, then each SOFA model.</returns>
    public static IReadOnlyList<HrtfModel> Load(SampleOptions options, Action<string> log)
    {
        var models = new List<HrtfModel> { AnalyticHeadModel.Default };
        var files = new List<string>(options.SofaFiles);
        if (options.SofaFolder != null)
        {
            files.AddRange(Directory.GetFiles(options.SofaFolder, "*.sofa").OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }
        foreach (var file in files)
        {
            var model = SofaHrtf.Load(file);
            models.Add(model);
            log($"Loaded {Path.GetFileName(file)} as a measured HRTF ({model.Name}).");
        }
        return models;
    }

    /// <summary>A short display name for a model.</summary>
    public static string NameOf(HrtfModel model) => model is SofaHrtf ? "SOFA: " + model.Name : model.Name;
}
