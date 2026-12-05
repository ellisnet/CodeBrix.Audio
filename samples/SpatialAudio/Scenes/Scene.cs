using System;
using System.Collections.Generic;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Wave;

namespace SpatialAudio.Scenes;

/// <summary>
/// One thing to listen to: a scene schedules plays on the pool as its clock advances, answers
/// keys when heard live, and carries a script of timed changes for its offline render.
/// </summary>
/// <remarks>
/// A scene is driven the same way live and offline. The host calls <see cref="Update"/> with the
/// pool's clock - the output samples rendered so far, in seconds - many times a second, and the
/// scene starts every play due before that time plus <see cref="SceneContext.LookaheadSeconds"/>,
/// using the play's start delay to put it on its exact sample. Offline, the host also runs the
/// <see cref="OfflineScript"/>: the same changes the keys make live, at fixed times, so a render
/// walks through what the scene can show.
/// </remarks>
internal abstract class Scene
{
    private readonly List<SceneKey> keys = new List<SceneKey>();
    private readonly List<SceneStep> steps = new List<SceneStep>();

    /// <summary>The name the command line selects the scene by.</summary>
    public abstract string Id { get; }

    /// <summary>A one-line title.</summary>
    public abstract string Title { get; }

    /// <summary>What to listen for.</summary>
    public abstract string Description { get; }

    /// <summary>How long the offline render lasts when no length is given, in seconds.</summary>
    public abstract double OfflineSeconds { get; }

    /// <summary>The keys the scene answers live.</summary>
    public IReadOnlyList<SceneKey> Keys => keys;

    /// <summary>The timed changes the offline render makes, in time order.</summary>
    public IReadOnlyList<SceneStep> OfflineScript => steps;

    /// <summary>What the scene runs against: the pool, the rate, the user's sound.</summary>
    protected SceneContext Context { get; private set; }

    /// <summary>Prepares the scene to run against a context; its clock starts at <paramref name="startSeconds"/>.</summary>
    /// <param name="context">The context.</param>
    /// <param name="startSeconds">The pool clock now.</param>
    public void Begin(SceneContext context, double startSeconds)
    {
        Context = context;
        keys.Clear();
        steps.Clear();
        OnBegin(startSeconds);
        steps.Sort((a, b) => a.AtSeconds.CompareTo(b.AtSeconds));
    }

    /// <summary>
    /// The settings the host creates the context's <see cref="SpatialScene"/> with; null (the default)
    /// for the usual stereo headphone scene. Speaker scenes ask for <see cref="SpatialOutputMode.Speakers"/>.
    /// </summary>
    /// <param name="layout">The loudspeaker layout the command line chose.</param>
    /// <returns>The settings, or null.</returns>
    public virtual SpatialSceneOptions SpatialOptions(SpeakerLayout layout) => null;

    /// <summary>
    /// What the host plays or renders, when the scene does not use the usual mix of the pool and the
    /// stereo spatial scene (a speaker scene's N channels, an Ambisonic playback, a virtual-surround
    /// fold-down); null for the usual mix. Called once, after <see cref="Begin"/>.
    /// </summary>
    /// <returns>The output, or null.</returns>
    public virtual ISampleProvider CreateOutput() => null;

    /// <summary>A suffix for the render's file name (for example the speaker layout), or null.</summary>
    public virtual string RenderSuffix => null;

    /// <summary>Starts every play due before <paramref name="nowSeconds"/> plus the lookahead, and makes any changes due now.</summary>
    /// <param name="nowSeconds">The pool clock.</param>
    public abstract void Update(double nowSeconds);

    /// <summary>Runs the action bound to a key, if any.</summary>
    /// <param name="key">The key, as typed.</param>
    /// <returns>A line saying what changed, or null when the key means nothing here.</returns>
    public string HandleKey(char key)
    {
        foreach (var binding in keys)
        {
            if (char.ToLowerInvariant(binding.Key) == char.ToLowerInvariant(key))
            {
                return binding.Action();
            }
        }
        return null;
    }

    /// <summary>Builds the scene's sounds, keys and offline script.</summary>
    /// <param name="startSeconds">The pool clock when the scene starts.</param>
    protected abstract void OnBegin(double startSeconds);

    /// <summary>Binds a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="help">What it does, for the help line.</param>
    /// <param name="action">Does it, and says what changed.</param>
    protected void AddKey(char key, string help, Func<string> action) => keys.Add(new SceneKey(key, help, action));

    /// <summary>Adds a timed change to the offline script.</summary>
    /// <param name="atSeconds">When, on the scene's clock.</param>
    /// <param name="description">What the listener should hear from then on.</param>
    /// <param name="action">The change (often the same one a key makes).</param>
    protected void AddStep(double atSeconds, string description, Action action) =>
        steps.Add(new SceneStep(atSeconds, description, action));
}
