using System;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio.Scenes;

/// <summary>
/// The base of the spatial sound scenes: they place looping sounds in the context's
/// <see cref="SpatialScene"/> and move the listener and the emitters, rather than starting plays
/// on the pool.
/// </summary>
/// <remarks>
/// Coordinates are the library's (OpenXR): +X right, +Y up, -Z ahead, metres; the listener starts
/// at the origin facing -Z. Everything a scene changes is a control-thread call on the scene, the
/// listener or an emitter - exactly what an application would do.
/// </remarks>
internal abstract class SpatialSceneBase : Scene
{
    /// <summary>The spatial scene.</summary>
    protected SpatialScene Space => Context.Spatial;

    /// <inheritdoc />
    public override void Update(double nowSeconds) => OnUpdate(nowSeconds);

    /// <summary>Makes any changes due at this time (the default makes none).</summary>
    /// <param name="nowSeconds">The scene clock.</param>
    protected virtual void OnUpdate(double nowSeconds)
    {
    }

    /// <summary>The user's sound if one was given, otherwise the generated one.</summary>
    /// <param name="generated">The generated sound.</param>
    /// <returns>The sound to use.</returns>
    protected SampleBuffer SoundOr(SampleBuffer generated) => Context.UserSound ?? generated;

    /// <summary>Adds an emitter that loops a recording for ever.</summary>
    /// <param name="sound">The recording.</param>
    /// <param name="options">The emitter's settings.</param>
    /// <returns>The emitter.</returns>
    protected SpatialEmitter AddLooping(SampleBuffer sound, SpatialEmitterOptions options) =>
        Space.AddEmitter(sound, options, new SamplePlaybackOptions { Loop = true });

    /// <summary>Binds ',' and '.' to the scene's overall level.</summary>
    protected void AddGainKeys()
    {
        AddKey(',', "quieter", () => ChangeGain(1f / 1.41f));
        AddKey('.', "louder", () => ChangeGain(1.41f));
    }

    /// <summary>Switches Doppler on or off for some emitters.</summary>
    /// <param name="on">On or off.</param>
    /// <param name="emitters">The emitters.</param>
    /// <returns>What changed.</returns>
    protected static string SetDoppler(bool on, params SpatialEmitter[] emitters)
    {
        foreach (var emitter in emitters)
        {
            emitter.DopplerEnabled = on;
        }
        return on ? "Doppler ON" : "Doppler OFF";
    }

    /// <summary>
    /// Moves to the next head-related model the sample has (the analytic head, then each SOFA file
    /// loaded with --sofa), wrapping round, and hands it to <paramref name="apply"/>.
    /// </summary>
    /// <param name="current">The index of the model in use; updated.</param>
    /// <param name="apply">Puts the model in use.</param>
    /// <returns>What changed.</returns>
    protected string NextModel(ref int current, Action<HrtfModel> apply)
    {
        var models = Context.HrtfModels;
        if (models == null || models.Count < 2)
        {
            return "Only the analytic head model is loaded (add --sofa <file> to switch to measured HRTFs).";
        }
        current = (current + 1) % models.Count;
        apply(models[current]);
        return "Head model: " + HrtfLibrary.NameOf(models[current]);
    }

    private string ChangeGain(float factor)
    {
        Space.MasterGain = Math.Clamp(Space.MasterGain * factor, 0.05f, 4f);
        return $"Level {20.0 * Math.Log10(Space.MasterGain):+0.0;-0.0} dB";
    }
}
