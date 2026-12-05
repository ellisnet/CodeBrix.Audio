using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using CodeBrix.Audio.Spatial.Motion;
using CodeBrix.Audio.Wave.SampleProviders;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Several emitters at once, each with its own motion.</summary>
internal sealed class CrowdScene : SpatialSceneBase
{
    private SpatialEmitter orbiting;
    private SpatialEmitter passing;
    private SpatialEmitter bird;

    /// <inheritdoc />
    public override string Id => "crowd";

    /// <inheritdoc />
    public override string Title => "Several emitters at once";

    /// <inheritdoc />
    public override string Description =>
        "Five sounds at once, each placed and moving on its own: a rattle circling the head, chirps " +
        "flying a smooth looping path overhead and round, an engine going back and forth in front " +
        "with Doppler, a plucked string behind, and a quiet bright tone far off to the right. Listen " +
        "for every one keeping its own place, without smearing into each other. Part-way through the " +
        "orbiting rattle pauses and resumes, and the engine is removed and added back.";

    /// <inheritdoc />
    public override double OfflineSeconds => 32.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        orbiting = AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions
        {
            Motion = OrbitMotion.AroundListener(radius: 2f, secondsPerTurn: 7f),
            Gain = 0.6f,
        });
        bird = AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions
        {
            Motion = new WaypointPathMotion(new[]
            {
                new Waypoint(0.0, new Vector3(-4f, 3f, -4f)),
                new Waypoint(3.0, new Vector3(4f, 4f, -3f)),
                new Waypoint(6.0, new Vector3(4f, 2f, 4f)),
                new Waypoint(9.0, new Vector3(-4f, 3f, 3f)),
                new Waypoint(12.0, new Vector3(-4f, 3f, -4f)),
            }, WaypointInterpolation.Smooth, loop: true),
            Gain = 0.8f,
        });
        passing = AddEngine();
        AddLooping(SoundOr(GeneratedSounds.Pluck()), new SpatialEmitterOptions { Position = new Vector3(0f, 0f, 2.5f), Gain = 0.6f });
        AddLooping(SoundOr(GeneratedSounds.BrightTone()), new SpatialEmitterOptions { Position = new Vector3(15f, 1f, -3f), Gain = 0.25f });

        AddKey('p', "pause / resume the orbiting rattle", () => (orbiting.IsPaused = !orbiting.IsPaused) ? "rattle paused" : "rattle playing");
        AddKey('x', "remove / add back the engine", ToggleEngine);
        AddKey('d', "Doppler on the bird and engine", () => SetDoppler(!bird.DopplerEnabled, bird, passing));
        AddGainKeys();

        AddStep(0.0, "All five sounding", () => { });
        AddStep(10.0, "The orbiting rattle pauses", () => orbiting.IsPaused = true);
        AddStep(15.0, "...and resumes where it was", () => orbiting.IsPaused = false);
        AddStep(20.0, "The engine is removed (a short fade)", () => ToggleEngine());
        AddStep(25.0, "The engine is added back", () => ToggleEngine());
    }

    private SpatialEmitter AddEngine() => Space.AddEmitter(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions
    {
        Motion = new LinearMotion(new Vector3(-15f, 0f, -8f), Vector3.UnitX, 7f, 30f, LinearMotionEnd.Bounce),
        DopplerEnabled = true,
        Gain = 0.5f,
    }, new SamplePlaybackOptions { Loop = true });

    private string ToggleEngine()
    {
        if (passing != null)
        {
            passing.Remove(0.05);
            passing = null;
            return "engine removed";
        }
        passing = AddEngine();
        return "engine added";
    }
}
