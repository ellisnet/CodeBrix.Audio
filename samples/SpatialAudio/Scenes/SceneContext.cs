using System;
using System.Collections.Generic;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Hrtf;
using CodeBrix.Audio.Wave.SampleProviders;

namespace SpatialAudio.Scenes;

/// <summary>What a scene runs against.</summary>
/// <param name="Pool">The pool every play goes to.</param>
/// <param name="Spatial">The spatial scene (listener and emitters), mixed with the pool; read in step with it, so the pool's clock is its clock too.</param>
/// <param name="SampleRate">The output sample rate.</param>
/// <param name="UserSound">A recording the user pointed the sample at, used in place of the generated sounds; or null.</param>
/// <param name="Seed">The seed for every random choice the scene makes.</param>
/// <param name="Offline">Whether the scene is being rendered to a file rather than heard live.</param>
/// <param name="LookaheadSeconds">How far ahead of the clock plays are started (their delay puts them on time).</param>
/// <param name="Log">Writes a line for the listener (the console live; the console and the timeline file offline).</param>
/// <param name="ImpulseResponseFile">An impulse-response file the user pointed the sample at (--ir), for the convolution scenes; or null for a synthetic one.</param>
/// <param name="HrtfModels">The head-related models to switch between: the analytic head first, then every SOFA file loaded (--sofa, --sofa-folder).</param>
/// <param name="Layout">The loudspeaker layout for the speaker scenes (--layout).</param>
/// <param name="AmbisonicFile">An AmbiX file the user pointed the sample at (--ambix); or null for the generated field.</param>
/// <param name="LocationName">The acoustic location the location scenes start at (--location); or null for their first.</param>
internal sealed record SceneContext(
    SamplePlaybackPool Pool,
    SpatialScene Spatial,
    int SampleRate,
    SampleBuffer UserSound,
    ulong Seed,
    bool Offline,
    double LookaheadSeconds,
    Action<string> Log,
    string ImpulseResponseFile = null,
    IReadOnlyList<HrtfModel> HrtfModels = null,
    SpeakerLayout Layout = null,
    string AmbisonicFile = null,
    string LocationName = null);
