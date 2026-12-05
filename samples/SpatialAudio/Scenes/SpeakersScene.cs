using System;
using System.Numerics;
using CodeBrix.Audio.Engine.Acoustics;
using CodeBrix.Audio.Engine.Components;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>A spatial scene rendered for LOUDSPEAKERS: emitters panned onto a layout by the 3D panner.</summary>
internal sealed class SpeakersScene : SpatialSceneBase
{
    private SpatialEmitter orbit;
    private SpatialEmitter overhead;
    private bool roomOn;
    private string layoutName;

    /// <inheritdoc />
    public override string Id => "speakers";

    /// <inheritdoc />
    public override string Title => "Speakers - the scene panned onto a loudspeaker layout";

    /// <inheritdoc />
    public override string Description =>
        "The scene's speaker output: every emitter panned onto a loudspeaker layout (--layout: stereo, quad, " +
        "5.1, 7.1, 5.1.4, 7.1.4; default 5.1) by the library's 3D vector-base panner, in the listener's frame. " +
        "A rattle circles the listening position, chirps fly from ahead, over the top, to behind (on a height " +
        "layout they rise into the top speakers; on a flat one they spread across all speakers as they pass " +
        "overhead), and a quiet engine stands behind on the right. Then the scene moves into a medium room " +
        "(its reverb decorrelated across every speaker), and finally the LFE send is switched on. The render " +
        "has one channel per speaker in WAV channel order; listen on the layout, or add --fold to hear it on " +
        "headphones through virtual speakers.";

    /// <inheritdoc />
    public override double OfflineSeconds => 32.0;

    /// <inheritdoc />
    public override string RenderSuffix => layoutName;

    /// <inheritdoc />
    public override SpatialSceneOptions SpatialOptions(SpeakerLayout layout)
    {
        layoutName = layout.Name.ToLowerInvariant();
        return new SpatialSceneOptions { OutputMode = SpatialOutputMode.Speakers, SpeakerLayout = layout };
    }

    /// <inheritdoc />
    public override ISampleProvider CreateOutput() => Space;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        Space.MasterGain = 0.5f; // -6 dB: three sounds and a room on few speakers add up
        orbit = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions
        {
            Motion = OrbitMotion.AroundListener(2f, 6f),
        });
        overhead = AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions
        {
            Motion = OverheadPath(),
            Gain = 0.8f,
            StartPaused = true,
        });
        AddLooping(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions { Position = new Vector3(2f, 0f, 2.5f), Gain = 0.3f });

        AddKey('o', "chirps over the head on/off", () => (overhead.IsPaused = !overhead.IsPaused) ? "chirps off" : "chirps flying over");
        AddKey('c', "medium room on/off", () => ToggleRoom());
        AddKey('r', "orbit on/off", () => (orbit.IsPaused = !orbit.IsPaused) ? "orbit off" : "orbit on");
        AddGainKeys();

        AddStep(0.0, "A rattle circling the listening position, 6 s per turn; an engine behind on the right", () => { });
        AddStep(8.0, "Chirps flying from ahead, over the top, to behind and back round below, 6 s a lap", () => overhead.IsPaused = false);
        AddStep(16.0, "Into a medium room: the reverb decorrelated across every speaker", () => ToggleRoom());
        AddStep(24.0, "The rattle stops; the chirps and the room alone", () => orbit.IsPaused = true);
    }

    private string ToggleRoom()
    {
        roomOn = !roomOn;
        Space.Location = roomOn ? AcousticLocations.MediumRoom : AcousticLocation.None;
        return roomOn ? "medium room" : "no room";
    }

    // Ahead and low, over the top, behind and low again, then back round below to the start: 6 s a lap.
    private static WaypointPathMotion OverheadPath() => new WaypointPathMotion(new[]
    {
        new Waypoint(0.0, new Vector3(0f, -0.3f, -3f)),
        new Waypoint(1.0, new Vector3(0f, 2.2f, -1.5f)),
        new Waypoint(2.0, new Vector3(0f, 3f, 0f)),
        new Waypoint(3.0, new Vector3(0f, 2.2f, 1.5f)),
        new Waypoint(4.0, new Vector3(0f, -0.3f, 3f)),
        new Waypoint(5.0, new Vector3(0f, -2.2f, 0f)),
        new Waypoint(6.0, new Vector3(0f, -0.3f, -3f)),
    }, WaypointInterpolation.Smooth, loop: true);
}
