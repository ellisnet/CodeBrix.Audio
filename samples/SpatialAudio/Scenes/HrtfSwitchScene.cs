using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Switching at run time between the analytic head and measured HRTFs (SOFA files).</summary>
internal sealed class HrtfSwitchScene : SpatialSceneBase
{
    private int model;

    /// <inheritdoc />
    public override string Id => "hrtf";

    /// <inheritdoc />
    public override string Title => "Head models - the analytic head and measured HRTFs, switched while playing";

    /// <inheritdoc />
    public override string Description =>
        "The same scene - a rattle circling the head, chirps ahead and to the left, a quiet engine behind on " +
        "the right, footsteps half spatialised - rendered with each head-related model in turn: the built-in " +
        "analytic head, then every SOFA file given with --sofa (or found with --sofa-folder), switched while it " +
        "plays (a short crossfade, the two models' delays lined up). Listen for how each model places the " +
        "sounds - front/back, elevation, outside the head - and for every switch being clean.";

    /// <inheritdoc />
    public override double OfflineSeconds => Math.Max(24.0, 6.0 * ((Context?.HrtfModels?.Count ?? 1) + 1));

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions { Motion = OrbitMotion.AroundListener(2f, 6f) });
        AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions { Position = new Vector3(-1.5f, 0.3f, -2.5f) });
        AddLooping(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, 2.5f), Gain = 0.3f });
        AddLooping(SoundOr(GeneratedSounds.FootstepEvery(0.5)), new SpatialEmitterOptions { Position = new Vector3(0.5f, -1f, -1f), SpatialBlend = 0.5f, Gain = 0.6f });

        AddKey('m', "next head model", () => NextModel(ref model, m => Space.Hrtf = m));
        AddGainKeys();

        var models = Context.HrtfModels;
        int count = models?.Count ?? 1;
        AddStep(0.0, "Head model: " + HrtfLibrary.NameOf(Space.Hrtf), () => { });
        if (count < 2)
        {
            Context.Log("Only the analytic head is loaded; give --sofa <file> (repeatable) or --sofa-folder <folder> to compare measured HRTFs.");
        }
        for (int i = 1; i <= count; i++)
        {
            int index = i % count;
            AddStep(6.0 * i, "Head model: " + HrtfLibrary.NameOf(models[index]), () => { model = index; Space.Hrtf = models[index]; });
        }
    }
}
