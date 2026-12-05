using System;
using System.Numerics;
using CodeBrix.Audio.Spatial;
using SpatialAudio.Sounds;

namespace SpatialAudio.Scenes;

/// <summary>Perspective correction for a flat-screen game camera, toggled.</summary>
internal sealed class PerspectiveScene : SpatialSceneBase
{
    private float screenHalfAngle = 25f;
    private float strength = 1f;
    private bool on;

    /// <inheritdoc />
    public override string Id => "perspective";

    /// <inheritdoc />
    public override string Title => "Perspective correction - the picture's edge heard at the screen's edge";

    /// <inheritdoc />
    public override string Description =>
        "A flat-screen game's view: the camera shows 90 degrees across the picture, but the screen fills only " +
        "about 25 degrees each side of the viewer's sight. Chirps sit at the picture's left edge (45 degrees " +
        "left as the camera sees it), a rattle at its right edge, and an engine a little right of centre. With " +
        "perspective correction off they are heard where the camera sees them (well outside the screen); with " +
        "it on, they are pulled in to the screen's edges (about 25 degrees) - where the eye sees them. Off, " +
        "on, off, then on at half strength.";

    /// <inheritdoc />
    public override double OfflineSeconds => 24.0;

    /// <inheritdoc />
    protected override void OnBegin(double startSeconds)
    {
        AddLooping(SoundOr(GeneratedSounds.Chirps()), new SpatialEmitterOptions { Position = new Vector3(-3f, 0f, -3f) });
        AddLooping(SoundOr(GeneratedSounds.Rattle()), new SpatialEmitterOptions { Position = new Vector3(3f, 0f, -3f), Gain = 0.7f });
        AddLooping(SoundOr(GeneratedSounds.Engine()), new SpatialEmitterOptions { Position = new Vector3(1f, 0f, -4f), Gain = 0.3f });

        AddKey('p', "perspective correction on/off", () => Set(!on, strength));
        AddKey('[', "smaller screen", () => { screenHalfAngle = Math.Max(5f, screenHalfAngle - 5f); return Set(on, strength); });
        AddKey(']', "bigger screen", () => { screenHalfAngle = Math.Min(60f, screenHalfAngle + 5f); return Set(on, strength); });
        AddKey('s', "strength 1 / 0.5", () => Set(on, strength == 1f ? 0.5f : 1f));
        AddGainKeys();

        AddStep(0.0, "Correction OFF: the sounds at 45 degrees left and right, as the camera sees them", () => Set(false, 1f));
        AddStep(6.0, "Correction ON: pulled in to the screen's edges, about 25 degrees", () => Set(true, 1f));
        AddStep(12.0, "OFF again", () => Set(false, 1f));
        AddStep(18.0, "ON at half strength: half way", () => Set(true, 0.5f));
    }

    private string Set(bool enabled, float newStrength)
    {
        on = enabled;
        strength = newStrength;
        Space.Listener.PerspectiveCorrection = on ? new PerspectiveCorrection(90f, strength, screenHalfAngle) : null;
        return on
            ? $"correction ON: camera 90 degrees, screen half-angle {screenHalfAngle:F0}, strength {strength:F1} (edge heard at {Space.Listener.PerspectiveCorrection.MapAzimuthDegrees(45f):F0} degrees)"
            : "correction OFF";
    }
}
